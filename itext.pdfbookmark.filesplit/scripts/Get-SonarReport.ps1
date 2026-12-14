#Requires -Version 5.1
<#
.SYNOPSIS
    Download the latest SonarQube result (Quality Gate, metrics, open issues, hotspots) into artifacts/sonar-report.md.

.DESCRIPTION
    Reads SONAR_HOST_URL and SONAR_USER_TOKEN (falls back to SONAR_TOKEN) from the session or the solution-level .env.
    Tokens are sent only in the Authorization header and never printed.

.EXAMPLE
    .\scripts\Get-SonarReport.ps1
    .\scripts\Get-SonarReport.ps1 -ProjectKey itext-utils -OutputPath D:\temp\sonar-report.md
#>
[CmdletBinding()]
param(
    [string] $ProjectKey = "itext-utils",
    [string] $OutputPath = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "SonarEnv.ps1")

$solutionRoot = Get-SolutionRoot
Import-DotEnv (Join-Path $solutionRoot ".env")

if ([string]::IsNullOrWhiteSpace($env:SONAR_HOST_URL)) { throw "SONAR_HOST_URL is not set (session or .env)" }
$token = Get-SonarReadToken
if ([string]::IsNullOrWhiteSpace($token)) { throw "SONAR_USER_TOKEN / SONAR_TOKEN is not set (session or .env)" }
if ([string]::IsNullOrWhiteSpace($OutputPath)) { $OutputPath = Join-Path $solutionRoot "artifacts\sonar-report.md" }

$base = $env:SONAR_HOST_URL.TrimEnd('/')
$headers = @{ Authorization = "Bearer $token" }
$key = [uri]::EscapeDataString($ProjectKey)

function Invoke-Sonar([string] $RelativeUrl) {
    try {
        return Invoke-RestMethod -Uri "$base/$RelativeUrl" -Headers $headers -Method Get
    }
    catch [System.Net.Http.HttpRequestException], [System.Net.WebException] {
        $err = $_   # inside switch, $_ is the switch value
        $status = [int]$err.Exception.Response.StatusCode
        switch ($status) {
            401 { throw "HTTP 401 for $RelativeUrl - token is invalid or expired" }
            403 { throw "HTTP 403 for $RelativeUrl - use a User Token (SONAR_USER_TOKEN, squ_...) with Browse permission; Global Analysis Tokens cannot read results" }
            404 { throw "HTTP 404 for $RelativeUrl - project '$ProjectKey' not found (has it been scanned yet?)" }
            default { throw "HTTP $status for $RelativeUrl - $($err.ErrorDetails.Message)" }
        }
    }
}

function Format-Cell([object] $Value) {
    if ($null -eq $Value) { return "" }
    return ([string]$Value).Replace("|", "\|").Replace("`r", " ").Replace("`n", " ")
}

function Get-RelativeFile([string] $Component) {
    $i = $Component.IndexOf(":")
    if ($i -ge 0) { return $Component.Substring($i + 1) }
    return $Component
}

function Get-Paged([string] $RelativeUrl, [string] $ItemsProperty) {
    $items = [System.Collections.Generic.List[object]]::new()
    $page = 1
    do {
        $r = Invoke-Sonar "$RelativeUrl&ps=500&p=$page"
        foreach ($item in $r.$ItemsProperty) { $items.Add($item) }
        $total = $r.paging.total
        $page++
    } while ($items.Count -lt $total -and $page -le 20)   # API hard limit: 10,000 results
    return , $items
}

# --- Quality Gate ---------------------------------------------------------------------------------------------
$gate = (Invoke-Sonar "api/qualitygates/project_status?projectKey=$key").projectStatus

# --- Metrics ----------------------------------------------------------------------------------------------------
$metricKeys = "alert_status,bugs,vulnerabilities,code_smells,security_hotspots,coverage,line_coverage,duplicated_lines_density,ncloc,reliability_rating,security_rating,sqale_rating,new_coverage,new_duplicated_lines_density,new_violations"
$measures = (Invoke-Sonar "api/measures/component?component=$key&metricKeys=$metricKeys").component.measures

# --- Issues / Hotspots -------------------------------------------------------------------------------------------
$issues = Get-Paged "api/issues/search?componentKeys=$key&resolved=false&s=SEVERITY&asc=false" "issues"
$hotspots = Get-Paged "api/hotspots/search?project=$key&status=TO_REVIEW" "hotspots"

# --- Markdown ----------------------------------------------------------------------------------------------------
$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("# SonarQube report - $ProjectKey")
[void]$sb.AppendLine()
[void]$sb.AppendLine("Generated: $((Get-Date).ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)) | Server: $base | Dashboard: $base/dashboard?id=$key")
[void]$sb.AppendLine()
[void]$sb.AppendLine("## Quality Gate: **$($gate.status)**")
[void]$sb.AppendLine()
if ($gate.conditions) {
    [void]$sb.AppendLine("| Metric | Status | Actual | Comparator | Threshold |")
    [void]$sb.AppendLine("|---|---|---|---|---|")
    foreach ($c in $gate.conditions) {
        [void]$sb.AppendLine("| $($c.metricKey) | $($c.status) | $($c.actualValue) | $($c.comparator) | $($c.errorThreshold) |")
    }
    [void]$sb.AppendLine()
}

[void]$sb.AppendLine("## Metrics")
[void]$sb.AppendLine()
[void]$sb.AppendLine("| Metric | Value |")
[void]$sb.AppendLine("|---|---|")
foreach ($m in ($measures | Sort-Object metric)) {
    $value = if ($m.PSObject.Properties.Name -contains "value") { $m.value } elseif ($m.PSObject.Properties.Name -contains "period") { "$($m.period.value) (new code)" } else { "" }
    [void]$sb.AppendLine("| $($m.metric) | $value |")
}
[void]$sb.AppendLine()

[void]$sb.AppendLine("## Open issues ($($issues.Count))")
[void]$sb.AppendLine()
if ($issues.Count -gt 0) {
    [void]$sb.AppendLine("| Severity | Type | Rule | File:Line | Message |")
    [void]$sb.AppendLine("|---|---|---|---|---|")
    foreach ($i in $issues) {
        $line = if ($i.PSObject.Properties.Name -contains "line") { ":$($i.line)" } else { "" }
        [void]$sb.AppendLine("| $($i.severity) | $($i.type) | $($i.rule) | $(Format-Cell (Get-RelativeFile $i.component))$line | $(Format-Cell $i.message) |")
    }
    [void]$sb.AppendLine()
}

[void]$sb.AppendLine("## Security hotspots to review ($($hotspots.Count))")
[void]$sb.AppendLine()
if ($hotspots.Count -gt 0) {
    [void]$sb.AppendLine("| Probability | Category | Rule | File:Line | Message |")
    [void]$sb.AppendLine("|---|---|---|---|---|")
    foreach ($h in $hotspots) {
        $line = if ($h.PSObject.Properties.Name -contains "line") { ":$($h.line)" } else { "" }
        [void]$sb.AppendLine("| $($h.vulnerabilityProbability) | $($h.securityCategory) | $($h.ruleKey) | $(Format-Cell (Get-RelativeFile $h.component))$line | $(Format-Cell $h.message) |")
    }
    [void]$sb.AppendLine()
}

$dir = Split-Path -Parent $OutputPath
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
[System.IO.File]::WriteAllText($OutputPath, $sb.ToString(), [System.Text.UTF8Encoding]::new($false))

Write-Host "Quality Gate: $($gate.status) | open issues: $($issues.Count) | hotspots to review: $($hotspots.Count)"
Write-Host "Report: $OutputPath" -ForegroundColor Green
