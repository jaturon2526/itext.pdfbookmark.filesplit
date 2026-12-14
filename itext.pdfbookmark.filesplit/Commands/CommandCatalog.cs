using itext.pdfbookmark.filesplit.Cli;
using itext.pdfbookmark.filesplit.Pdf;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Commands
{
    /// <summary>
    /// รวมคำสั่งทั้งหมด — argument ของแต่ละคำสั่งเป็นชุดเบื้องต้น แก้ได้ที่นี่ที่เดียว
    /// (ทั้งโหมด argument, เมนู และ help ใช้นิยามเดียวกัน)
    /// </summary>
    public static class CommandCatalog
    {
        // คำอธิบาย option ที่ใช้ซ้ำในหลายคำสั่ง (แก้ข้อความที่เดียว)
        private static readonly string PdfFileOrFolder = Msg.Get("Opt_PdfFileOrFolder");
        private static readonly string ThreadsPerFile = Msg.Get("Opt_ThreadsPerFile");

        public static readonly CommandDefinition SplitPdf = new()
        {
            Name = "split",
            Aliases = ["splitpdf"],
            MenuTitle = "SplitPDF",
            Description = Msg.Get("Cmd_Split_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", Msg.Get("Opt_Split_Input"), Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Split_Output"), Aliases: [OptionNames.OutputAlias]),
                new(OptionNames.FilePattern, null, Msg.Get("Opt_Split_FilePattern")),
                new("flat", null, Msg.Get("Opt_Split_Flat"), IsFlag: true),
                new(OptionNames.Recursive, "r", Msg.Get("Opt_Split_Recursive"), IsFlag: true),
                new("delete-source", null, Msg.Get("Opt_Split_DeleteSource"), IsFlag: true),
                new("move-source-to", null, Msg.Get("Opt_Split_MoveSource")),
                new("pdf-version", null, Msg.F("Opt_Split_PdfVersion", SplitPdfVersions.SupportedList), DefaultValue: SplitPdfVersions.Default),
                new("bookmark-target", "b", Msg.Get("Opt_Split_Bookmark"),
                    DefaultValue: "ArchiveFilename", Aliases: ["bookmark"]),
                new(SplitPdfCommand.SplitByOption, null, Msg.Get("Opt_Split_SplitBy"), DefaultValue: "bookmark"),
                new(SplitPdfCommand.RegionOption, null, Msg.Get("Opt_Split_Region")),
                new(SplitPdfCommand.UnitsOption, null, Msg.Get("Opt_Split_Units")),
                new(SplitPdfCommand.MatchOption, null, Msg.Get("Opt_Split_Match")),
                new(SplitPdfCommand.StripOption, null, Msg.Get("Opt_Split_Strip")),
                new(SplitPdfCommand.GroupOnOption, null, Msg.Get("Opt_Split_GroupOn")),
                new(SplitPdfCommand.ProbeOption, null, Msg.Get("Opt_Split_Probe")),
                new("index-file", "x", Msg.Get("Opt_Split_IndexFile")),
                new("export-index", null, Msg.Get("Opt_Split_ExportIndex")),
                new("dry-run", null, Msg.Get("Opt_Split_DryRun"), IsFlag: true),
                new(OptionNames.Threads, "t", Msg.Get("Opt_Split_Threads")),
                new("chunk-size", null, Msg.Get("Opt_Split_ChunkSize"), DefaultValue: "1000"),
                new("smart-mode", null, Msg.Get("Opt_Split_SmartMode"), IsFlag: true),
                new("compress", null, Msg.Get("Opt_Split_Compress"), IsFlag: true),
            ],
            Examples =
            [
                "split --input-file \"D:\\in\\bill.pdf\" --output-path \"D:\\out\"",
                "split --input-file \"D:\\in\\bill.pdf\" --output-path \"D:\\out\" --bookmark-target \"a.b.c\"",
                "split -i D:\\in\\bill.pdf -o D:\\out -b ArchiveFilename --threads 8 --chunk-size 2000",
                "split -i D:\\in\\bill.pdf -o D:\\out --index-file D:\\in\\bill-index.csv",
                "split -i D:\\in\\bill.pdf -o D:\\out --export-index D:\\in\\bill-index.csv --dry-run",
                "split --input-file \"D:\\in\" --output-path \"D:\\out\"",
                "split -i D:\\in -o D:\\out --file-pattern \"Archive_*.pdf\" --recursive",
                "split -i D:\\in -o D:\\out -r --flat --file-pattern \"Archive_*.pdf\"",
                "split -i D:\\in\\bill.pdf -o D:\\out --pdf-version 1.4",
                "split -i D:\\in -o D:\\out -r --move-source-to D:\\done",
                "split -i D:\\in -r --move-source-to D:\\done",
                "split -i D:\\in\\bill.pdf -o D:\\out --delete-source",
                "split -i D:\\in\\stm.pdf --probe 1-2",
                "split -i D:\\in\\stm.pdf --probe 1-3 --region 520,135,60,16 --match \"\\d{10}\"",
                "split -i D:\\in\\stm.pdf -o D:\\out --split-by text --region 520,135,60,16 --match \"\\d{10}\"",
                "split -i D:\\in\\pn.pdf -o D:\\out --split-by text --region 40,305,70,16 --match \"\\d{3}-\\d-\\d{5}-\\d\" --strip \"-\" --export-index D:\\out\\index.csv",
                "split -i D:\\in -o D:\\out --file-pattern \"STM_*.pdf\" --split-by text --region 520,135,60,16 --match \"\\d{10}\" --export-index D:\\out",
            ],
            Handler = SplitPdfCommand.Run,
        };

        public static readonly CommandDefinition Pdf2Html = new()
        {
            Name = "pdf2html",
            MenuTitle = "PDF2HTML",
            Description = Msg.Get("Cmd_Pdf2Html_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", Msg.Get("Opt_SourcePdf"), Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Pdf2Html_Output"), Aliases: [OptionNames.OutputAlias]),
                new("pages", "p", Msg.Get("Opt_Pdf2Html_Pages")),
            ],
            Examples = ["pdf2html --input-file \"D:\\in\\bill.pdf\" --output-path \"D:\\out\\bill.html\" --pages 1-2"],
            Handler = Pdf2HtmlCommand.Run,
        };

        public static readonly CommandDefinition Html2Pdf = new()
        {
            Name = "html2pdf",
            MenuTitle = "HTML2PDF",
            Description = Msg.Get("Cmd_Html2Pdf_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", Msg.Get("Opt_Html2Pdf_Input"), Aliases: [OptionNames.InputAlias]),
                new("template", null, Msg.Get("Opt_Html2Pdf_Template")),
                new("data", "d", Msg.Get("Opt_Html2Pdf_Data")),
                new("detail", null, Msg.Get("Opt_Html2Pdf_Detail")),
                new("key", "k", Msg.Get("Opt_Html2Pdf_Key")),
                new("data-sorted", null, Msg.Get("Opt_Html2Pdf_DataSorted"), IsFlag: true),
                new("limit", null, Msg.Get("Opt_Html2Pdf_Limit")),
                new("save-html", null, Msg.Get("Opt_Html2Pdf_SaveHtml"), IsFlag: true),
                new("dry-run", null, Msg.Get("Opt_Html2Pdf_DryRun"), IsFlag: true),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Html2Pdf_Output"), Aliases: [OptionNames.OutputAlias]),
                new("font-dir", "f", Msg.Get("Opt_Html2Pdf_FontDir")),
                new("system-fonts", null, Msg.Get("Opt_Html2Pdf_SystemFonts"), IsFlag: true),
                new("base-uri", null, Msg.Get("Opt_Html2Pdf_BaseUri")),
                new("bookmarks", null, Msg.Get("Opt_Html2Pdf_Bookmarks"), IsFlag: true),
                new(OptionNames.Threads, "t", Msg.Get("Opt_Html2Pdf_Threads")),
            ],
            Examples =
            [
                "html2pdf -i D:\\in\\page.html -o D:\\out\\page.pdf --font-dir D:\\fonts",
                "html2pdf -i D:\\in\\html -o D:\\out\\pdf --font-dir D:\\fonts --threads 8 --bookmarks",
                "html2pdf --template Samples\\statement --data Samples\\data\\statements.jsonl -o D:\\out -f D:\\fonts",
                "html2pdf --template Samples\\statement --data Samples\\data\\customers.csv --detail Transactions=Samples\\data\\transactions.csv -o D:\\out",
                "html2pdf --template Samples\\statement --data Samples\\data\\statements.xlsx#Customers --detail Transactions=Samples\\data\\statements.xlsx#Transactions -o D:\\out",
            ],
            Handler = Html2PdfCommand.Run,
        };

        public static readonly CommandDefinition Pdf2Data = new()
        {
            Name = "pdf2data",
            MenuTitle = "PDF2Data",
            Description = Msg.Get("Cmd_Pdf2Data_Desc"),
            Options =
            [
                // not Required: --probe works without a template; Pdf2DataCommand checks it for normal runs
                new("template", "m", Msg.Get("Opt_Pdf2Data_Template")),
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Pdf2Data_Output"), Aliases: [OptionNames.OutputAlias]),
                new("format", "f", Msg.Get("Opt_Pdf2Data_Format"), DefaultValue: "json"),
                new("summary", null, Msg.Get("Opt_Pdf2Data_Summary")),
                new(Pdf2DataCommand.ProbeOption, null, Msg.Get("Opt_Pdf2Data_Probe")),
                new("units", "u", Msg.Get("Opt_Pdf2Data_Units"), DefaultValue: "pt"),
                new(OptionNames.Threads, "t", ThreadsPerFile),
            ],
            Examples =
            [
                "pdf2data --template D:\\templates\\invoice-template.pdf -i D:\\in\\inv001.pdf",
                "pdf2data --template D:\\templates\\invoice-template.pdf -i D:\\in -o D:\\out --format both --summary D:\\out\\summary.csv -t 8",
                "pdf2data -i D:\\in\\inv001.pdf --probe 1",
                "pdf2data --template D:\\templates\\invoice-template.pdf -i D:\\in\\inv001.pdf --probe 1-2",
            ],
            Handler = Pdf2DataCommand.Run,
        };

        /// <summary>Field values from fixed regions to JSON / CSV / Excel / TXT (own text reader, no pdf2Data license).</summary>
        public static readonly CommandDefinition Extract = new()
        {
            Name = "extract",
            MenuTitle = "Extract Fields",
            Description = Msg.Get("Cmd_Extract_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(ExtractCommand.FieldsOption, null, Msg.Get("Opt_Extract_Fields")),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Extract_Output"), Aliases: [OptionNames.OutputAlias]),
                new(ExtractCommand.FormatOption, "f", Msg.Get("Opt_Extract_Format")),
                new(ExtractCommand.RecordByOption, null, Msg.Get("Opt_Extract_RecordBy")),
                new(ExtractCommand.ProbeOption, null, Msg.Get("Opt_Extract_Probe")),
                new(ExtractCommand.ProbeRegionOption, null, Msg.Get("Opt_Extract_ProbeRegion")),
                new(ExtractCommand.UnitsOption, "u", Msg.Get("Opt_Extract_Units"), DefaultValue: "pt"),
                new(OptionNames.Threads, "t", ThreadsPerFile),
            ],
            Examples =
            [
                "extract -i D:\\in\\letter.pdf --probe 1",
                "extract -i D:\\in\\letter.pdf --probe 1 --probe-region 40,500,530,220",
                "extract -i D:\\in\\letter.pdf --fields Samples\\extract\\fields.txt --probe 1",
                "extract -i D:\\in -o D:\\out\\result.xlsx --fields Samples\\extract\\fields.txt -t 8",
                "extract -i D:\\in\\all-letters.pdf -o D:\\out\\result --format csv,xlsx,json --fields Samples\\extract\\fields.txt --record-by FullName",
            ],
            Handler = ExtractCommand.Run,
        };

        /// <summary>เซ็นเซอร์ข้อมูลใน PDF ด้วย iText pdfSweep (พื้นที่ + regex)</summary>
        public static readonly CommandDefinition Redact = new()
        {
            Name = "redact",
            MenuTitle = "Redact",
            Description = Msg.Get("Cmd_Redact_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Redact_Output"), Aliases: [OptionNames.OutputAlias]),
                new("area", "a", Msg.Get("Opt_Redact_Area")),
                new("area-file", null, Msg.Get("Opt_Redact_AreaFile")),
                new("units", "u", Msg.Get("Opt_Redact_Units"), DefaultValue: "pt"),
                new("regex", "r", Msg.Get("Opt_Redact_Regex")),
                new("regex-file", null, Msg.Get("Opt_Redact_RegexFile")),
                new("preset", "p", Msg.Get("Opt_Redact_Preset")),
                new("ignore-case", null, Msg.Get("Opt_Redact_IgnoreCase"), IsFlag: true),
                new("color", "c", Msg.Get("Opt_Redact_Color"), DefaultValue: "black"),
                new("preview", null, Msg.Get("Opt_Redact_Preview"), IsFlag: true),
                new("list", "l", Msg.Get("Opt_Redact_List"), IsFlag: true),
                new("preview-pages", null, Msg.Get("Opt_Redact_PreviewPages"), DefaultValue: "1"),
                new("report", null, Msg.Get("Opt_Redact_Report")),
                new(RedactCommand.ProbeOption, null, Msg.Get("Opt_Redact_Probe")),
                new(OptionNames.Threads, "t", Msg.Get("Opt_Redact_Threads")),
            ],
            Examples =
            [
                "redact -i D:\\in\\doc.pdf --probe 1",
                "redact -i D:\\in\\doc.pdf --probe 1-2 --regex \"จำนวนเงิน\\s*[\\d,.]+\"",
                "redact -i D:\\in\\doc.pdf --area \"1:40,90,250,60;all:400,20,160,30\" --preview",
                "redact -i D:\\in\\doc.pdf -o D:\\out\\doc.pdf --area-file Samples\\redact\\areas.csv",
                "redact -i D:\\in\\doc.pdf --preset thai-id,phone,email --list",
                "redact -i D:\\in\\doc.pdf --area-file Samples\\redact\\areas.csv --preset thai-id --list --report D:\\out\\check.csv",
                "redact -i D:\\in\\doc.pdf --preset thai-id,phone,email",
                "redact -i D:\\in -o D:\\out --regex-file Samples\\redact\\regex.txt --preset thai-id -t 8",
            ],
            Handler = RedactCommand.Run,
        };

        public static readonly CommandDefinition Encrypt = new()
        {
            Name = "encrypt",
            MenuTitle = "Encrypt PDF",
            Description = Msg.Get("Cmd_Encrypt_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Encrypt_Output"), Aliases: [OptionNames.OutputAlias]),
                new("password", "w", Msg.Get("Opt_Encrypt_Password")),
                new("owner-password", "a", Msg.Get("Opt_Encrypt_OwnerPassword"), Aliases: ["admin-password"]),
                new("user-password", "u", Msg.Get("Opt_Encrypt_UserPassword"), Aliases: ["open-password"]),
                new("no-user-password", null, Msg.Get("Opt_Encrypt_NoUserPassword"), IsFlag: true),
                new("permissions", "p", Msg.Get("Opt_Encrypt_Permissions"), DefaultValue: "none"),
                new("algorithm", null, Msg.Get("Opt_Encrypt_Algorithm"), DefaultValue: "aes256"),
                new("no-encrypt-metadata", null, Msg.Get("Opt_Encrypt_NoEncryptMetadata"), IsFlag: true),
                new("input-password", null, Msg.Get("Opt_Encrypt_InputPassword")),
                new(OptionNames.Threads, "t", ThreadsPerFile),
            ],
            Examples =
            [
                "encrypt -i D:\\in\\doc.pdf --password -",
                "encrypt -i D:\\in\\doc.pdf --owner-password - --user-password - --permissions print,screen-reader",
                "encrypt -i D:\\in\\doc.pdf -a env:PDF_ADMIN --no-user-password -p print",
                "encrypt -i D:\\in\\doc.pdf -o D:\\out\\doc.pdf -a env:PDF_ADMIN -u 1234 -p print,copy",
                "encrypt -i D:\\in -o D:\\out -a file:D:\\secret\\admin.txt -p all -t 8",
            ],
            Handler = EncryptCommand.Run,
        };

        public static readonly CommandDefinition Decrypt = new()
        {
            Name = "decrypt",
            MenuTitle = "Decrypt PDF",
            Description = Msg.Get("Cmd_Decrypt_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Decrypt_Output"), Aliases: [OptionNames.OutputAlias]),
                new("password", "a", Msg.Get("Opt_Decrypt_Password"), Aliases: ["owner-password", "admin-password"]),
                new("info", null, Msg.Get("Opt_Decrypt_Info"), IsFlag: true),
                new(OptionNames.Threads, "t", ThreadsPerFile),
            ],
            Examples =
            [
                "decrypt -i D:\\in\\doc_encrypted.pdf --info",
                "decrypt -i D:\\in\\doc_encrypted.pdf -o D:\\out\\doc.pdf --password -",
                "decrypt -i D:\\in -o D:\\out -a env:PDF_ADMIN -t 8",
            ],
            Handler = DecryptCommand.Run,
        };

        public static readonly CommandDefinition Watermark = new()
        {
            Name = "watermark",
            MenuTitle = "Watermark",
            Description = Msg.Get("Cmd_Watermark_Desc"),
            Options =
            [
                new(OptionNames.InputFile, "i", PdfFileOrFolder, Required: true, Aliases: [OptionNames.InputAlias]),
                new(OptionNames.OutputPath, "o", Msg.Get("Opt_Watermark_Output"), Aliases: [OptionNames.OutputAlias]),
                new(OptionNames.FilePattern, null, Msg.Get("Opt_Watermark_FilePattern")),
                new(OptionNames.Recursive, null, Msg.Get("Opt_Watermark_Recursive"), IsFlag: true),   // -r ของ watermark = --rotation
                new("overwrite", null, Msg.Get("Opt_Watermark_Overwrite"), IsFlag: true),
                new("text", "x", Msg.Get("Opt_Watermark_Text")),
                new("font", "f", Msg.Get("Opt_Watermark_Font")),
                new("font-file", null, Msg.Get("Opt_Watermark_FontFile")),
                new("font-size", "s", Msg.Get("Opt_Watermark_FontSize"), DefaultValue: "60"),
                new("color", "c", Msg.Get("Opt_Watermark_Color"), DefaultValue: "#999999"),
                new("opacity", null, Msg.Get("Opt_Watermark_Opacity"), DefaultValue: "0.3"),
                new("rotation", "r", Msg.Get("Opt_Watermark_Rotation"), DefaultValue: "45"),
                new("position", "p", "center, top-left, top-center, top-right, middle-left, middle-right, bottom-left, bottom-center, bottom-right, tile", DefaultValue: "center"),
                new("margin", null, Msg.Get("Opt_Watermark_Margin"), DefaultValue: "36"),
                new("tile-gap", null, Msg.Get("Opt_Watermark_TileGap"), DefaultValue: "80"),
                new("behind", null, Msg.Get("Opt_Watermark_Behind"), IsFlag: true),
                new("pages", null, Msg.Get("Opt_Watermark_Pages"), DefaultValue: "all"),
                new(OptionNames.Threads, "t", ThreadsPerFile),
            ],
            Examples =
            [
                "watermark -i D:\\in\\doc.pdf --text \"เอกสารลับ\" --font Tahoma",
                "watermark -i D:\\in\\doc.pdf --text \"สำเนา\\nห้ามเผยแพร่\" --font-file D:\\fonts\\THSarabunNew.ttf -s 80 --opacity 0.2",
                "watermark -i D:\\in -o D:\\out --text \"CONFIDENTIAL - {date}\" --position tile -s 28 -r 30 -t 8",
                "watermark -i D:\\in -o D:\\out --recursive --file-pattern \"Bill_*.pdf\" --text \"COPY\"",
                "watermark -i D:\\in -o D:\\out --text \"COPY\" --overwrite",
                "watermark -i D:\\in\\doc.pdf --text \"หน้า {page}/{pages}\" --font Tahoma -p bottom-right -r 0 -s 10 --opacity 1 -c #333333",
            ],
            Handler = WatermarkCommand.Run,
        };

        public static readonly CommandDefinition InstallLicense = new()
        {
            Name = "install-license",
            Aliases = ["license"],
            MenuTitle = "Install IText License",
            Description = Msg.Get("Cmd_InstallLicense_Desc"),
            Options =
            [
                new("file", "f", Msg.Get("Opt_License_File")),
                new("skip-verify", null, Msg.Get("Opt_License_SkipVerify"), IsFlag: true),
                new("status", null, Msg.Get("Opt_License_Status"), IsFlag: true),
                new("remove", null, Msg.Get("Opt_License_Remove"), IsFlag: true),
            ],
            Examples = ["install-license -f D:\\keys\\itextkey.json", "install-license --status"],
            Handler = InstallLicenseCommand.Run,
        };

        public static readonly CommandDefinition SetLogPath = new()
        {
            Name = "set-log-path",
            Aliases = ["logpath"],
            MenuTitle = "Set IText Log Path",
            Description = Msg.Get("Cmd_SetLogPath_Desc"),
            Options =
            [
                new("path", "p", Msg.Get("Opt_LogPath_Path")),
                new("report-path", "r", Msg.Get("Opt_LogPath_ReportPath")),
                new("show", null, Msg.Get("Opt_LogPath_Show"), IsFlag: true),
                new("reset", null, Msg.Get("Opt_LogPath_Reset"), IsFlag: true),
            ],
            Examples =
            [
                "set-log-path -p D:\\logs\\itext",
                "set-log-path -r D:\\logs\\itext-license-report",
                "set-log-path -p D:\\logs\\itext -r D:\\reports\\itext",
                "set-log-path --show",
            ],
            Handler = SetLogPathCommand.Run,
        };

        public static readonly CommandDefinition Fonts = new()
        {
            Name = "fonts",
            MenuTitle = Msg.Get("Cmd_Fonts_Menu"),
            Description = Msg.Get("Cmd_Fonts_Desc"),
            Options =
            [
                new("filter", "f", Msg.Get("Opt_Fonts_Filter")),
                new("refresh", "r", Msg.Get("Opt_Fonts_Refresh"), IsFlag: true),
                new("path", null, Msg.Get("Opt_Fonts_Path"), IsFlag: true),
            ],
            Examples =
            [
                "fonts",
                "fonts --filter sarabun",
                "fonts --refresh",
            ],
            Handler = FontsCommand.Run,
        };

        public static readonly CommandDefinition Help = new()
        {
            Name = "help",
            MenuTitle = "Help",
            Description = Msg.Get("Cmd_Help_Desc"),
            Handler = _ => { HelpPrinter.PrintGeneral(); return ExitCodes.Success; },
        };

        /// <summary>ลำดับเมนู</summary>
        public static IReadOnlyList<CommandDefinition> MenuItems { get; } =
            [SplitPdf, Pdf2Html, Html2Pdf, Pdf2Data, Extract, Redact, Watermark, Encrypt, Decrypt, InstallLicense, SetLogPath, Fonts, Help];

        public static IReadOnlyList<CommandDefinition> All => MenuItems;

        public static CommandDefinition? Find(string name) => All.FirstOrDefault(c => c.Matches(name));
    }
}
