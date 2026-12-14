using System.Diagnostics;
using iText.Kernel.Pdf;
using itext.pdfbookmark.filesplit.Logging;
using itext.pdfbookmark.filesplit.Localization;

namespace itext.pdfbookmark.filesplit.Pdf
{
    /// <summary>
    /// ขั้นวางแผน (ทำครั้งเดียว, single thread): อ่าน bookmark แล้วคำนวณว่าไฟล์ผลลัพธ์แต่ละไฟล์ใช้หน้าไหน
    ///
    /// ออกแบบสำหรับ bookmark หลักแสน-ล้านรายการ:
    /// - อ่าน /Outlines จาก dictionary ตรงๆ ไม่เรียก PdfDocument.GetOutlines()
    ///   (GetOutlines สร้าง PdfOutline ทุกตัว + resolve destination ทุกตัว และเปิด "outline mode"
    ///    ทำให้ CopyPagesTo ต้องคัดลอก outline ทุกครั้ง ช้ามากเมื่อ bookmark มีจำนวนมาก)
    /// - สร้างตาราง page object number → เลขหน้า ครั้งเดียว O(n)
    ///   (PdfDocument.GetPageNumber(PdfDictionary) ค้นแบบเส้นตรง O(n) ต่อครั้ง → รวมเป็น O(n²))
    /// - Release() object ที่อ่านแล้วเพื่อไม่ให้ค้างในหน่วยความจำ
    /// </summary>
    internal sealed class SplitPlanner
    {
        private const int MaxDepth = 64;

        private readonly PdfDocument _document;
        private readonly PdfDictionary _catalog;
        private Dictionary<int, int>? _pageByObjectNumber;
        private Dictionary<string, PdfObject>? _namedDestinations;

        private SplitPlanner(PdfDocument document)
        {
            _document = document;
            _catalog = document.GetCatalog().GetPdfObject();
        }

        public static SplitPlan CreatePlan(string inputFile, string bookmarkTarget)
        {
            var stopwatch = Stopwatch.StartNew();
            using var document = OpenAndCheck(inputFile);
            return new SplitPlanner(document).Build(bookmarkTarget.Trim(), stopwatch);
        }

        /// <summary>ใช้ index file แทน bookmark: เปิด PDF แค่เพื่ออ่านจำนวนหน้า (ไม่อ่าน outline / page tree)</summary>
        public static SplitPlan CreatePlanFromIndex(string inputFile, string indexFile)
        {
            var stopwatch = Stopwatch.StartNew();
            int totalPages;
            using (var document = OpenAndCheck(inputFile))
            {
                totalPages = document.GetNumberOfPages();
            }

            var plan = SplitIndexFile.Read(indexFile, totalPages, stopwatch);
            if (plan.RenamedFiles > 0)
            {
                AppLog.Warn(Msg.F("Planner_IndexRenamed", plan.RenamedFiles));
            }
            return plan;
        }

        private static PdfDocument OpenAndCheck(string inputFile)
        {
            var document = PdfDocuments.OpenRead(inputFile);
            if (document.GetReader().HasRebuiltXref())
            {
                AppLog.Warn(Msg.Get("Planner_XrefRebuilt"));
            }
            return document;
        }

        private SplitPlan Build(string target, Stopwatch stopwatch)
        {
            int totalPages = _document.GetNumberOfPages();

            var targets = FindTargets(target);
            if (targets.Count == 0)
            {
                AppLog.Warn(Msg.F("Planner_BookmarkNotFound", target));
                return new SplitPlan(totalPages, 0, [], 0, 0, stopwatch.Elapsed);
            }

            BuildPageMap(totalPages);
            AppLog.Info(Msg.F("Planner_PageTree", _pageByObjectNumber!.Count, stopwatch.Elapsed.TotalSeconds));

            var (entries, skipped) = CollectEntries(targets, totalPages);
            if (skipped > 0)
            {
                AppLog.Warn(Msg.F("Planner_SkippedBookmarks", skipped));
            }

            // เรียงตามหน้า (หน้าเท่ากันคงลำดับเดิม) → งานที่อยู่ติดกันใช้หน้าใกล้กัน ช่วยให้ cache ของ reader มีประโยชน์
            entries.Sort((a, b) => a.Page != b.Page ? a.Page.CompareTo(b.Page) : a.Order.CompareTo(b.Order));

            var names = new SplitFileNames(entries.Count);
            var jobs = CreateJobs(entries, totalPages, names);
            if (names.RenamedCount > 0) AppLog.Warn(Msg.F("Planner_Renamed", names.RenamedCount));

            return new SplitPlan(totalPages, entries.Count + skipped, jobs, skipped, names.RenamedCount, stopwatch.Elapsed);
        }

