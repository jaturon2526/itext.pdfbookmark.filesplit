using System.Collections;

namespace itext.pdfbookmark.filesplit.Pdf.Templating
{
    /// <summary>
    /// แบ่งรายการ (เช่น transactions) เป็นหน้าตามจำนวนแถวคงที่ พร้อมยอดยกมา/ยอดยกไป
    ///
    /// ผลลัพธ์ที่ template ใช้ได้ (ชื่อตามนี้):
    ///   pages                  รายการหน้า
    ///   page.number / .count   เลขหน้าในส่วนนี้ / จำนวนหน้าของส่วนนี้
    ///   page.is_first / .is_last
    ///   page.rows              แถวของหน้านั้น
    ///   page.carry_in.Amount   ยอดยกมา (ก่อนหน้านี้)
    ///   page.page_total.Amount ยอดรวมเฉพาะหน้านี้
    ///   page.carry_out.Amount  ยอดยกไป (สะสมถึงหน้านี้)
    ///   row._running.Amount    ยอดสะสมถึงแถวนั้น (เช่น running balance)
    ///   grand_total.Amount     ยอดรวมทั้งหมด (ใช้ได้ทุก section)
    /// </summary>
    internal static class PagingBuilder
    {
        public static (List<DataRecord> Pages, DataRecord GrandTotal) Build(DataRecord record, PagingSettings paging)
        {
            var rows = ReadRows(record, paging.Items);
            var carry = OpeningBalances(record, paging);

            var pages = new List<DataRecord>();
            int index = 0;
            do
            {
                int size = pages.Count == 0 && paging.FirstPageRows.HasValue ? paging.FirstPageRows.Value : paging.RowsPerPage;
                // GetRange = O(จำนวนแถวในหน้า) — Skip/Take ในลูปเดิมไล่จากแถวแรกทุกหน้า (O(n²) เมื่อรายการยาว)
                var pageRows = rows.GetRange(index, Math.Min(size, rows.Count - index));
                index += pageRows.Count;
                pages.Add(BuildPage(pages.Count, pageRows, paging.SumFields, carry));
            }
            while (index < rows.Count);   // อย่างน้อย 1 หน้า แม้ไม่มีรายการ

            for (int i = 0; i < pages.Count; i++)
            {
                pages[i]["count"] = pages.Count;
                pages[i]["is_last"] = i == pages.Count - 1;
            }

            return (pages, Snapshot(carry));
        }

        private static List<object?> ReadRows(DataRecord record, string itemsName)
        {
            var rows = new List<object?>();
            if (record.TryGetValue(itemsName, out var items) && items is IEnumerable enumerable and not string)
            {
                foreach (var item in enumerable) rows.Add(item);
            }
            return rows;
        }

        /// <summary>ยอดยกมาเริ่มต้นของแต่ละ field จาก field ของเอกสาร (paging.opening)</summary>
        private static Dictionary<string, decimal> OpeningBalances(DataRecord record, PagingSettings paging)
        {
            var carry = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (string field in paging.SumFields)
            {
                carry[field] = paging.Opening.TryGetValue(field, out var openingField) && record.TryGetValue(openingField, out var opening)
                    ? ValueConverter.ToDecimal(opening)
                    : 0m;
            }
            return carry;
        }

        /// <summary>สร้าง 1 หน้า: รวมยอดของหน้า สะสมยอดยกไป และใส่ _running ให้ทุกแถว</summary>
        private static DataRecord BuildPage(int pageIndex, List<object?> pageRows, List<string> sumFields, Dictionary<string, decimal> carry)
        {
            var carryIn = Snapshot(carry);
            var pageTotal = sumFields.ToDictionary(f => f, _ => 0m, StringComparer.OrdinalIgnoreCase);

            foreach (var fields in pageRows.OfType<IDictionary<string, object?>>())
            {
                foreach (string field in sumFields)
                {
                    decimal value = fields.TryGetValue(field, out var v) ? ValueConverter.ToDecimal(v) : 0m;
                    pageTotal[field] += value;
                    carry[field] += value;
                }
                fields["_running"] = Snapshot(carry);
            }

            return new DataRecord
            {
                ["number"] = pageIndex + 1,
                ["rows"] = pageRows,
                ["carry_in"] = carryIn,
                ["page_total"] = Snapshot(pageTotal),
                ["carry_out"] = Snapshot(carry),
                ["is_first"] = pageIndex == 0,
            };
        }

        private static DataRecord Snapshot(Dictionary<string, decimal> values)
        {
            var record = new DataRecord();
            foreach (var (k, v) in values) record[k] = v;
            return record;
        }
    }
}
