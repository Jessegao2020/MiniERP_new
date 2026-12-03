using ClosedXML.Excel;
using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Editable packing-list sheets, using the shared sales-document branding and print settings.</summary>
public static class PackingListXlsxExporter
{
    private const int LastColumn = 9;
    // The shared footer separator starts at 690 pt. Reserve 18 pt for a
    // continuation notice on non-final sheets instead of wasting 40 pt.
    private const double BodyLimit = 672;
    private const double SectionHeaderHeight = 38;
    private const double SummaryRowHeight = 13;
    private const double SummaryGap = 7;
    private const double SummaryHeight = SummaryGap + 5 * SummaryRowHeight;
    private static readonly double[] Widths = { 7, 5, 13, 6, 6, 6, 6.5, 6.5, 7.5 };

    public static void Export(PackingList packing, Stream output)
        => Export(packing, DocumentRenderContext.Legacy, output);

    public static void Export(PackingList packing, DocumentRenderContext context, Stream output)
    {
        if (packing.Items.Count == 0 || packing.Packages.Count == 0)
            throw new InvalidOperationException("A packing list requires goods and package rows before export.");

        using var workbook = new XLWorkbook();
        var pages = new List<Page>();
        Page NewPage()
        {
            var sheet = workbook.Worksheets.Add($"Page {pages.Count + 1}");
            for (var c = 1; c <= Widths.Length; c++) sheet.Column(c).Width = Widths[c - 1];
            sheet.Columns(10, 12).Hide(); // formula helpers outside the print area
            SalesXlsxRenderer.BuildBrandHeader(sheet, context, compact: false, lastColumn: LastColumn);
            var title = sheet.Range("A4:I4").Merge();
            title.Value = "Packing List";
            title.Style.Font.Bold = true;
            title.Style.Font.FontSize = 24;
            title.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            sheet.Row(4).Height = 30;
            sheet.Row(5).Height = 14;
            var page = new Page(sheet, pages.Count == 0 ? BuildFirstHeader(sheet, packing) : 6);
            if (pages.Count > 0)
            {
                var number = sheet.Range("A5:I5").Merge();
                number.Value = $"{packing.PackingListNumber} — continued";
                number.Style.Font.Italic = true;
                number.Style.Font.FontSize = 7;
                number.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
            pages.Add(page);
            return page;
        }

        var current = NewPage();
        void EnsureRow(string section, double height)
        {
            var headerHeight = section == current.Section ? 0 : SectionHeaderHeight;
            if (HeightBefore(current) + headerHeight + height > BodyLimit)
                current = NewPage();
            if (current.Section != section) BeginSection(current, section);
        }

        var itemNumber = 1;
        foreach (var item in packing.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id))
        {
            var detail = string.Join(Environment.NewLine,
                new[] { item.ArticleName, item.Description, item.Specification }
                    .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct());
            var height = TextHeight(detail, 36);
            EnsureRow("Goods", height);
            var r = current.Row++;
            var sheet = current.Sheet;
            sheet.Cell(r, 1).Value = itemNumber++;
            sheet.Range(r, 2, r, 6).Merge().Value = detail;
            sheet.Range(r, 7, r, 8).Merge().Value = item.Quantity;
            sheet.Cell(r, 9).Value = item.Unit;
            sheet.Cell(r, 7).Style.NumberFormat.Format = "0.####";
            StyleRow(sheet, r, height);
            current.Goods.Add(r);
        }

        foreach (var package in packing.Packages.OrderBy(p => p.SortOrder).ThenBy(p => p.Id))
        {
            var height = TextHeight(package.Contents, 13);
            EnsureRow("Packages / Cartons", height);
            var r = current.Row++;
            var sheet = current.Sheet;
            sheet.Cell(r, 1).Value = package.CartonNumber;
            sheet.Cell(r, 2).Value = Math.Max(1, package.PackageCount);
            sheet.Cell(r, 3).Value = package.Contents ?? string.Empty;
            sheet.Cell(r, 4).Value = package.LengthCm;
            sheet.Cell(r, 5).Value = package.WidthCm;
            sheet.Cell(r, 6).Value = package.HeightCm;
            sheet.Cell(r, 7).Value = package.NetWeightKg;
            sheet.Cell(r, 8).Value = package.GrossWeightKg;
            sheet.Cell(r, 9).FormulaA1 = $"ROUND(D{r}*E{r}*F{r}/1000000,4)";
            sheet.Cell(r, 10).FormulaA1 = $"B{r}*G{r}";
            sheet.Cell(r, 11).FormulaA1 = $"B{r}*H{r}";
            sheet.Cell(r, 12).FormulaA1 = $"B{r}*I{r}";
            sheet.Range(r, 4, r, 8).Style.NumberFormat.Format = "0.###";
            sheet.Cell(r, 9).Style.NumberFormat.Format = "0.0000";
            StyleRow(sheet, r, height);
            current.Packages.Add(r);
        }

        string Sum(string column, bool goods)
        {
            var refs = pages.Select(p => (p.Sheet.Name, Rows: goods ? p.Goods : p.Packages))
                .Where(p => p.Rows.Count > 0)
                .Select(p => $"'{p.Name}'!{column}{p.Rows[0]}:{column}{p.Rows[^1]}");
            return $"SUM({string.Join(",", refs)})";
        }
        if (HeightBefore(current) + SummaryHeight > BodyLimit) current = NewPage();
        var summary = new[]
        {
            ("Total Qty", Sum("G", true), "0.####"),
            ("Total Cartons", Sum("B", false), "0"),
            ("Total N.W. (kg)", Sum("J", false), "0.###"),
            ("Total G.W. (kg)", Sum("K", false), "0.###"),
            ("Total CBM", Sum("L", false), "0.0000")
        };
        current.Sheet.Row(current.Row++).Height = SummaryGap;
        foreach (var (label, formula, format) in summary)
        {
            var r = current.Row++;
            var sheet = current.Sheet;
            sheet.Range(r, 1, r, 6).Merge().Value = label;
            sheet.Range(r, 7, r, 9).Merge();
            sheet.Cell(r, 7).FormulaA1 = formula;
            sheet.Cell(r, 7).Style.NumberFormat.Format = format;
            sheet.Range(r, 1, r, 9).Style.Font.Bold = true;
            sheet.Range(r, 1, r, 9).Style.Font.FontSize = 9;
            sheet.Row(r).Height = SummaryRowHeight;
        }

        if (!string.IsNullOrWhiteSpace(packing.Remarks))
        {
            var height = TextHeight(packing.Remarks, 90);
            if (HeightBefore(current) + height + 18 > BodyLimit) current = NewPage();
            var r = current.Row++;
            current.Sheet.Range(r, 1, r, 9).Merge().Value = "Remarks: " + packing.Remarks;
            StyleRow(current.Sheet, r, height + 10);
        }

        for (var i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            if (i < pages.Count - 1)
            {
                var note = p.Sheet.Range(p.Row, 1, p.Row, 9).Merge();
                note.Value = "Continued on next page";
                note.Style.Font.Italic = true;
                note.Style.Font.FontSize = 7;
                note.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                p.Sheet.Row(p.Row++).Height = 18;
            }
            var footerRow = SalesXlsxRenderer.BuildFooter(p.Sheet, p.Row, i + 1, pages.Count, context, LastColumn) - 4;
            var used = p.Sheet.RangeUsed();
            if (used is not null) used.Style.Font.FontName = "DejaVu Sans";
            XlsxPageLayout.AlignFooterBankLabels(p.Sheet, footerRow);
            XlsxPageLayout.ApplyOfficialLogo(p.Sheet, context);
            XlsxPageLayout.ConfigurePrint(p.Sheet, "I");
        }
        XlsxPageLayout.SaveActualSize(workbook, output);
    }