        /// <summary>อ่านลูกของ bookmark เป้าหมาย → (ลำดับ, ชื่อ, หน้า) ข้ามรายการที่หาเลขหน้าไม่ได้</summary>
        private (List<(int Order, string Title, int Page)> Entries, int Skipped) CollectEntries(List<PdfDictionary> targets, int totalPages)
        {
            var entries = new List<(int Order, string Title, int Page)>();
            int skipped = 0;
            foreach (var item in targets.SelectMany(Children))
            {
                string title = Title(item);
                int page = ResolveOutlinePage(item);
                item.Release();   // ไม่ใช้แล้ว คืนหน่วยความจำ

                if (page < 1 || page > totalPages)
                {
                    skipped++;
                    AppLog.FileOnlyWarn(Msg.F("Planner_NoPage", title));
                    continue;
                }
                entries.Add((entries.Count, title, page));
            }
            return (entries, skipped);
        }

        /// <summary>ช่วงหน้าของแต่ละไฟล์ = ตั้งแต่หน้าของ bookmark ถึงก่อนหน้าของ bookmark ถัดไป</summary>
        private static List<SplitJob> CreateJobs(List<(int Order, string Title, int Page)> entries, int totalPages, SplitFileNames names)
        {
            var jobs = new List<SplitJob>(entries.Count);
            int samePage = 0;

            for (int i = 0; i < entries.Count; i++)
            {
                int start = entries[i].Page;
                int end;
                if (i == entries.Count - 1)
                {
                    end = totalPages;
                }
                else if (entries[i + 1].Page == start)
                {
                    end = start;   // bookmark ถัดไปอยู่หน้าเดียวกัน → 1 หน้า (เหมือนโค้ดเดิม)
                    samePage++;
                    AppLog.FileOnlyWarn(Msg.F("Planner_SamePageDetail", entries[i].Title, entries[i + 1].Title, start));
                }
                else
                {
                    end = entries[i + 1].Page - 1;
                }

                jobs.Add(new SplitJob(i + 1, entries[i].Title, names.Next(entries[i].Title, i + 1), start, end));
            }

            if (samePage > 0) AppLog.Warn(Msg.F("Planner_SamePage", samePage));
            return jobs;
        }

        // ------------------------------------------------------------------ outlines

        /// <summary>
        /// 1) ชื่อตรงตัวทุกระดับ  2) ถ้าไม่พบและมีจุด → path จากชั้นบนสุด เช่น "a.b.c" = a → b → c
        /// </summary>
        private List<PdfDictionary> FindTargets(string target)
        {
            var root = _catalog.GetAsDictionary(PdfName.Outlines);
            if (root == null) return [];

            var exact = new List<PdfDictionary>();
            FindExact(root, target, exact, 0);
            if (exact.Count > 0 || !target.Contains('.', StringComparison.Ordinal))
            {
                return exact;
            }

            var level = new List<PdfDictionary> { root };
            foreach (string segment in target.Split('.', StringSplitOptions.TrimEntries))
            {
                level = level.SelectMany(Children).Where(c => Title(c) == segment).ToList();
                if (level.Count == 0) return level;
            }

            AppLog.Info(Msg.F("Planner_BookmarkPath", string.Join(" > ", target.Split('.'))));
            return level;
        }

        private static void FindExact(PdfDictionary node, string target, List<PdfDictionary> found, int depth)
        {
            if (depth > MaxDepth) return;
            foreach (var child in Children(node))
            {
                if (Title(child) == target)
                {
                    found.Add(child);          // ไม่ลงไปค้นใต้ตัวที่เจอแล้ว (ลูกหลายแสนตัวอยู่ในนี้)
                }
                else
                {
                    FindExact(child, target, found, depth + 1);
                }
            }
        }

        /// <summary>ไล่ /First → /Next พร้อมกันวนซ้ำกรณีไฟล์เสีย</summary>
        private static IEnumerable<PdfDictionary> Children(PdfDictionary parent)
        {
            var visited = new HashSet<int>();
            var item = parent.GetAsDictionary(PdfName.First);
            while (item != null)
            {
                var reference = item.GetIndirectReference();
                if (reference != null && !visited.Add(reference.GetObjNumber()))
                {
                    AppLog.Warn(Msg.Get("Planner_Loop"));
                    yield break;
                }

                var next = item.GetAsDictionary(PdfName.Next);
                yield return item;
                item = next;
            }
        }

        private static string Title(PdfDictionary item) =>
            item.GetAsString(PdfName.Title)?.ToUnicodeString()?.Trim() ?? "";

        // ------------------------------------------------------------------ pages

        private void BuildPageMap(int totalPages)
        {
            var walker = new PageTreeWalker(totalPages);
            var root = _catalog.GetAsDictionary(PdfName.Pages);
            if (root != null) walker.Walk(root, 0);

            if (walker.PageCount != totalPages)
            {
                AppLog.Warn(Msg.F("Planner_PageCountMismatch", walker.PageCount, totalPages));
            }
            _pageByObjectNumber = walker.PageByObjectNumber;
        }

        /// <summary>ไล่ page tree ครั้งเดียว: object number ของหน้า → เลขหน้า (กันวนซ้ำ + จำกัดความลึก)</summary>
        private sealed class PageTreeWalker
        {
            private readonly HashSet<int> _visitedNodes = new();

            public PageTreeWalker(int capacity)
            {
                PageByObjectNumber = new Dictionary<int, int>(capacity);
            }

