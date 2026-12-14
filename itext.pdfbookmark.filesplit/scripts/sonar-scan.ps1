#Requires -Version 5.1
<#
.SYNOPSIS
    สแกนโปรเจกต์ itext-utils ด้วย SonarQube (dotnet-sonarscanner: begin -> build -> test+coverage -> end)

.DESCRIPTION
    ไม่มี token / URL ฝังในสคริปต์ — อ่านจาก environment variable เท่านั้น:
      SONAR_HOST_URL   เช่น http://sonarqube.mycompany.local:9000
      SONAR_TOKEN      Project/Global analysis token (สร้างที่ My Account > Security)

    หรือเก็บไว้ในไฟล์ .env ที่โฟลเดอร์ solution (git-ignored) — สคริปต์โหลดให้เฉพาะตัวแปรที่ยังไม่ได้ตั้งใน session:
      SONAR_HOST_URL=http://<sonar-host>:9000
      SONAR_TOKEN=sqa_xxxxxxxx        (Global Analysis Token: ใช้สแกน — สร้าง project ให้เองในการสแกนครั้งแรก)
      SONAR_USER_TOKEN=squ_xxxxxxxx   (User Token สิทธิ์ Browse: ใช้ตรวจ project และดึงผลลง artifacts/sonar-report.md)

    ตั้งค่าครั้งเดียวต่อ session:
      $env:SONAR_HOST_URL = "http://sonarqube.mycompany.local:9000"
      $env:SONAR_TOKEN    = Read-Host "Sonar token" -AsSecureString | ConvertFrom-SecureString -AsPlainText

.EXAMPLE
    .\scripts\sonar-scan.ps1
    .\scripts\sonar-scan.ps1 -ProjectKey itext-utils
    .\scripts\sonar-scan.ps1 -SkipTests      # สแกนเร็ว ไม่รันเทสต์ (coverage จะเป็น 0% และ Quality Gate จะไม่ผ่าน)
#>
[CmdletBinding()]
param(
    [string] $ProjectKey = "itext-utils",
    [string] $ProjectName = "iText Utils",
    [string] $Branch = "",
    [string] $Configuration = "Release",
    [switch] $SkipTests,
    [switch] $SkipReport
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Assert-Env([string] $Name) {
    $value = [Environment]::GetEnvironmentVariable($Name)
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "ยังไม่ได้ตั้ง environment variable $Name (ดูวิธีตั้งใน help: Get-Help .\scripts\sonar-scan.ps1 -Full)"
    }
    return $value
}

. (Join-Path $PSScriptRoot "SonarEnv.ps1")
Import-DotEnv (Join-Path (Get-SolutionRoot) ".env")

$hostUrl = Assert-Env "SONAR_HOST_URL"
$null = Assert-Env "SONAR_TOKEN"   # ส่งต่อให้ scanner ผ่าน environment ไม่พิมพ์ลง console/log

<#
.SYNOPSIS
    ตรวจ token และสิทธิ์ก่อนเริ่มสแกน — แปล HTTP 401/403/404 เป็นข้อความที่บอกว่าต้องแก้อะไร