    private static int BuildFirstHeader(IXLWorksheet sheet, PackingList p)
    {
        sheet.Range("A6:D6").Merge().Value = "CUSTOMER";
        sheet.Range("A6:D6").Style.Font.Bold = true;
        var lines = new[] { p.CustomerNameSnapshot, p.CustomerContactSnapshot }
            .Concat((CountryRegionNames.ExpandAddressCountry(p.CustomerAddressSnapshot) ?? string.Empty)
                .Replace("\r\n", "\n").Split('\n'))
            .Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
        for (var i = 0; i < 8; i++)
            sheet.Range(7 + i, 1, 7 + i, 4).Merge().Value = i < lines.Length ? lines[i] : string.Empty;

        var meta = new (string Label, string? Value)[]
        {
            ("Packing List No.", p.PackingListNumber), ("Date", p.PackingDate.ToString("MM.dd.yyyy")),
            ("Contact", p.SalesContactNameSnapshot), ("Phone", p.SalesContactPhoneSnapshot),
            ("Email", p.SalesContactEmailSnapshot), ("Delivery Term", p.DeliveryTerm),
            ("Customer PO", p.CustomerPoNumber), ("PO Date", p.CustomerPoDate?.ToString("MM.dd.yyyy")),
            ("Source", p.SourceDocumentNumber)
        };
        for (var i = 0; i < meta.Length; i++)
        {
            var r = i + 6;
            sheet.Range(r, 5, r, 6).Merge().Value = meta[i].Label;
            sheet.Range(r, 5, r, 6).Style.Font.Bold = true;
            sheet.Range(r, 7, r, 9).Merge().Value = meta[i].Value ?? string.Empty;
            // Compact ordinary metadata, but retain room for a long value.
            var value = meta[i].Value ?? string.Empty;
            var customerLine = i > 0 && i - 1 < lines.Length ? lines[i - 1] : string.Empty;
            sheet.Row(r).Height = Math.Max(14d, Math.Max(HeaderTextHeight(value, 26),
                HeaderTextHeight(customerLine, 34)));
        }
        sheet.Range("A6:I14").Style.Font.FontSize = 8;
        sheet.Range("A6:I14").Style.Alignment.WrapText = true;
        sheet.Range("A6:I14").Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        sheet.Row(15).Height = 8;
        return 16;
    }

