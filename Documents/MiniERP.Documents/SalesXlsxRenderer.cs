using ClosedXML.Excel;
using MiniERP.Domain;
using SkiaSharp;

namespace MiniERP.Documents;

internal static class SalesXlsxRenderer
{
    // Keep these pagination numbers in sync with ContractPdfExporter. Non-final
    // pages may use the available body area; the final item is checked against a
    // smaller limit so Total / Terms / signatures still fit on the last page.
    private const float FirstPageItemsStartY = 350f;
    private const float ContinuationItemsStartY = 142f;
    private const float NonFinalItemsLimitY = 700f;
    private const float FinalItemsLimitY = 610f;
    private const double FooterTopHeight = 690d;
    private const double SignatureTopHeight = 620d;

    private static readonly SKTypeface DetailTypeface =
        SKTypeface.FromFamilyName("DejaVu Sans", SKFontStyle.Normal) ?? SKTypeface.Default;

    public static IReadOnlyList<int> Export(SalesXlsxDocument document, DocumentRenderContext context, Stream output)
    {
        if (document.Items.Count == 0)
            throw new InvalidOperationException("The document needs at least one item before it can be exported.");

        var pages = BuildPages(document.Items);

        using var workbook = new XLWorkbook();
        var pageAmountReferences = new List<string>();
        var footerRows = new List<int>();

        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var pageNumber = pageIndex + 1;
            var page = pages[pageIndex];
            var sheet = workbook.Worksheets.Add($"Page {pageNumber}");
            ConfigurePage(sheet);

            var tableHeaderRow = pageIndex == 0
                ? BuildFirstPageHeader(sheet, document, context)
                : BuildContinuationHeader(sheet, document, context);

            BuildTableHeader(sheet, document.Currency, tableHeaderRow);
            var itemsResult = BuildItems(
                sheet,
                page.Items,
                page.StartItemNumber,
                tableHeaderRow + 1,
                pageNumber);
            pageAmountReferences.AddRange(itemsResult.AmountReferences);

            var row = itemsResult.EndRow + 1;
            if (page.IsLast)
                row = BuildClosingSections(sheet, document, row, pageAmountReferences);
            else
                row = BuildContinuationNotice(sheet, row);

            row = BuildFooter(sheet, row, pageNumber, pages.Count, context);
            footerRows.Add(row - 4);

            sheet.PageSetup.PageOrientation = XLPageOrientation.Portrait;
            sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
            sheet.PageSetup.FitToPages(1, 1);

            var used = sheet.RangeUsed();
            if (used is not null)
                used.Style.Font.FontName = "DejaVu Sans";
        }