#>
function Test-SonarAccess([string] $BaseUrl, [string] $Key) {
    $base = $BaseUrl.TrimEnd('/')

    # 1) token ที่ใช้สแกน (ส่งใน header ไม่พิมพ์ token ออกหน้าจอ)
    $auth = Invoke-RestMethod -Uri "$base/api/authentication/validate" -Headers @{ Authorization = "Bearer $env:SONAR_TOKEN" } -Method Get
    if (-not $auth.valid) {
        throw "SONAR_TOKEN ไม่ถูกต้องหรือหมดอายุ — สร้าง token ใหม่ที่ My Account > Security"
    }

    # 2) ตรวจ project ด้วย token ที่อ่านผลได้ — Global/Project Analysis Token (sqa_/sqp_) เรียก Web API นี้ไม่ได้
    $readToken = Get-SonarReadToken
    if ($readToken.StartsWith("sqa_") -or $readToken.StartsWith("sqp_")) {
        Write-Host "SONAR_TOKEN ใช้ได้ (ไม่มี SONAR_USER_TOKEN จึงข้ามการตรวจ project — scanner จะตรวจเองตอน begin)" -ForegroundColor Green
        return
    }

    try {
        $null = Invoke-RestMethod -Uri "$base/api/components/show?component=$([uri]::EscapeDataString($Key))" -Headers @{ Authorization = "Bearer $readToken" } -Method Get
        Write-Host "ตรวจสิทธิ์ผ่าน: token ใช้ได้ และพบ project '$Key'" -ForegroundColor Green
    }
    catch [System.Net.Http.HttpRequestException], [System.Net.WebException] {
        $status = [int]$_.Exception.Response.StatusCode
        switch ($status) {
            # Global Analysis Token สร้าง project ให้เองในการสแกนครั้งแรก (ต้องมีสิทธิ์ Create Projects)
            404 {
                if ($env:SONAR_TOKEN.StartsWith("sqa_")) {
                    Write-Warning "ยังไม่มี project '$Key' — scanner จะสร้างให้ในการสแกนครั้งนี้ (ต้องมีสิทธิ์ Create Projects)"
                } else {
                    throw "ไม่พบ project key '$Key' บน SonarQube — สร้าง project ด้วย key นี้ (Projects > Create project > Local project) หรือรันสคริปต์ด้วย -ProjectKey <key ที่มีอยู่จริง>"
                }
            }
            403 { Write-Warning "SONAR_USER_TOKEN ไม่มีสิทธิ์ Browse project '$Key' (HTTP 403) — จะลองสแกนต่อ แต่การดึงผลจะล้มเหลว" }
            401 { throw "SONAR_USER_TOKEN ไม่ถูกต้อง (HTTP 401)" }
            default { throw }
        }
    }
}

$projectRoot = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $projectRoot "itext.pdfbookmark.filesplit.csproj"
if (-not (Test-Path $csproj)) { throw "ไม่พบ $csproj" }

# โปรเจกต์เทสต์อยู่ข้างโฟลเดอร์โปรเจกต์หลัก (ระดับเดียวกับไฟล์ .sln)
$testsProj = Join-Path (Split-Path -Parent $projectRoot) "itext.pdfbookmark.filesplit.Tests\itext.pdfbookmark.filesplit.Tests.csproj"
if (-not $SkipTests -and -not (Test-Path $testsProj)) { throw "ไม่พบ $testsProj (ใช้ -SkipTests ถ้าต้องการสแกนโดยไม่รันเทสต์)" }
$coverageDir = Join-Path $projectRoot ".sonarqube\coverage"

# 1) ติดตั้ง / อัปเดต scanner (global tool)
if (-not (Get-Command dotnet-sonarscanner -ErrorAction SilentlyContinue)) {
    dotnet tool install --global dotnet-sonarscanner
} else {
    dotnet tool update --global dotnet-sonarscanner | Out-Null
}

