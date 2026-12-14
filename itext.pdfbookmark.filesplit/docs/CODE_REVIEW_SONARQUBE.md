# itext-utils — Code Review ตามเกณฑ์ SonarQube (01.10.2026)

ขอบเขต: ซอร์ส C# ทั้งหมด 45 ไฟล์ (~6,600 บรรทัด) ของ `itext.pdfbookmark.filesplit` (.NET 10)

## วิธีตรวจ

| ขั้น | เครื่องมือ | ผล |
|---|---|---|
| Static analysis | .NET Roslyn analyzers `AnalysisLevel=latest-all` (กฎ CA ครอบคลุม security/reliability ส่วนใหญ่ที่ Sonar มี) | 271 → 190 warning (ที่เหลือเป็นกฎสไตล์/false positive ดูท้ายเอกสาร) |
| Cognitive Complexity (Sonar S3776, เกณฑ์ 15) | ตัวคำนวณตามสเปก SonarSource ที่เขียนบน Roslyn | 17 method เกิน 15 (สูงสุด 41) → **0 method** |
| Manual review | อ่านทุกไฟล์: injection, ReDoS, resource leak, exception handling, crypto, path traversal | ดูตารางด้านล่าง |
| Regression test | รัน exe จริง 56 สถานการณ์ (split / html2pdf csv-xlsx-jsonl / redact / watermark / encrypt / decrypt / pdf2html / help / error path) ทั้งก่อนและหลังแก้ แล้วเทียบข้อความ log, รายชื่อไฟล์, CSV, HTML และข้อความใน PDF | **เหมือนเดิมทุกกรณี** |

> หมายเหตุ: ไม่มี SonarAnalyzer.CSharp ในเครื่องที่ตรวจ (NuGet ถูกบล็อก) ผลจาก Sonar จริงอาจต่างเล็กน้อย — ใช้ `scripts/sonar-scan.ps1` ยืนยันอีกครั้ง

## สิ่งที่พบและแก้แล้ว

### Security

| # | ปัญหา | กฎที่เกี่ยวข้อง | ระดับ | การแก้ |
|---|---|---|---|---|
| S1 | **ReDoS**: regex จาก `--regex` / `--regex-file` ถูก compile โดยไม่มี timeout — regex อย่าง `(a+)+$` ทำให้โปรแกรมค้างไม่จบ (ทดสอบ: เดิมค้าง >25 วินาทีจนถูก kill) | S6444, S2631 | Critical | `RedactionRules` compile เป็น `Regex` พร้อม `MatchTimeout = 2s` แล้วส่ง `Regex` ให้ `RegexBasedCleanupStrategy(Regex)` — ตอนนี้ไฟล์นั้นถูกรายงานว่าล้มเหลวภายใน 2.4 วินาที งานอื่นทำต่อ |
| S2 | preset `email` backtrack แบบ polynomial (`[A-Za-z0-9.\-]+\.[A-Za-z]{2,}` มี `.` ซ้อนกัน) | S5852 | Major | เปลี่ยนเป็น `(?:[A-Za-z0-9\-]+\.)+[A-Za-z]{2,}` (ผล `--list` เหมือนเดิม) |
| S3 | **DoS จากช่วงหน้า**: `--pages 1-1500000000` สร้าง set หลายร้อยล้านตัวจน RAM หมด (เดิมค้าง >25 วินาที) | reliability (DoS) | Major | `PageRange` จำกัดช่วงที่ระบุปลายไว้ 1,000,000 หน้า และแนะนำให้ใช้ `8-` แทน (ตอบ error ใน 0.1 วินาที) |

ตรวจแล้วไม่พบปัญหา: ไม่มี credential ฝังในโค้ด (license เก็บแบบ AES-GCM + DPAPI), ชื่อไฟล์จาก bookmark/index/template ถูกตัด path และตัวอักษรต้องห้ามก่อนเขียน (กัน path traversal), `pdf2html` HTML-encode ข้อความและกรอง font-family แล้ว (กัน XSS), decrypt บังคับใช้รหัส owner

