#Requires -Version 5.1
<#
.SYNOPSIS
    Shared helpers for the SonarQube scripts (dot-source this file).

.DESCRIPTION
    Import-DotEnv loads KEY=VALUE pairs from the solution-level .env (git-ignored) into the current process.
    Variables already set in the session win, and values are never written to the console or log.

    Expected keys:
      SONAR_HOST_URL    e.g. http://<sonar-host>:9000
      SONAR_TOKEN       Global Analysis Token (sqa_...) used by the scanner
      SONAR_USER_TOKEN  User Token (squ_...) with Browse permission, used to read results through the Web API
#>

Set-StrictMode -Version Latest

function Import-DotEnv {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path)) { return }
    foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8) {
        $trimmed = $line.Trim()
        if ($trimmed -eq "" -or $trimmed.StartsWith("#")) { continue }
        $eq = $trimmed.IndexOf("=")
        if ($eq -lt 1) { continue }
        $name = $trimmed.Substring(0, $eq).Trim()
        $value = $trimmed.Substring($eq + 1).Trim().Trim('"').Trim("'")
        if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
            [Environment]::SetEnvironmentVariable($name, $value, "Process")
        }
    }
    Write-Host "Loaded settings from $Path" -ForegroundColor DarkGray
}

function Get-SolutionRoot {
    # scripts\ -> project folder -> solution folder
    return Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
}

function Get-SonarReadToken {
    # Global Analysis Tokens cannot read results through the Web API; prefer the User Token
    if (-not [string]::IsNullOrWhiteSpace($env:SONAR_USER_TOKEN)) { return $env:SONAR_USER_TOKEN }
    return $env:SONAR_TOKEN
}