    private static void BeginSection(Page p, string section)
    {
        p.Section = section;
        var sheet = p.Sheet;
        var r = p.Row++;
        sheet.Range(r, 1, r, 9).Merge().Value = section;
        sheet.Range(r, 1, r, 9).Style.Font.Bold = true;
        sheet.Range(r, 1, r, 9).Style.Font.FontSize = 10;
        sheet.Row(r).Height = 16;
        r = p.Row++;
        if (section == "Goods")
        {
            sheet.Cell(r, 1).Value = "Item";
            sheet.Range(r, 2, r, 6).Merge().Value = "Product";
            sheet.Range(r, 7, r, 8).Merge().Value = "Qty";
            sheet.Cell(r, 9).Value = "Unit";
        }
        else
        {
            var labels = new[] { "Carton No.", "Count", "Contents", "L (cm)", "W (cm)", "H (cm)", "N.W. (kg)", "G.W. (kg)", "CBM" };
            for (var c = 0; c < labels.Length; c++) sheet.Cell(r, c + 1).Value = labels[c];
        }
        var header = sheet.Range(r, 1, r, 9);
        header.Style.Font.Bold = true;
        header.Style.Font.FontSize = 7.8;
        header.Style.Alignment.WrapText = true;
        header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        sheet.Row(r).Height = 22;
    }

    private static void StyleRow(IXLWorksheet sheet, int row, double height)
    {
        var range = sheet.Range(row, 1, row, 9);
        range.Style.Font.FontSize = 8;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        range.Style.Alignment.WrapText = true;
        range.Style.Border.BottomBorder = XLBorderStyleValues.Hair;
        sheet.Row(row).Height = height;
    }
    private static double HeaderTextHeight(string? text, int width)
    {
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n')
            .Sum(line => Math.Max(1, (int)Math.Ceiling(line.Length / (double)width)));
        return Math.Max(14d, lines * 11d + 3d);
    }

    private static double TextHeight(string? text, int width)
    {
        var lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n')
            .Sum(line => Math.Max(1, (int)Math.Ceiling(line.Length / (double)width)));
        return Math.Clamp(12 + lines * 12, 24, 300);
    }
    private static double HeightBefore(Page p)
        => Enumerable.Range(1, p.Row - 1).Sum(r => p.Sheet.Row(r).Height);

    private sealed class Page
    {
        public Page(IXLWorksheet sheet, int row) { Sheet = sheet; Row = row; }
        public IXLWorksheet Sheet { get; }
        public int Row { get; set; }
        public string? Section { get; set; }
        public List<int> Goods { get; } = new();
        public List<int> Packages { get; } = new();
    }
}
