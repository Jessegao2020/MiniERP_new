using System.IO.Compression;
using System.Xml.Linq;
using ClosedXML.Excel;
using MiniERP.Documents;
using MiniERP.Domain;

foreach (var count in new[] { 1, 60 })
{
    var date = new DateTime(2026, 1, 2);
    var q = new Quotation { QuotationNumber = "XLSX-Q-TEST", QuotationDate = date, ValidUntil = date.AddDays(30),
        CustomerNameSnapshot = "Test Customer", Currency = "USD", ExchangeRate = 7m, Remarks = "Quote notes" };
    var i = new Invoice { InvoiceNumber = "XLSX-PI-TEST", InvoiceDate = date, Type = InvoiceType.Proforma,
        CustomerNameSnapshot = "Test Customer", Currency = "USD", ExchangeRate = 7m, BankInformation = "Test bank", CustomerPoNumber = "PO-TEST" };
    var c = new Contract { ContractNumber = "XLSX-CON-TEST", ContractDate = date,
        CustomerNameSnapshot = "Test Customer", Currency = "USD", ExchangeRate = 7m, TermsAndConditions = "Test contract clause" };
    var p = new PackingList { PackingListNumber = "XLSX-PL-TEST", PackingDate = date,
        CustomerNameSnapshot = "Test Customer", CustomerPoNumber = "PO-TEST", SourceDocumentNumber = "XLSX-PI-TEST" };
    for (var n = 0; n < count; n++)
    {
        var name = $"Test goods {n + 1}";
        // Discounted unit price 33.1265; rounding before multiplication incorrectly gives 33130.
        q.Items.Add(new QuotationItem { SortOrder = n, ArticleName = name, Quantity = 1000m, Unit = "PCS", UnitPrice = 34.87m, DiscountPercent = 5m, Currency = "USD", ExchangeRateSnapshot = 7m });
        i.Items.Add(new InvoiceItem { SortOrder = n, ArticleName = name, Quantity = 1000m, Unit = "PCS", UnitPrice = 34.87m, DiscountPercent = 5m, Currency = "USD", ExchangeRateSnapshot = 7m });
        c.Items.Add(new ContractItem { SortOrder = n, ArticleName = name, Quantity = 1000m, Unit = "PCS", UnitPrice = 34.87m, DiscountPercent = 5m, Currency = "USD", ExchangeRateSnapshot = 7m });
        p.Items.Add(new PackingListItem { SortOrder = n, ArticleName = name, Quantity = 20m, Unit = "PCS" });
        p.Packages.Add(new PackingPackage { SortOrder = n, CartonNumber = $"Box {n + 1}", PackageCount = 3,
            Contents = name, LengthCm = 45m, WidthCm = 32m, HeightCm = 40.3m, NetWeightKg = 4m, GrossWeightKg = 5m });
    }
    Check(q.TotalAmount == 33126.50m * count, "domain expected amount");
    CheckSales("Quotation", q.QuotationNumber, "Valid Until", q.TotalAmount, count, false,
        s => SalesDocumentXlsxExporter.ExportQuotation(q, s));
    CheckSales("Proforma Invoice", i.InvoiceNumber, "PO-TEST", i.TotalAmount, count, false,
        s => SalesDocumentXlsxExporter.ExportInvoice(i, s));
    i.Type = InvoiceType.Commercial; i.InvoiceNumber = "XLSX-INV-TEST";
    CheckSales("Commercial Invoice", i.InvoiceNumber, "Bank Information: Test bank", i.TotalAmount, count, false,
        s => SalesDocumentXlsxExporter.ExportInvoice(i, s));
    CheckSales("Sales Contract", c.ContractNumber, "Test contract clause", c.TotalAmount, count, true,
        s => ContractXlsxPdfScaleExporter.Export(c, s));

    using var stream = new MemoryStream();
    PackingListXlsxExporter.Export(p, stream);
    stream.Position = 0;
    using var workbook = new XLWorkbook(stream);
    CheckBook(workbook, stream, count, "Packing List");
    Check(Contains(workbook, p.PackingListNumber) && Contains(workbook, "PO-TEST") &&
        Contains(workbook, p.SourceDocumentNumber!), "packing metadata");
    Check(Contains(workbook, "Goods") && Contains(workbook, "Packages / Cartons"), "both packing sections");
    var totals = new[] { ("Total Qty", p.TotalQuantity), ("Total Cartons", (decimal)p.TotalCartons),
        ("Total N.W. (kg)", p.TotalNetWeight), ("Total G.W. (kg)", p.TotalGrossWeight), ("Total CBM", p.TotalCbm) };
    foreach (var (label, expected) in totals)
    {
        var cell = Find(workbook, label);
        var result = cell.Worksheet.Cell(cell.Address.RowNumber, 7);
        Check(result.HasFormula && result.GetValue<decimal>() == expected, label + " equals Domain");
    }
    var volumeCells = workbook.Worksheets.SelectMany(s => s.CellsUsed())
        .Where(cell => cell.Address.ColumnNumber == 9 && cell.HasFormula).ToList();
    Check(volumeCells.Count == count && volumeCells.All(cell => cell.GetValue<decimal>() == p.Packages.First().Cbm), "per-carton CBM formula");
    var first = volumeCells[0];
    first.Worksheet.Cell(first.Address.RowNumber, 2).Value = 4;
    workbook.RecalculateAllFormulas();
    CheckTotal(workbook, "Total Cartons", p.TotalCartons + 1);
    CheckTotal(workbook, "Total N.W. (kg)", p.TotalNetWeight + 4m);
    CheckTotal(workbook, "Total G.W. (kg)", p.TotalGrossWeight + 5m);
    CheckTotal(workbook, "Total CBM", p.TotalCbm + p.Packages.First().Cbm);
    Console.WriteLine($"PASS: Packing List ({count} goods / packages)");
}
Console.WriteLine("PASS: all five editable XLSX formats and calculated totals");