$beginArgs = @(
    "begin",
    "/k:$ProjectKey",
    "/n:$ProjectName",
    "/d:sonar.host.url=$hostUrl",
    "/d:sonar.token=$env:SONAR_TOKEN",
    # ไม่สแกนไฟล์ตัวอย่าง/คู่มือ/ไฟล์ license (เป็นข้อมูล ไม่ใช่โค้ด) — ใช้ **/ นำหน้าเพราะ base dir อาจเป็นโฟลเดอร์ .sln
    "/d:sonar.exclusions=**/Samples/**,**/USER_GUIDE.html,**/License/**,**/bin/**,**/obj/**",
    # coverage จากเทสต์ (Microsoft Testing Platform, VS Coverage XML — SonarQube .NET ไม่รองรับ Cobertura)
    "/d:sonar.cs.vscoveragexml.reportsPaths=$coverageDir/coverage.xml",
    # ไม่นับ coverage ของโค้ดที่ unit test เข้าไม่ถึง: เมนูโต้ตอบ/รับรหัสผ่านจากคีย์บอร์ด, entry point,
    # license vault (DPAPI ของ Windows + ไฟล์ license จริง) และ pdf2Data (ต้องมี license + template จาก Editor)
    # — ยังถูกตรวจ bug/vulnerability/code smell ตามปกติ
    "/d:sonar.coverage.exclusions=**/Program.cs,**/Cli/InteractiveMenu.cs,**/Cli/PasswordInput.cs,**/Security/**,**/Commands/InstallLicenseCommand.cs,**/Extraction/Pdf2DataRunner.cs,**/Extraction/Pdf2DataProbe.cs,**/Extraction/Pdf2DataResults.cs",
    # base dir = โฟลเดอร์ .sln เพื่อให้วิเคราะห์โปรเจกต์เทสต์ (โฟลเดอร์ข้างกัน) ด้วย — ไม่งั้นไฟล์เทสต์ถูกข้าม
    "/d:sonar.projectBaseDir=$(Split-Path -Parent $projectRoot)",
    "/d:sonar.scanner.scanAll=false",
    # รอผล Quality Gate — ไม่ผ่านจะได้ exit code ≠ 0 (ใช้ใน CI ได้)
    "/d:sonar.qualitygate.wait=true"
)
# Branch analysis requires Developer Edition+ (commented out for Community Edition compatibility)
# if ($Branch) { $beginArgs += "/d:sonar.branch.name=$Branch" }

# 0) ตรวจ token/สิทธิ์ก่อน — begin ของ scanner แจ้งแค่ "403" พร้อม stack trace ซึ่งไม่บอกว่าต้องแก้อะไร
Test-SonarAccess -BaseUrl $hostUrl -Key $ProjectKey

Push-Location $projectRoot
try {
    # 2) begin — ดึง Quality Profile จาก server และติด analyzer เข้ากับ build
    dotnet sonarscanner @beginArgs
    if ($LASTEXITCODE -ne 0) { throw "sonarscanner begin ล้มเหลว ($LASTEXITCODE)" }

    # 3) build — ต้อง build ใหม่ทั้งหมด (--no-incremental) เพื่อให้ analyzer เห็นทุกไฟล์
    dotnet build $csproj -c $Configuration --no-incremental
    if ($LASTEXITCODE -ne 0) { throw "dotnet build ล้มเหลว ($LASTEXITCODE)" }

    # 3.1) test + coverage — ต้องอยู่ระหว่าง begin กับ end; เทสต์ไม่ผ่าน = หยุด ไม่ส่งผลขึ้น server
    if ($SkipTests) {
        Write-Warning "ข้ามการรันเทสต์ (-SkipTests) — coverage จะเป็น 0%"
    } else {
        if (Test-Path $coverageDir) { Remove-Item $coverageDir -Recurse -Force }   # ไม่ให้ report เก่าปนกับรอบนี้
        dotnet test --project $testsProj -c $Configuration --coverage --coverage-output-format xml --coverage-output coverage.xml --results-directory $coverageDir
        if ($LASTEXITCODE -ne 0) { throw "dotnet test ล้มเหลว ($LASTEXITCODE) — แก้เทสต์ที่ไม่ผ่านก่อนสแกน" }
    }

    # 4) end — ส่งผลขึ้น server แล้วรอ Quality Gate
    dotnet sonarscanner end "/d:sonar.token=$env:SONAR_TOKEN"
    $endExit = $LASTEXITCODE

    # 5) ดึงผล (Quality Gate / metrics / issues / hotspots) ลง artifacts/sonar-report.md — ทำแม้ Quality Gate ไม่ผ่าน
    if ($SkipReport) {
        Write-Host "ข้ามการดึงผล (-SkipReport)"
    } else {
        try { & (Join-Path $PSScriptRoot "Get-SonarReport.ps1") -ProjectKey $ProjectKey }
        catch { Write-Warning "ดึงผลไม่สำเร็จ: $($_.Exception.Message)" }
    }

    if ($endExit -ne 0) { throw "sonarscanner end ล้มเหลว หรือ Quality Gate ไม่ผ่าน ($endExit)" }
    Write-Host "เสร็จ — ดูผลที่ $hostUrl/dashboard?id=$ProjectKey" -ForegroundColor Green
}
finally {
    Pop-Location
}
