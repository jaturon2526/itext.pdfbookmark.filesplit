# itext-utils

[![CI](https://github.com/jaturon2526/itext.pdfbookmark.filesplit/actions/workflows/ci.yml/badge.svg)](https://github.com/jaturon2526/itext.pdfbookmark.filesplit/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/jaturon2526/itext.pdfbookmark.filesplit)](https://github.com/jaturon2526/itext.pdfbookmark.filesplit/releases/latest)

เครื่องมือ command line บน Windows สำหรับงาน PDF จำนวนมาก สร้างด้วย .NET 10 และ iText 7.2.6

- **แยก PDF ไฟล์ใหญ่** ตาม bookmark, ตามข้อความในกรอบ (เช่น เลขที่บัญชี) หรือตาม index file ได้หลายแสนไฟล์แบบ parallel
- **แปลง, ดึงข้อมูล, เซ็นเซอร์, ลายน้ำ, เข้ารหัส** PDF
- ใช้ได้ทั้ง **เมนูโต้ตอบ** (ดับเบิลคลิก exe) และ **argument** สำหรับ script หรือ Task Scheduler
- ข้อความบนหน้าจอเป็นภาษาอังกฤษเป็นค่าเริ่มต้น ใส่ `--lang th` เพื่อแสดงภาษาไทย

## สารบัญ

- [ติดตั้ง](#ติดตั้ง)
- [วิธีใช้งาน](#วิธีใช้งาน)
- [คำสั่งทั้งหมด](#คำสั่งทั้งหมด)
- [ตัวอย่าง split](#ตัวอย่าง-split)
- [Exit code](#exit-code)
- [โครงสร้างโปรเจกต์](#โครงสร้างโปรเจกต์)
- [สำหรับผู้พัฒนา](#สำหรับผู้พัฒนา)
- [เอกสารเพิ่มเติม](#เอกสารเพิ่มเติม)

## ติดตั้ง

1. ดาวน์โหลด `itext-utils-win-x64-vX.Y.Z.zip` จาก [Releases](https://github.com/jaturon2526/itext.pdfbookmark.filesplit/releases/latest) (รวม .NET runtime แล้ว ไม่ต้องติดตั้งเพิ่ม)
2. แตกไฟล์ไปไว้ในโฟลเดอร์ใดก็ได้ เช่น `D:\tools\itext-utils`
3. ติดตั้ง license ของ iText **ทุกเครื่อง** (ไม่ได้ใส่มาใน zip) แนะนำให้รันด้วยสิทธิ์ Administrator:

   ```bat
   D:\tools\itext-utils\itext-utils.exe install-license --file "D:\keys\itext-license.json"
   D:\tools\itext-utils\itext-utils.exe install-license --status
   ```

   license ถูกเข้ารหัสด้วย Windows DPAPI ระดับเครื่อง ทุก user และ Task Scheduler บนเครื่องเดียวกันใช้ได้ แต่คัดลอก `license.dat` ไปเครื่องอื่นไม่ได้

4. (ไม่บังคับ) ตรวจไฟล์ที่ดาวน์โหลดด้วย SHA256 เทียบกับไฟล์ `.sha256` ใน Release:

   ```powershell
   (Get-FileHash .\itext-utils-win-x64-vX.Y.Z.zip -Algorithm SHA256).Hash.ToLowerInvariant()
   ```

## วิธีใช้งาน

```bat
:: เปิดเมนูโต้ตอบ (ภาษาไทย)
itext-utils.exe --lang th

:: รันคำสั่งตรง
itext-utils.exe <command> [options]

:: ดูวิธีใช้ทั้งหมด หรือเฉพาะคำสั่ง
itext-utils.exe help
itext-utils.exe help split
```

> **ระวังเวลาคัดลอกคำสั่งใน cmd:** อย่าให้ข้อความ prompt เช่น `D:\work>` ติดมาด้วย เพราะ `>` คือการส่งผลลัพธ์ไปเขียนทับไฟล์ และอาจทำให้ `itext-utils.exe` กลายเป็นไฟล์ 0 byte

กติกาที่ใช้ร่วมกันทุกคำสั่ง:

- option ใช้ได้ทั้งชื่อเต็ม (`--input-file`) และตัวย่อ (`-i`)
- path ห้ามลงท้ายด้วย `\` ก่อนเครื่องหมายคำพูด เช่น `-o "D:\out\"` ให้เขียน `-o "D:\out"`
- ช่วงหน้า: `1-3,5,8-` (`8-` = ถึงหน้าสุดท้าย) หรือ `all`
- รหัสผ่าน: ใส่ตรงๆ, `-` = พิมพ์แบบซ่อน, `env:NAME` หรือ `file:PATH` (ไม่ติดใน history)
- Ctrl+C: หยุดรับงานใหม่ รอไฟล์ที่กำลังเขียนให้เสร็จ แล้วสรุปผล

## คำสั่งทั้งหมด

| Command | ชื่อย่อ | ทำอะไร |
|---|---|---|
| `split` | `splitpdf` | แยก PDF ตาม bookmark, ข้อความในกรอบ (`--split-by text`) หรือ index file |
| `pdf2html` | | แปลง PDF เป็น HTML (ข้อความพร้อมตำแหน่ง) |
| `html2pdf` | | แปลง HTML เป็น PDF (โหมดไฟล์ หรือโหมด template + data CSV/Excel/JSON) |
| `pdf2data` | | ดึงข้อมูลจาก PDF ตาม template ของ pdf2Data เป็น JSON / XML |
| `extract` | | ดึงค่าจากตำแหน่งที่กำหนด (ไฟล์ field) เป็น JSON / CSV / Excel / TXT — ไม่ต้องใช้ license pdf2Data |
| `redact` | | เซ็นเซอร์ข้อมูลใน PDF ตามพื้นที่หรือ regex |
| `watermark` | | ใส่ลายน้ำข้อความ (รองรับภาษาไทย) |
| `encrypt` | | ใส่รหัสผ่าน PDF (AES-256 / AES-128) และกำหนดสิทธิ์ |
| `decrypt` | | ถอดรหัสผ่าน PDF หรือดูสถานะการเข้ารหัส (`--info`) |
| `install-license` | `license` | ติดตั้ง / ตรวจสถานะ / ลบ license ของ iText |
| `set-log-path` | `logpath` | กำหนดโฟลเดอร์ log และ license usage report |
| `fonts` | | แสดงรายชื่อฟอนต์ในเครื่อง / อัปเดตรายชื่อ |
| `help` | | แสดงวิธีใช้ |

รายละเอียด option ทั้งหมด (รวมการทำทั้งโฟลเดอร์ของแต่ละคำสั่ง) อยู่ใน [docs/COMMANDS.md](itext.pdfbookmark.filesplit/docs/COMMANDS.md)

## ตัวอย่าง split

### แยกตาม bookmark

```bat
:: bookmark ลูกของ "ArchiveFilename" แต่ละตัว = 1 ไฟล์
itext-utils.exe split -i D:\in\bill.pdf -o D:\out

:: ทั้งโฟลเดอร์ รวมโฟลเดอร์ย่อย แล้วย้ายต้นฉบับที่เสร็จไปเก็บ
itext-utils.exe split -i D:\in -o D:\out --recursive --move-source-to D:\done
```

### แยกตามข้อความในกรอบ (`--split-by text`)

สำหรับ PDF ที่ไม่มี bookmark แต่ทุกเอกสารพิมพ์ค่าระบุตัวตน (เช่น เลขที่บัญชี) ไว้ตำแหน่งเดิม

1. **หาพิกัด** ด้วย `--probe` โปรแกรมแสดงทุกบรรทัดพร้อม `left,top,width,height` (หน่วย pt วัดจากมุมบนซ้าย):

   ```bat
   itext-utils.exe split -i D:\in\statement.pdf --probe 1
   ::   530.2,138.8,40.2,11  | 0013221479
   ```

2. **ทดสอบกรอบและ regex** (ขยายกรอบเผื่อเล็กน้อย):

   ```bat
   itext-utils.exe split -i D:\in\statement.pdf --probe 1-4 --region 520,135,60,16 --match "\d{10}"
   ::   region text : 0013221479
   ::   value       : 0013221479
   ```

3. **วางแผนและตรวจ index** ก่อนสร้างไฟล์จริง:

   ```bat
   itext-utils.exe split -i D:\in\statement.pdf -o D:\out --split-by text --region 520,135,60,16 --match "\d{10}" --dry-run --export-index D:\out\index.csv
   ```

4. **แยกจริง** จาก index (ไม่ต้องอ่านข้อความซ้ำ):

   ```bat
   itext-utils.exe split -i D:\in\statement.pdf -o D:\out --index-file D:\out\index.csv
   ```

กติกาการจัดกลุ่มหน้า:

- หน้าก่อนเจอค่าแรก (ปก) ถูกข้าม
- `--group-on change` (ค่าเริ่มต้น): เริ่มไฟล์ใหม่เมื่อค่าเปลี่ยน ใช้ได้ทั้งเอกสารที่พิมพ์ค่าเฉพาะหน้าแรกและที่พิมพ์ซ้ำทุกหน้า
- `--group-on match`: เริ่มไฟล์ใหม่ทุกหน้าที่เจอค่า แม้เป็นค่าเดิม
- หน้าที่ไม่เจอค่ารวมเข้าไฟล์ปัจจุบัน
- ชื่อไฟล์ = ค่าที่จับได้ ตัดเครื่องหมายด้วย `--strip "-"` (`111-2-12345-1` → `1112123451.pdf`) หรือเลือกบางส่วนด้วย `(?<value>...)` ใน regex

PDF ที่สแกนเป็นรูปภาพไม่มีข้อความให้อ่าน จึงใช้วิธีนี้ไม่ได้

## Exit code

| ค่า | ความหมาย |
|---|---|
| 0 | สำเร็จ |
| 1 | มีไฟล์ล้มเหลว หรือไม่พบ bookmark / ค่าที่ค้นหา |
| 2 | argument ไม่ถูกต้อง |
| 3 | license error |
| 4 | ยกเลิกด้วย Ctrl+C |

ข้อมูลของโปรแกรม (`config.json`, `license.dat`, `logs\`, รายงาน `*-failed-*.csv`) อยู่ที่ `C:\ProgramData\ITextUtils` เปลี่ยนได้ด้วย environment variable `ITEXT_UTILS_HOME`

## โครงสร้างโปรเจกต์

```text
.
├─ .github/workflows/
│  ├─ ci.yml                  build + test + ตรวจ CVE ทุก push/PR เข้า master
│  └─ release.yml             push tag vX.Y.Z → test → publish win-x64 → zip + SHA256 → GitHub Release
├─ Directory.Packages.props   เวอร์ชัน NuGet ทั้งหมด (Central Package Management)
├─ global.json                pin .NET SDK 10.0.404 + test runner Microsoft Testing Platform
├─ itext.pdfbookmark.filesplit.sln
│
├─ itext.pdfbookmark.filesplit/          โปรแกรมหลัก (itext-utils.exe)
│  ├─ Program.cs              จุดเริ่มต้น: --lang, log, เลือกเมนูหรือรันคำสั่ง
│  ├─ Cli/                    parser ของ argument, เมนูโต้ตอบ, help, ExitCodes, Ctrl+C
│  ├─ Commands/               CommandCatalog (นิยามคำสั่ง/option ที่เดียว) + handler ของแต่ละคำสั่ง
│  ├─ Pdf/                    งาน PDF
│  │  ├─ SplitPlanner.cs         วางแผนจาก bookmark (อ่าน /Outlines ตรง รองรับหลักล้านรายการ)
│  │  ├─ SplitTextPlanner.cs     วางแผนจากข้อความในกรอบ (--split-by text)
│  │  ├─ SplitTextProbe.cs       --probe แสดงข้อความพร้อมพิกัด
│  │  ├─ SplitIndexFile.cs       อ่าน/เขียน index file
│  │  ├─ PdfSplitter.cs          เขียนไฟล์ผลลัพธ์แบบ parallel เป็นงานย่อย
│  │  ├─ SplitBatch.cs           โหมดโฟลเดอร์ + ลบ/ย้ายต้นฉบับ
│  │  ├─ Extraction/             pdf2data
│  │  ├─ Protection/             encrypt / decrypt
│  │  ├─ Redaction/              redact (pdfSweep)
│  │  ├─ Templating/             html2pdf โหมด template + data source
│  │  └─ Watermark/              ลายน้ำ + รายชื่อฟอนต์ในเครื่อง
│  ├─ Security/               ติดตั้ง/โหลด license (LicenseVault = DPAPI LocalMachine)
│  ├─ Config/                 AppPaths (โฟลเดอร์ข้อมูล), AppConfig (config.json)
│  ├─ Logging/                AppLog: log ลงจอ + ไฟล์
│  ├─ IO/                     FileUtil (เขียนไฟล์แบบ atomic ฯลฯ)
│  ├─ Localization/           Messages.resx (อังกฤษ) + Messages.th.resx (ไทย)
│  ├─ Samples/                ตัวอย่าง template, data, กฎ redact
│  ├─ scripts/                sonar-scan.ps1, Get-SonarReport.ps1, SonarEnv.ps1
│  ├─ docs/
│  │  ├─ COMMANDS.md             อ้างอิงคำสั่ง/option ทั้งหมด + Changelog
│  │  └─ CODE_REVIEW_SONARQUBE.md  ผลรีวิวตามเกณฑ์ Sonar และ risk ที่ยอมรับแล้ว
│  └─ USER_GUIDE.html         คู่มือผู้ใช้ (คัดลอกไปข้าง exe ตอน build/publish)
│
└─ itext.pdfbookmark.filesplit.Tests/    unit/integration test (xunit.v3 บน Microsoft Testing Platform)
```

ไฟล์ที่ไม่อยู่ใน git: `.env` (token ของ SonarQube), `License/` (ไฟล์ license ของ iText), `ExampleFiles/` (PDF ตัวอย่างที่มีข้อมูลจริง), `artifacts/`, `publish/`

## สำหรับผู้พัฒนา

ต้องมี .NET SDK ตาม `global.json` (10.0.404 หรือ patch ใหม่กว่า)

```bat
dotnet build itext.pdfbookmark.filesplit.sln
dotnet test --solution itext.pdfbookmark.filesplit.sln
dotnet test --project itext.pdfbookmark.filesplit.Tests --filter-class "*TextSplit*"
dotnet run --project itext.pdfbookmark.filesplit -- help
```

- **Coverage:** `dotnet test --solution itext.pdfbookmark.filesplit.sln --coverage --coverage-output-format cobertura --coverage-output coverage.cobertura.xml`
- **SonarQube** (server ภายใน, สแกนจากเครื่อง local): สร้าง `.env` ที่โฟลเดอร์ solution ตาม [docs/COMMANDS.md หัวข้อ 14](itext.pdfbookmark.filesplit/docs/COMMANDS.md) แล้วรัน `itext.pdfbookmark.filesplit\scripts\sonar-scan.ps1` ผลสรุปอยู่ที่ `artifacts/sonar-report.md`
- **ตรวจ CVE:** `dotnet list package --vulnerable --include-transitive`
- **Release:** ใช้ Semantic Versioning + Conventional Commits แล้ว push tag เช่น `git tag -a v1.3.0 -m "v1.3.0"` และ `git push origin v1.3.0` workflow จะสร้าง Release ให้ (tag ที่มี `-rc.1` ฯลฯ = prerelease)

ข้อจำกัดที่ต้องรู้:

- license ครอบคลุม **iText 7.2.6** (pdfHTML 4.0.5, pdfSweep 3.0.2, pdf2Data 3.0.x (ใช้ 3.0.0), pdfCalligraph 3.0.2) เท่านั้น **ห้ามอัปเกรดเป็น iText 8/9**
- ห้าม publish แบบ `PublishSingleFile` / `PublishTrimmed` เพราะ `pdfium.dll` เป็น native และ pdf2Data/pdfSweep เป็น assembly ของ .NET Framework
- เพิ่ม option ใหม่ผ่าน `OptionNames` + `CommandCatalog` และเพิ่มข้อความใน `Messages.resx` / `Messages.th.resx` ทั้งสองภาษา
- เปลี่ยนพฤติกรรมคำสั่ง ต้องอัปเดต `docs/COMMANDS.md` (รวม Changelog) และ `USER_GUIDE.html`

## เอกสารเพิ่มเติม

- [docs/COMMANDS.md](itext.pdfbookmark.filesplit/docs/COMMANDS.md): option ทั้งหมดของทุกคำสั่ง, ตัวอย่าง และ Changelog
- [USER_GUIDE.html](itext.pdfbookmark.filesplit/USER_GUIDE.html): คู่มือผู้ใช้ฉบับเต็ม (อยู่ข้าง `itext-utils.exe` ใน zip ด้วย)
- [docs/CODE_REVIEW_SONARQUBE.md](itext.pdfbookmark.filesplit/docs/CODE_REVIEW_SONARQUBE.md): ผลรีวิวโค้ดและ risk ที่ยอมรับแล้ว