### Reliability (Bug)

| # | ปัญหา | กฎ | ระดับ | การแก้ |
|---|---|---|---|---|
| R1 | **File handle รั่ว** เมื่อเปิด PDF ไม่สำเร็จ (รหัสผิด, ไฟล์เสีย): `new PdfDocument(new PdfReader(a), new PdfWriter(b))` — ถ้า constructor โยน exception reader/writer ไม่ถูกปิด บน Windows ไฟล์ผลลัพธ์ถูก lock และลบไม่ได้ ทดสอบ decrypt รหัสผิด 20 ไฟล์: **เดิมค้าง 40 handle → ตอนนี้ 0** | S2930, CA2000 | Major | คลาสใหม่ `Pdf/PdfDocuments` (OpenRead / OpenStamping / Create) ปิด reader/writer เมื่อสร้างเอกสารไม่สำเร็จ ใช้ทุกคำสั่ง |
| R2 | `catch { }` ว่าง / bare catch 8 จุด (TryDelete ×6, FileLoggerProvider, PdfToHtml) | S108, S2486, S2221 | Major | ดักเฉพาะชนิด (`IOException`, `UnauthorizedAccessException` ฯลฯ) + เขียน log ทุกจุด |
| R3 | `catch (Exception)` ทั่วไป 12 จุด | S2221, CA1031 | Minor–Major | จุดที่ไม่ใช่ fault barrier เปลี่ยนเป็นชนิดเฉพาะ; fault barrier (งานต่อไฟล์, ชั้นบนสุด) คงไว้แต่มี log + comment อธิบาย + ไม่ดัก `OperationCanceledException`/`OutOfMemoryException` |
| R4 | `Task.Factory.StartNew` ไม่ระบุ scheduler, `BlockingCollection` ไม่ dispose, `Task.WaitAll` ไม่ระบุ token | CA2008, CA2000, CA2016 | Major | ระบุ `TaskScheduler.Default`, `using var queue`, `CancellationToken.None` (ตั้งใจรองานในคิวให้เสร็จ) |
| R5 | `PagingBuilder` ใช้ `Skip/Take` ในลูป = O(n²) เมื่อรายการยาว | performance | Minor | `List.GetRange` |
| R6 | ไฟล์ชั่วคราวชื่อตายตัว `*.tmp` ชนกันได้เมื่อรันพร้อมกัน; `config.json` / `font-cache.json` เขียนแบบไม่ atomic | reliability | Minor | `FileUtil.WriteAllBytesAtomic` ใช้ชื่อ temp ไม่ซ้ำ ใช้กับ license, config, font cache |
| R7 | `SecretKeyStore` ไม่ล้าง key ในหน่วยความจำเมื่อสร้างไฟล์ไม่สำเร็จ | hygiene | Minor | ZeroMemory ทุกทางที่ไม่ได้ใช้ key |
| R8 | วันที่/เวลาใน log ขึ้นกับ culture ของเครื่อง | CA1305, S6580 | Minor | `CultureInfo.InvariantCulture` |

### Maintainability (Code Smell)

