<#
.SYNOPSIS
    Load test for "itext-utils split --split-by text": wall time, CPU, peak RAM per thread / chunk-size setting.

.DESCRIPTION
    Runs a full split (read + write) for every combination of -Threads and -ChunkSizes, -Repeat times each.
    Output goes to -WorkDir, which is deleted after every run (output may contain customer data).
    After each run the volume cache is flushed (Write-VolumeCache) so the time includes the real disk write.
    Results are appended to -ResultCsv. Run from an elevated PowerShell 7 prompt, and keep the machine idle.

.EXAMPLE
    .\Measure-SplitLoad.ps1 -Exe D:\tools\itext-utils\itext-utils.exe -InputPdf D:\in\sample.pdf `
        -Region 302.8,88.8,267.2,11.5 -Match '\d{10}' -WorkDir E:\loadtest -Threads 4,8,16 -ChunkSizes 250,1000
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $InputPdf,
    [Parameter(Mandatory)] [string] $Region,
    [Parameter(Mandatory)] [string] $Match,
    [Parameter(Mandatory)] [string] $WorkDir,
    # string[] so that "pwsh -File ... -Threads 4,8,16" (one comma-separated string) also works
    [string[]] $Threads = @('4', '8', '16'),
    [string[]] $ChunkSizes = @('250', '1000'),
    [int] $Repeat = 2,
    [string] $ResultCsv = (Join-Path $PSScriptRoot "split-loadtest-$(Get-Date -Format yyyyMMdd-HHmm).csv")
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
$InputPdf = (Resolve-Path $InputPdf).Path
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$drive = [IO.Path]::GetPathRoot($WorkDir).Substring(0, 1)
$logical = [Environment]::ProcessorCount
$Threads = @($Threads -split ',' | Where-Object { $_.Trim() } | ForEach-Object { [int]$_.Trim() })
$ChunkSizes = @($ChunkSizes -split ',' | Where-Object { $_.Trim() } | ForEach-Object { [int]$_.Trim() })
Write-Host "Threads: $($Threads -join ', ')  ChunkSizes: $($ChunkSizes -join ', ')  Repeat: $Repeat"

function Invoke-SplitRun([int] $threads, [int] $chunk, [int] $run) {
    if (Test-Path $WorkDir) { Remove-Item -Recurse -Force $WorkDir }
    New-Item -ItemType Directory -Force $WorkDir | Out-Null
    Write-VolumeCache -DriveLetter $drive
    $log = Join-Path $WorkDir 'run.log'
    $psi = [Diagnostics.ProcessStartInfo]::new($Exe)
    foreach ($a in @('split', '-i', $InputPdf, '-o', (Join-Path $WorkDir 'out'), '--split-by', 'text',
            '--region', $Region, '--match', $Match, '--threads', "$threads", '--chunk-size', "$chunk")) {
        $psi.ArgumentList.Add($a)
    }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEndAsync()
    $stderr = $p.StandardError.ReadToEndAsync()
    $peak = 0L; $cpu = [Collections.Generic.List[double]]::new()
    $lastCpu = [TimeSpan]::Zero; $lastT = $sw.Elapsed
    while (-not $p.WaitForExit(1000)) {
        $p.Refresh()
        if ($p.WorkingSet64 -gt $peak) { $peak = $p.WorkingSet64 }
        $now = $sw.Elapsed; $t = $p.TotalProcessorTime
        $cpu.Add(($t - $lastCpu).TotalSeconds / ($now - $lastT).TotalSeconds / $logical * 100)
        $lastCpu = $t; $lastT = $now
    }
    $runSec = $sw.Elapsed.TotalSeconds
    $fsw = [Diagnostics.Stopwatch]::StartNew(); Write-VolumeCache -DriveLetter $drive; $flush = $fsw.Elapsed.TotalSeconds
    $text = $stdout.Result
    $text | Set-Content $log -Encoding utf8
    if ($p.ExitCode -ne 0) {
        Write-Warning "itext-utils exited with code $($p.ExitCode) (threads $threads, chunk-size $chunk):"
        Write-Warning (($stderr.Result + "`n" + $text).Trim() -split "`r?`n" | Select-Object -Last 5 | Out-String)
    }
    $num = { param($pattern) if ($text -match $pattern) { $Matches[1] -replace ',', '' } else { '' } }
    $files = (Get-ChildItem (Join-Path $WorkDir 'out') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
    $row = [pscustomobject]@{
        Machine = $env:COMPUTERNAME; LogicalCpus = $logical; Threads = $threads; ChunkSize = $chunk; Run = $run
        ExitCode = $p.ExitCode; RunSec = [math]::Round($runSec, 1); FlushSec = [math]::Round($flush, 1)
        TotalSec = [math]::Round($runSec + $flush, 1)
        PlanSec = & $num 'Plan ready[^\r\n]*\(([\d.]+)\s*s\)'
        Succeeded = & $num 'Succeeded\s*:\s*([\d,]+)'; Failed = & $num 'Failed\s*:\s*([\d,]+)'
        FilesOnDisk = $files
        FilesPerSec = if ($files) { [math]::Round($files / ($runSec + $flush), 0) } else { 0 }
        AvgCpuPct = if ($cpu.Count) { [math]::Round(($cpu | Measure-Object -Average).Average, 0) } else { 0 }
        PeakRamMB = [math]::Round($peak / 1MB)
    }
    $row | Export-Csv $ResultCsv -Append -NoTypeInformation -Encoding utf8
    $row | Format-Table Threads, ChunkSize, Run, ExitCode, TotalSec, PlanSec, FilesOnDisk, FilesPerSec, AvgCpuPct, PeakRamMB -AutoSize |
        Out-String | Write-Host
    Remove-Item -Recurse -Force $WorkDir
}

for ($r = 1; $r -le $Repeat; $r++) {
    foreach ($t in $Threads) {
        foreach ($c in $ChunkSizes) { Invoke-SplitRun $t $c $r }
    }
}
Write-Host "Results: $ResultCsv"