static void CheckSales(string title, string number, string expectedText, decimal expectedTotal, int count,
    bool signatures, Action<Stream> render)
{
    using var stream = new MemoryStream();
    render(stream);
    stream.Position = 0;
    using var book = new XLWorkbook(stream);
    CheckBook(book, stream, count, title);
    Check(Contains(book, title) && Contains(book, number) && Contains(book, expectedText), title + " header / metadata");
    Check(Contains(book, "For Seller") == signatures && Contains(book, "For Buyer") == signatures, title + " signature policy");
    var total = Find(book, "Total");
    var totalCell = total.Worksheet.Cell(total.Address.RowNumber, 8);
    Check(totalCell.HasFormula && totalCell.GetValue<decimal>() == expectedTotal, title + " total matches Domain");
    var amountCells = book.Worksheets.SelectMany(s => s.CellsUsed()).Where(cell =>
        cell.Address.ColumnNumber == 8 && cell.HasFormula && cell.FormulaA1.Contains("ROUND(", StringComparison.OrdinalIgnoreCase)).ToList();
    Check(amountCells.Count == count && amountCells.All(cell => cell.GetValue<decimal>() == 33126.50m), title + " exact line totals");
    var first = amountCells[0];
    var unitPrice = first.Worksheet.Cell(first.Address.RowNumber, 5);
    Check(unitPrice.GetValue<decimal>() == 33.1265m, title + " full effective unit price");
    Check(unitPrice.Style.NumberFormat.Format == "#,##0.00", title + " two-decimal unit price display");
    first.Worksheet.Cell(first.Address.RowNumber, 6).Value = 2000m;
    book.RecalculateAllFormulas();
    Check(totalCell.GetValue<decimal>() == expectedTotal + 33126.50m, title + " recalculates on edit");
    Console.WriteLine($"PASS: {title} ({count} items)");
}
static void CheckTotal(XLWorkbook book, string label, decimal expected)
{
    var cell = Find(book, label);
    Check(cell.Worksheet.Cell(cell.Address.RowNumber, 7).GetValue<decimal>() == expected, label + " recalculates on edit");
}
static bool Contains(XLWorkbook book, string text)
    => book.Worksheets.SelectMany(s => s.CellsUsed()).Any(cell => !cell.HasFormula && cell.GetString() == text);
static IXLCell Find(XLWorkbook book, string text)
    => book.Worksheets.SelectMany(s => s.CellsUsed()).Single(cell => !cell.HasFormula && cell.GetString() == text);
static void CheckBook(XLWorkbook book, MemoryStream stream, int count, string title)
{
    Check(count == 1 ? book.Worksheets.Count == 1 : book.Worksheets.Count > 1, title + " pagination");
    foreach (var sheet in book.Worksheets)
    {
        var picture = sheet.Pictures.Single();
        Check(picture.Width == 132 && picture.TopLeftCell.Address.RowNumber == 1 &&
            picture.TopLeftCell.Address.ColumnNumber == 1, title + " shared logo");
    }
    stream.Position = 0;
    using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
    foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) && e.FullName.EndsWith(".xml")))
    {
        using var input = entry.Open();
        var root = XDocument.Load(input).Root!;
        var setup = root.Element(root.Name.Namespace + "pageSetup");
        Check((string?)setup?.Attribute("scale") == "100" && setup?.Attribute("fitToWidth") is null &&
            setup?.Attribute("fitToHeight") is null, title + " actual-size print settings");
    }
}
static void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + label);
}