        workbook.SaveAs(output);
        return footerRows;
    }

    private static void ConfigurePage(IXLWorksheet sheet)
    {
        sheet.Column(1).Width = 6;
        sheet.Column(2).Width = 12;
        sheet.Column(3).Width = 16;
        sheet.Column(4).Width = 17;
        sheet.Column(5).Width = 15;
        sheet.Column(6).Width = 8;
        sheet.Column(7).Width = 8;
        sheet.Column(8).Width = 16;
    }

    private static int BuildFirstPageHeader(IXLWorksheet sheet, SalesXlsxDocument document, DocumentRenderContext context)
    {
        BuildBrandHeader(sheet, context, compact: false);

        var title = sheet.Range("A4:H4").Merge();
        title.Value = document.Title;
        title.Style.Font.Bold = true;
        title.Style.Font.FontSize = 24;
        title.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        title.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(4).Height = 30;
        sheet.Row(5).Height = 8;

        sheet.Range("A6:D6").Merge().Value = document.HasSignatures ? "SELLER" : "SUPPLIER";
        sheet.Range("E6:H6").Merge().Value = document.HasSignatures ? "BUYER" : "CUSTOMER";
        sheet.Range("A6:H6").Style.Font.Bold = true;
        sheet.Range("A6:H6").Style.Font.FontSize = 8.8;
        sheet.Row(6).Height = 18;

        sheet.Range("A7:D7").Merge().Value = context.CompanyName;
        sheet.Range("A8:D8").Merge().Value = context.Street;
        sheet.Range("A9:D9").Merge().Value = context.CityAndCountry;

        sheet.Range("E7:H7").Merge().Value = document.CustomerName ?? string.Empty;
        sheet.Range("E8:H8").Merge().Value = document.CustomerContact ?? string.Empty;

        var printableAddress = CountryRegionNames.ExpandAddressCountry(document.CustomerAddress);
        var buyerAddress = SplitLines(printableAddress).Take(4).ToList();
        for (var index = 0; index < 4; index++)
            sheet.Range(9 + index, 5, 9 + index, 8).Merge().Value =
                index < buyerAddress.Count ? buyerAddress[index] : string.Empty;

        var parties = sheet.Range("A7:H12");
        parties.Style.Font.FontSize = 8.4;
        parties.Style.Alignment.WrapText = true;
        parties.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        for (var row = 7; row <= 12; row++)
            sheet.Row(row).Height = 15;

        sheet.Row(13).Height = 10;
        for (var index = 0; index < document.Metadata.Count; index++)
        {
            var entry = document.Metadata[index];
            AddMetaRow(sheet, 14 + index, entry.LeftLabel, entry.LeftValue, entry.RightLabel, entry.RightValue);
        }

        var metadata = sheet.Range("A14:H18");
        metadata.Style.Font.FontSize = 8.3;
        metadata.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        metadata.Style.Alignment.WrapText = true;
        sheet.Range("A14:B18").Style.Font.Bold = true;
        sheet.Range("E14:F18").Style.Font.Bold = true;
        for (var row = 14; row <= 18; row++)
            sheet.Row(row).Height = 17;

        sheet.Row(19).Height = 8;
        return 20;
    }

    private static int BuildContinuationHeader(IXLWorksheet sheet, SalesXlsxDocument document, DocumentRenderContext context)
    {
        BuildBrandHeader(sheet, context, compact: true);

        var continuation = sheet.Range("A4:H4").Merge();
        continuation.Value = $"{document.Title} {document.Number} — continued";
        continuation.Style.Font.Bold = true;
        continuation.Style.Font.FontSize = 10;
        continuation.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(4).Height = 18;
        sheet.Row(5).Height = 8;
        return 6;
    }

    internal static void BuildBrandHeader(IXLWorksheet sheet, DocumentRenderContext context, bool compact, int lastColumn = 8)
    {
        // The official raster logo is inserted by ContractXlsxPdfScaleExporter
        // after final column-width normalization. Keep this merged range empty so
        // the image is not competing with a text approximation.
        sheet.Range("A1:C2").Merge().Clear(XLClearOptions.Contents);

        var company = sheet.Range(1, 4, 1, lastColumn).Merge();
        company.Value = context.CompanyName;
        company.Style.Font.Bold = true;
        company.Style.Font.FontSize = compact ? 8.6 : 10.2;
        company.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        company.Style.Alignment.Vertical = XLAlignmentVerticalValues.Bottom;

        var tagline = sheet.Range(2, 4, 2, lastColumn).Merge();
        tagline.Value = context.Tagline;
        tagline.Style.Font.Italic = true;
        tagline.Style.Font.FontSize = 7.1;
        tagline.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        tagline.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

        sheet.Row(1).Height = compact ? 18 : 22;
        sheet.Row(2).Height = compact ? 14 : 16;
        sheet.Range(3, 1, 3, lastColumn).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        sheet.Row(3).Height = 8;
    }

    private static void AddMetaRow(
        IXLWorksheet sheet,
        int row,
        string leftLabel,
        string leftValue,
        string rightLabel,
        string rightValue)
    {
        sheet.Range(row, 1, row, 2).Merge().Value = leftLabel;
        sheet.Range(row, 3, row, 4).Merge().Value = leftValue;
        sheet.Range(row, 5, row, 6).Merge().Value = rightLabel;
        sheet.Range(row, 7, row, 8).Merge().Value = rightValue;
    }

    private static void BuildTableHeader(IXLWorksheet sheet, string currency, int row)
    {
        sheet.Cell(row, 1).Value = "Item";
        sheet.Range(row, 2, row, 4).Merge().Value = "Product";
        sheet.Cell(row, 5).Value = $"Unit Price ({currency})";
        sheet.Cell(row, 6).Value = "Qty";
        sheet.Cell(row, 7).Value = "Unit";
        sheet.Cell(row, 8).Value = "Amount";

        var header = sheet.Range(row, 1, row, 8);
        header.Style.Font.Bold = true;
        header.Style.Font.FontSize = 9;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        header.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        sheet.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        sheet.Range(row, 2, row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        sheet.Cell(row, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Cell(row, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Cell(row, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        sheet.Cell(row, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Row(row).Height = 23;
    }

    private static PageBuildResult BuildItems(
        IXLWorksheet sheet,
        IReadOnlyList<SalesXlsxLine> items,
        int startItemNumber,
        int startRow,
        int pageNumber)
    {
        var row = startRow;
        var itemNo = startItemNumber;
        var amountReferences = new List<string>();

        foreach (var item in items)
        {
            var mainRow = row;
            var detailRow = row + 1;
            var itemHeight = MeasureItemHeight(item);
            var detailHeight = Math.Max(25d, itemHeight - 18d);
            var unit = string.IsNullOrWhiteSpace(item.Unit) ? "PCS" : item.Unit;
            // Do not round the effective unit price before multiplying by quantity.
            // Domain rounds the line amount, not the intermediate unit price.
            var netPrice = item.UnitPrice * (1m - item.DiscountPercent / 100m);

            sheet.Range(mainRow, 1, detailRow, 1).Merge().Value = itemNo++;
            sheet.Range(mainRow, 2, mainRow, 4).Merge().Value = item.ArticleName;
            sheet.Range(detailRow, 2, detailRow, 4).Merge().Value = item.Description ?? string.Empty;
            sheet.Range(mainRow, 5, detailRow, 5).Merge().Value = netPrice;
            sheet.Range(mainRow, 6, detailRow, 6).Merge().Value = item.Quantity;
            sheet.Range(mainRow, 7, detailRow, 7).Merge().Value = unit;
            sheet.Range(mainRow, 8, detailRow, 8).Merge();
            sheet.Cell(mainRow, 8).FormulaA1 = $"=ROUND(E{mainRow}*F{mainRow},2)";

            var body = sheet.Range(mainRow, 1, detailRow, 8);
            body.Style.Font.FontSize = 8.5;
            body.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            sheet.Range(mainRow, 2, mainRow, 4).Style.Font.Bold = true;
            sheet.Range(mainRow, 2, mainRow, 4).Style.Font.FontSize = 9;
            sheet.Range(detailRow, 2, detailRow, 4).Style.Font.FontSize = 7.2;
            sheet.Range(detailRow, 2, detailRow, 4).Style.Alignment.WrapText = true;

            sheet.Range(mainRow, 1, detailRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Range(mainRow, 5, detailRow, 6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            sheet.Range(mainRow, 7, detailRow, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            sheet.Range(mainRow, 8, detailRow, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;

            // Match the PDF display precision without rounding the stored numeric value.
            sheet.Cell(mainRow, 5).Style.NumberFormat.Format = "#,##0.00";
            sheet.Cell(mainRow, 5).Style.Alignment.ShrinkToFit = true;
            sheet.Cell(mainRow, 6).Style.NumberFormat.Format = "0.####";
            sheet.Cell(mainRow, 8).Style.NumberFormat.Format = "#,##0.00";

            sheet.Row(mainRow).Height = 18;
            sheet.Row(detailRow).Height = detailHeight;
            sheet.Range(detailRow, 1, detailRow, 8).Style.Border.BottomBorder = XLBorderStyleValues.Thin;

            row += 2;
        }

        // One contiguous range per page, rather than one SUM argument per item.
        if (row > startRow) amountReferences.Add($"'Page {pageNumber}'!H{startRow}:H{row - 1}");
        return new PageBuildResult(row - 1, amountReferences);
    }

    private static int BuildContinuationNotice(IXLWorksheet sheet, int row)
    {
        sheet.Row(row).Height = 18;
        var notice = sheet.Range(row, 1, row, 8).Merge();
        notice.Value = "Continued on next page";
        notice.Style.Font.Italic = true;
        notice.Style.Font.FontSize = 7;
        notice.Style.Font.FontColor = XLColor.Gray;
        notice.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        return row + 1;
    }

    private static int BuildClosingSections(
        IXLWorksheet sheet,
        SalesXlsxDocument document,
        int row,
        IReadOnlyList<string> amountReferences)
    {
        sheet.Row(row).Height = 12;
        row++;

        var totalRow = row;
        sheet.Range(totalRow, 5, totalRow, 7).Merge().Value = "Total";
        sheet.Range(totalRow, 5, totalRow, 7).Style.Font.Bold = true;
        sheet.Range(totalRow, 5, totalRow, 7).Style.Font.FontSize = 9;
        sheet.Range(totalRow, 5, totalRow, 7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Cell(totalRow, 8).FormulaA1 = $"=SUM({string.Join(",", amountReferences)})";
        sheet.Cell(totalRow, 8).Style.NumberFormat.Format = "#,##0.00";
        sheet.Cell(totalRow, 8).Style.Font.Bold = true;
        sheet.Cell(totalRow, 8).Style.Font.FontSize = 9;
        sheet.Cell(totalRow, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        sheet.Range(totalRow, 5, totalRow, 8).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        sheet.Row(totalRow).Height = 20;
        row++;

        sheet.Row(row).Height = 16;
        row++;

        var terms = document.Terms;
        if (terms.Count > 0)
        {
            sheet.Range(row, 1, row, 8).Merge().Value = document.HasSignatures ? "Terms and Conditions" : "Notes";
            sheet.Range(row, 1, row, 8).Style.Font.Bold = true;
            sheet.Range(row, 1, row, 8).Style.Font.FontSize = 8.5;
            sheet.Row(row).Height = 18;
            row++;

            foreach (var paragraph in terms)
            {
                var lines = CountVisualLines(paragraph, 105);
                var range = sheet.Range(row, 1, row, 8).Merge();
                range.Value = paragraph;
                range.Style.Font.FontSize = 7.6;
                range.Style.Alignment.WrapText = true;
                range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                sheet.Row(row).Height = Math.Max(16, 8 + lines * 10);
                row++;
            }
        }

        if (!document.HasSignatures) return row;

        row = PadToHeight(sheet, row, SignatureTopHeight);

        sheet.Range(row, 1, row, 3).Merge().Value = "For Seller";
        sheet.Range(row, 5, row, 8).Merge().Value = "For Buyer";
        sheet.Range(row, 1, row, 8).Style.Font.Bold = true;
        sheet.Range(row, 1, row, 8).Style.Font.FontSize = 8.5;
        sheet.Row(row).Height = 18;
        row++;

        sheet.Row(row).Height = 34;
        row++;

        sheet.Range(row, 1, row, 3).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        sheet.Range(row, 5, row, 8).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        sheet.Range(row, 1, row, 3).Merge().Value = "Authorized Signature / Stamp";
        sheet.Range(row, 5, row, 8).Merge().Value = "Authorized Signature / Stamp";
        sheet.Range(row, 1, row, 8).Style.Font.FontSize = 7.6;
        sheet.Row(row).Height = 16;
        return row + 1;
    }

    internal static int BuildFooter(IXLWorksheet sheet, int row, int pageNumber, int pageCount, DocumentRenderContext context, int lastColumn = 8)
    {
        row = PadToHeight(sheet, row, FooterTopHeight);

        sheet.Range(row, 1, row, lastColumn).Style.Border.TopBorder = XLBorderStyleValues.Thin;
        sheet.Row(row).Height = 4;
        row++;

        var leftLines = new[]
        {
            context.CompanyName,
            context.Street,
            context.PostalCity,
            context.Country
        };
        var labels = new[] { "Bank Name:", "Bank Address:", "Bank Account:", "Swift Code:" };
        var values = new[]
        {
            context.Bank?.Name ?? string.Empty,
            context.Bank?.Address ?? string.Empty,
            context.Bank?.AccountNumber ?? string.Empty,
            context.Bank?.SwiftCode ?? string.Empty
        };

        var footerStart = row;
        for (var index = 0; index < 4; index++)
        {
            sheet.Range(row + index, 1, row + index, 3).Merge().Value = leftLines[index];
            sheet.Range(row + index, 4, row + index, 5).Merge().Value = context.Bank is null ? string.Empty : labels[index];
            sheet.Range(row + index, 6, row + index, lastColumn).Merge().Value = values[index];
            sheet.Range(row + index, 4, row + index, 5).Style.Font.Bold = true;
            sheet.Row(row + index).Height = 10.5;
        }

        var footer = sheet.Range(footerStart, 1, footerStart + 3, lastColumn);
        footer.Style.Font.FontSize = 6.5;
        footer.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Range(footerStart, 1, footerStart, 3).Style.Font.Bold = true;
        row = footerStart + 4;

        var page = sheet.Range(row, 1, row, lastColumn).Merge();
        page.Value = $"Page {pageNumber} of {pageCount}";
        page.Style.Font.FontSize = 8;
        page.Style.Font.FontColor = XLColor.Gray;
        page.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        page.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(row).Height = 12;
        return row;
    }

    internal static int PadToHeight(IXLWorksheet sheet, int row, double targetHeight)
    {
        var currentHeight = 0d;
        for (var current = 1; current < row; current++)
            currentHeight += sheet.Row(current).Height;

        if (currentHeight >= targetHeight)
            return row;

        sheet.Row(row).Height = targetHeight - currentHeight;
        return row + 1;
    }

    private static List<PagePlan> BuildPages(IReadOnlyList<SalesXlsxLine> items)
    {
        var pages = new List<PagePlan>();
        var current = new List<SalesXlsxLine>();
        var y = FirstPageItemsStartY;
        var startNo = 1;
        var currentStart = 1;

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            var height = MeasureItemHeight(item);
            var isLastItem = index == items.Count - 1;
            var limit = isLastItem ? FinalItemsLimitY : NonFinalItemsLimitY;

            if (current.Count > 0 && y + height > limit)
            {
                pages.Add(new PagePlan(currentStart, current.ToList(), false));
                startNo += current.Count;
                currentStart = startNo;
                current.Clear();
                y = ContinuationItemsStartY;
            }

            current.Add(item);
            y += height;
        }

        pages.Add(new PagePlan(currentStart, current.ToList(), true));
        return pages;
    }

    private static float MeasureItemHeight(SalesXlsxLine item)
    {
        using var detail = new SKPaint
        {
            Typeface = DetailTypeface,
            TextSize = 7.2f,
            IsAntialias = true
        };
        var lines = WrapText(item.Description, 220f, detail);
        return Math.Max(45f, 30f + lines.Count * 10f);
    }

    private static List<string> WrapText(string? value, float width, SKPaint paint)
    {
        var result = new List<string>();
        foreach (var paragraph in SplitLinesIncludingEmpty(value))
        {
            if (string.IsNullOrWhiteSpace(paragraph))
            {
                result.Add(string.Empty);
                continue;
            }

            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var current = string.Empty;
            foreach (var word in words)
            {
                var candidate = string.IsNullOrEmpty(current) ? word : $"{current} {word}";
                if (paint.MeasureText(candidate) <= width)
                {
                    current = candidate;
                    continue;
                }

                if (!string.IsNullOrEmpty(current))
                    result.Add(current);
                current = word;
            }

            if (!string.IsNullOrEmpty(current))
                result.Add(current);
        }

        return result;
    }

    private static IEnumerable<string> SplitLines(string? value)
        => SplitLinesIncludingEmpty(value)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => line.Trim());

    private static IEnumerable<string> SplitLinesIncludingEmpty(string? value)
        => (value ?? string.Empty)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n');

    private static int CountVisualLines(string? value, int charactersPerLine)
    {
        if (string.IsNullOrWhiteSpace(value)) return 1;
        var normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        var count = 0;
        foreach (var line in normalized.Split('\n'))
            count += Math.Max(1, (int)Math.Ceiling(line.Length / (double)charactersPerLine));
        return Math.Clamp(count, 1, 12);
    }

    private sealed record PagePlan(int StartItemNumber, List<SalesXlsxLine> Items, bool IsLast);
    private sealed record PageBuildResult(int EndRow, List<string> AmountReferences);
}