            public Dictionary<int, int> PageByObjectNumber { get; }
            public int PageCount { get; private set; }

            public void Walk(PdfDictionary node, int depth)
            {
                if (depth > MaxDepth) return;
                var kids = node.GetAsArray(PdfName.Kids);
                if (kids == null) return;

                for (int i = 0; i < kids.Size(); i++)
                {
                    PdfObject raw = kids.Get(i, false);
                    var reference = raw as PdfIndirectReference;
                    if ((reference != null ? reference.GetRefersTo() : raw) is PdfDictionary kid)
                    {
                        Visit(kid, reference, depth);
                    }
                }
            }

            private void Visit(PdfDictionary kid, PdfIndirectReference? reference, int depth)
            {
                var type = kid.GetAsName(PdfName.Type);
                bool isNode = PdfName.Pages.Equals(type) || (type == null && kid.ContainsKey(PdfName.Kids));
                if (isNode)
                {
                    if (reference == null || _visitedNodes.Add(reference.GetObjNumber())) Walk(kid, depth + 1);
                    return;
                }

                PageCount++;
                if (reference != null) PageByObjectNumber.TryAdd(reference.GetObjNumber(), PageCount);
                kid.Release();   // ใช้แค่ object number พอ ไม่ต้องเก็บเนื้อหน้า
            }
        }

        // ------------------------------------------------------------------ destinations

        private int ResolveOutlinePage(PdfDictionary item)
        {
            PdfObject? destination = item.Get(PdfName.Dest);
            if (destination == null)
            {
                var action = item.GetAsDictionary(PdfName.A);
                if (action != null && PdfName.GoTo.Equals(action.GetAsName(PdfName.S)))
                {
                    destination = action.Get(PdfName.D);
                }
            }
            return ResolveDestination(destination, 0);
        }

        private int ResolveDestination(PdfObject? destination, int depth)
        {
            if (destination == null || depth > 4) return -1;
            if (destination is PdfIndirectReference reference)
            {
                destination = reference.GetRefersTo();
            }

            switch (destination)
            {
                case PdfArray array when array.Size() > 0:
                    PdfObject first = array.Get(0, false);   // false = ได้ reference ไม่ต้องโหลด page
                    if (first is PdfIndirectReference pageReference)
                    {
                        return PageOf(pageReference.GetObjNumber());
                    }
                    if (first is PdfDictionary pageDictionary && pageDictionary.GetIndirectReference() is { } directReference)
                    {
                        return PageOf(directReference.GetObjNumber());
                    }
                    if (first is PdfNumber number)             // บางไฟล์ใช้เลขหน้า (เริ่ม 0)
                    {
                        return number.IntValue() + 1;
                    }
                    return -1;

                case PdfDictionary dictionary:                 // { /D [page /XYZ ...] }
                    return ResolveDestination(dictionary.Get(PdfName.D), depth + 1);

                case PdfString text:
                    return ResolveDestination(LookupNamed(text.GetValue()), depth + 1);

                case PdfName name:
                    return ResolveDestination(LookupNamed(name.GetValue()), depth + 1);

                default:
                    return -1;
            }
        }

        private int PageOf(int objectNumber) =>
            _pageByObjectNumber!.TryGetValue(objectNumber, out int page) ? page : -1;

        private PdfObject? LookupNamed(string name)
        {
            _namedDestinations ??= BuildNamedDestinations();
            return _namedDestinations.TryGetValue(name, out var value) ? value : null;
        }

        private Dictionary<string, PdfObject> BuildNamedDestinations()
        {
            var map = new Dictionary<string, PdfObject>(StringComparer.Ordinal);

            // PDF 1.2+: /Root /Names /Dests (name tree)
            var tree = _catalog.GetAsDictionary(PdfName.Names)?.GetAsDictionary(PdfName.Dests);
            if (tree != null) WalkNameTree(tree, map, 0);

            // PDF 1.1: /Root /Dests
            var legacy = _catalog.GetAsDictionary(PdfName.Dests);
            if (legacy != null)
            {
                foreach (var key in legacy.KeySet())
                {
                    var value = legacy.Get(key, false);
                    if (value != null) map.TryAdd(key.GetValue(), value);
                }
            }

            AppLog.Info(Msg.F("Planner_NamedDests", map.Count));
            return map;
        }

        private static void WalkNameTree(PdfDictionary node, Dictionary<string, PdfObject> map, int depth)
        {
            if (depth > MaxDepth) return;

            var names = node.GetAsArray(PdfName.Names);
            if (names != null)
            {
                for (int i = 0; i + 1 < names.Size(); i += 2)
                {
                    var key = names.GetAsString(i);
                    var value = names.Get(i + 1, false);
                    if (key != null && value != null) map.TryAdd(key.GetValue(), value);
                }
            }

            var kids = node.GetAsArray(PdfName.Kids);
            if (kids != null)
            {
                for (int i = 0; i < kids.Size(); i++)
                {
                    var kid = kids.GetAsDictionary(i);
                    if (kid != null) WalkNameTree(kid, map, depth + 1);
                }
            }
        }
    }
}