| # | ปัญหา | กฎ | ระดับ | การแก้ |
|---|---|---|---|---|
| M1 | Cognitive Complexity เกิน 15 ใน 17 method (TemplateBatchRunner.Run 41, RedactCommand.Run 32, PdfRedactor.ProcessFile 32, SplitIndexFile.Read 30, CsvParser 29, BuildPageMap 29, HelpPrinter 29 ...) | S3776 | Critical | แตกเป็น method ย่อยหน้าที่เดียว (producer/consumer, find-areas/find-regex/collect/apply, RowParser, CsvState, PageTreeWalker ฯลฯ) — **ตอนนี้สูงสุด 15** |
| M2 | โค้ดซ้ำ: TryDelete ×6, BuildJobs ×3, ลูป parallel+failure ×5, ParseInt/ParseThreads ×3, โหลด license ×7, Ctrl+C handler ×2, parse "all" ×3 | S4144, duplication | Major | `IO/FileUtil`, `Pdf/PdfBatch`, `Cli/ArgReader`, `Cli/ConsoleCancellation`, `LicenseGuard.TryLoadBeforeProcessing`, `PageRange.ParseOrAll` |
| M3 | method ที่ไม่ใช้ instance data (`new X().Run`) / method ที่ไม่มีประโยชน์ (`Explain(ex) => ex.Message`) | CA1822, S1144 | Minor | เปลี่ยนเป็น static class / ลบออก |
| M4 | `LicenseException` ไม่มี constructor มาตรฐาน | S4027, CA1032 | Minor | เพิ่มครบ 3 แบบ |
| M5 | string API ที่ไม่ระบุ `StringComparison` | CA1307/CA1310 | Minor | ระบุ `Ordinal` |

## ไฟล์ที่เปลี่ยน

- **ใหม่**: `IO/FileUtil.cs`, `Pdf/PdfBatch.cs`, `Pdf/PdfDocuments.cs`, `Cli/ArgReader.cs`, `Cli/ConsoleCancellation.cs`, `scripts/sonar-scan.ps1`, `docs/CODE_REVIEW_SONARQUBE.md`
- **ลบ**: `Security/FileHelper.cs` (ย้ายไป `IO/FileUtil`)
- **แก้**: 37 ไฟล์ — พฤติกรรมเดิมทุกอย่างยกเว้น 3 จุดที่ตั้งใจเปลี่ยน: regex timeout 2 วินาที, จำกัดช่วงหน้า 1,000,000 หน้า, regex ของ preset email

## สิ่งที่ยังเหลือ (ตัดสินใจแล้ว — 24.11.2026)

1. **Portable.BouncyCastle 1.8.9** (transitive จาก itext7 7.2.6) — **ยอมรับความเสี่ยง ไม่อัปเกรด** เพราะ license ที่มีครอบคลุมเฉพาะ iText 7.2.6 (iText 8/9 ใช้ไม่ได้) และเปลี่ยนเป็น BouncyCastle.Cryptography 2.x เองไม่ได้ (คนละ assembly กับที่ iText 7.2.6 อ้างถึง)
   - CVE ที่เกี่ยวข้อง (เช่น CVE-2024-29857, CVE-2024-30171, CVE-2024-30172) อยู่ในส่วน certificate / EC / RSA / Ed25519 — โปรแกรมนี้ไม่ได้ใช้ลายเซ็นดิจิทัลหรือการเข้ารหัสด้วย certificate (ใช้เฉพาะรหัสผ่านแบบ AES) จึงมีโอกาสถูกใช้โจมตีต่ำ
   - ถ้า SCA ใน SonarQube แจ้ง ให้ mark ว่า *Accepted* พร้อมอ้างหัวข้อนี้ และตรวจซ้ำเมื่อมีการต่อ/เปลี่ยน license
   - GitHub Dependabot: `.github/dependabot.yml` ignore `Portable.BouncyCastle` และ `itext7*`/`itext.*` โดยตั้งใจ (ไม่เปิด PR อัปเกรด) — ถ้า Dependabot alert แจ้ง ให้ dismiss เป็น *Risk is tolerable* พร้อมอ้างหัวข้อนี้
2. **RC4-128** — **ถอดออกแล้ว**: `encrypt --algorithm rc4` ตอบ error (exit code 2) และแนะนำ `aes256`/`aes128`; ไฟล์เก่าที่เข้ารหัสด้วย RC4 ยัง `decrypt` / `decrypt --info` ได้ (อ่านอย่างเดียว ไม่ได้สร้างไฟล์ RC4 ใหม่)
3. **Template (html2pdf)**: Scriban ไม่ escape HTML ให้อัตโนมัติ — ตัวอย่างใน `Samples/` ใช้ `| html.escape` ถูกต้องแล้ว ทุก template ใหม่ต้องใช้แบบเดียวกันกับข้อมูลจากภายนอก (ไม่เปลี่ยนเป็น auto-escape เพราะจะทำให้ `| string.replace "
" "<br>"` ใน cover.html เสีย)
4. **warning กฎ CA ที่เหลือ — ไม่แก้**: CA1515, CA1062, CA1303, CA1308, CA1848, CA2000 ใน `PdfDocuments`/`PdfSplitter` ไม่อยู่ใน Sonar way หรือเป็น false positive และขึ้นเฉพาะตอนเปิด `AnalysisLevel=latest-all` ด้วยมือ — build ปกติใช้ `SonarAnalyzer.CSharp` จริงแล้ว และ **ไม่มี warning** (24.11.2026)
5. ~~ยังไม่มี unit test~~ — มีแล้ว (`itext.pdfbookmark.filesplit.Tests`, 200+ เทสต์, coverage รอบแรก 98.3%)

## ขั้นตอนสแกนด้วย SonarQube

### 1. เตรียมเครื่อง (ครั้งเดียว)

1. ติดตั้ง .NET SDK 10 และ Java 17+ (scanner ใช้ Java — เครื่องนี้มี JRE 21 ใน `%USERPROFILE%\.sonar\cache` แล้ว)
2. `dotnet tool install --global dotnet-sonarscanner`
3. บน SonarQube: **Projects > Create project > Manually** ตั้ง Project key `itext-utils`
4. สร้าง token: **My Account > Security > Generate Token** (ประเภท Project Analysis Token)

### 2. ตั้ง environment variable (ห้ามใส่ token ในโค้ด/สคริปต์)

```powershell
$env:SONAR_HOST_URL = "http://<sonarqube-server>:9000"
$env:SONAR_TOKEN    = Read-Host "Sonar token" -AsSecureString | ConvertFrom-SecureString -AsPlainText   # PowerShell 7
```

### 3. รันสแกน

```powershell
cd G:\source\repos\itext.pdfbookmark.filesplit\itext.pdfbookmark.filesplit
.\scripts\sonar-scan.ps1
```

สคริปต์ทำ 3 ขั้นตามลำดับ: `dotnet sonarscanner begin` → `dotnet build --no-incremental` → `dotnet sonarscanner end` และไม่สแกน `Samples/`, `USER_GUIDE.html`, `License/`

### 4. ตั้ง Quality Gate แบบ Clean as You Code

**Quality Gates > Create** (หรือใช้ "Sonar way") แล้วกำหนดบน *New Code*:

| เงื่อนไข | ค่า |
|---|---|
| Issues (Blocker/Critical/Major) | 0 |
| Security Hotspots Reviewed | 100% |
| Duplicated Lines | ≤ 3% |
| Coverage | ≥ 80% (หลังเพิ่ม unit test) |

**Project Settings > New Code** = "Previous version" หรือ "Reference branch: main"

### 5. ระหว่างเขียนโค้ด

- ติดตั้ง **SonarQube for IDE** (ชื่อเดิม SonarLint) ใน Visual Studio แล้วใช้ **Connected Mode** ผูกกับ project `itext-utils` เพื่อใช้ Quality Profile เดียวกับ server
- รีวิว Security Hotspot ที่เหลือบนหน้า project แล้วกด *Safe* พร้อมเหตุผล หรือแก้

### 6. (ถ้ามี CI) Azure DevOps / GitHub Actions / Jenkins

ใช้คำสั่งเดียวกับสคริปต์ เก็บ `SONAR_TOKEN` เป็น secret variable ของ pipeline และให้ pipeline fail เมื่อ Quality Gate ไม่ผ่าน (`/d:sonar.qualitygate.wait=true` ใน begin)
