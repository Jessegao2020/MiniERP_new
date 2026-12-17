using System.Text;
using System.Text.RegularExpressions;
using MiniERP.Documents;
using MiniERP.Domain;
using ClosedXML.Excel;
using SkiaSharp;

// Exercise all five document kinds without Avalonia, database or file dialogs.
foreach (var count in new[] { 1, 60 })
{
    var date = new DateTime(2026, 1, 2);
    var quote = new Quotation { QuotationNumber = "TEST-QUOTE", QuotationDate = date, ValidUntil = date.AddDays(30),
        CustomerNameSnapshot = "Test Customer", CustomerAddressSnapshot = "Berlin, DE",
        SalesContactNameSnapshot = "Test Sales", Currency = "USD", ExchangeRate = 7m,
        DeliveryTerm = "FCA Baoding", PaymentTerm = "100% prepayment", LeadTime = "2 business days" };
    var pi = new Invoice { Type = InvoiceType.Proforma, InvoiceNumber = "TEST-PI", InvoiceDate = date,
        CustomerNameSnapshot = quote.CustomerNameSnapshot, CustomerAddressSnapshot = quote.CustomerAddressSnapshot,
        SalesContactNameSnapshot = quote.SalesContactNameSnapshot, Currency = "USD", ExchangeRate = 7m,
        DeliveryTerm = quote.DeliveryTerm, PaymentTerm = quote.PaymentTerm };
    var contract = new Contract { ContractNumber = "TEST-CON", ContractDate = date,
        CustomerNameSnapshot = quote.CustomerNameSnapshot, CustomerAddressSnapshot = quote.CustomerAddressSnapshot,
        SalesContactNameSnapshot = quote.SalesContactNameSnapshot, Currency = "USD", ExchangeRate = 7m,
        DeliveryTerm = quote.DeliveryTerm, PaymentTerm = quote.PaymentTerm, LeadTime = quote.LeadTime,
        TermsAndConditions = "Warranty: 12 months." };
    var pl = new PackingList { PackingListNumber = "TEST-PL", PackingDate = date,
        CustomerNameSnapshot = quote.CustomerNameSnapshot, CustomerAddressSnapshot = quote.CustomerAddressSnapshot,
        SalesContactNameSnapshot = quote.SalesContactNameSnapshot, DeliveryTerm = quote.DeliveryTerm };
    for (var i = 0; i < count; i++)
    {
        var name = $"Test board {i + 1}";
        quote.Items.Add(new QuotationItem { SortOrder = i, ArticleName = name, Description = "Embedded board",
            Quantity = 2m, Unit = "PCS", UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
        pi.Items.Add(new InvoiceItem { SortOrder = i, ArticleName = name, Description = "Embedded board",
            Quantity = 2m, Unit = "PCS", UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
        contract.Items.Add(new ContractItem { SortOrder = i, ArticleName = name, Description = "Embedded board",
            Quantity = 2m, Unit = "PCS", UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
        pl.Items.Add(new PackingListItem { SortOrder = i, ArticleName = name, Quantity = 2m, Unit = "PCS" });
        pl.Packages.Add(new PackingPackage { SortOrder = i, CartonNumber = (i+1).ToString(), PackageCount = 1,
            LengthCm = 45m, WidthCm = 32m, HeightCm = 40m, NetWeightKg = 4m, GrossWeightKg = 5m });
    }
    CheckPdf("Quotation", s => QuotationPdfExporter.Export(quote, s), count);
    CheckPdf("PI", s => SalesDocumentPdfExporter.ExportInvoice(pi, s), count);
    pi.Type = InvoiceType.Commercial; pi.InvoiceNumber = "TEST-INV";
    CheckPdf("Commercial Invoice", s => SalesDocumentPdfExporter.ExportInvoice(pi, s), count);
    CheckPdf("Contract", s => ContractPdfExporter.Export(contract, s), count);
    CheckPdf("Packing List", s => SalesDocumentPdfExporter.ExportPackingList(pl, s), count);

    var companyA = new DocumentRenderContext("Example Alpha GmbH", "Alpha engineering",
        "Alpha Street 10", "10115", "Berlin", "Germany", TestLogo(200, 40, SKColors.Blue),
        new DocumentBankDetails("Alpha Test Bank", "Alpha Bank Street", "ALPHA-TEST-001", "ALPHATEST"));
    var companyB = new DocumentRenderContext("Example Beta Ltd", "Beta electronics",
        "Beta Road 5", "SW1A 1AA", "London", "United Kingdom",
        TestLogo(40, 40, SKColors.Red),
        new DocumentBankDetails("Beta Test Bank", "Beta Bank Road", "BETA-TEST-002", "BETATEST"));
    var noBankOrLogo = companyB with { LogoBase64 = null, Bank = null };

    // Each of the five formats accepts an explicit context. Alternate brands in
    // the same process to catch accidental use of global/default company data.
    foreach (var context in new[] { companyA, companyB, noBankOrLogo })
    {
        CheckPdf("Custom Quotation", output => QuotationPdfExporter.Export(quote, context, output), count);
        pi.Type = InvoiceType.Proforma;
        CheckPdf("Custom PI", output => SalesDocumentPdfExporter.ExportInvoice(pi, context, output), count);
        CheckPdf("Custom Contract", output => ContractPdfExporter.Export(contract, context, output), count);
        CheckPdf("Custom Packing List", output => SalesDocumentPdfExporter.ExportPackingList(pl, context, output), count);
        CheckXlsx(context, companyA, companyB, output => SalesDocumentXlsxExporter.ExportQuotation(quote, context, output), count);
        CheckXlsx(context, companyA, companyB, output => SalesDocumentXlsxExporter.ExportInvoice(pi, context, output), count);
        pi.Type = InvoiceType.Commercial;
        CheckPdf("Custom Commercial Invoice", output => SalesDocumentPdfExporter.ExportInvoice(pi, context, output), count);
        CheckXlsx(context, companyA, companyB, output => SalesDocumentXlsxExporter.ExportInvoice(pi, context, output), count);
        CheckXlsx(context, companyA, companyB, output => ContractXlsxPdfScaleExporter.Export(contract, context, output), count);
        CheckXlsx(context, companyA, companyB, output => PackingListXlsxExporter.Export(pl, context, output), count);
    }

    // The legacy overload must still work after custom-company exports.
    CheckPdf("Legacy quotation after custom renders", output => QuotationPdfExporter.Export(quote, output), count);
}
Console.WriteLine("PASS: headless PDF rendering for all five document kinds");

// Deliberately include Latin, italic, Turkish and CJK in a shared-renderer
// smoke fixture. The MCP smoke test asserts the same names on its real output.
var fixedQuote = new Quotation
{
    QuotationNumber = "TEST-FONTS", QuotationDate = new DateTime(2026, 1, 2),
    CustomerNameSnapshot = "Example 客户", CustomerAddressSnapshot = "测试地址",
    Currency = "USD", ExchangeRate = 7m
};
fixedQuote.Items.Add(new QuotationItem { ArticleName = "Example board", Description = "Çığ Şü 4GB 中文 80℃",
    Quantity = 1m, Unit = "PCS", UnitPrice = 100m, Currency = "USD", ExchangeRateSnapshot = 7m });
var fixedContext = new DocumentRenderContext("Example 公司", "Italic tagline",
    "示例街道", "10115", "Berlin", "Germany", null, null);
using (var fontPdf = new MemoryStream())
{
    QuotationPdfExporter.Export(fixedQuote, fixedContext, fontPdf);
    var bytes = Encoding.Latin1.GetString(fontPdf.ToArray());
    foreach (var face in new[] { "LiberationSans", "LiberationSans-Bold", "LiberationSans-Italic",
        "NotoSansCJKsc-Regular", "NotoSansCJKsc-Bold" })
        Check(Regex.IsMatch(bytes, @"/(?:[A-Z]{6}\+)?" + Regex.Escape(face) + @"(?=[\s/<>\[\]()])"), "PDF embedded face " + face);
    Check(!bytes.Contains("DejaVuSansMono", StringComparison.Ordinal), "no system monospace fallback");
    Console.WriteLine("PASS: shared PDF renderer uses all five fixed embedded fonts");
}

static void CheckPdf(string name, Action<Stream> render, int count)
{
    using var stream = new MemoryStream();
    render(stream);
    var bytes = stream.ToArray();
    var text = Encoding.Latin1.GetString(bytes);
    if (!text.StartsWith("%PDF-") || !text.TrimEnd().EndsWith("%%EOF"))
        throw new InvalidOperationException($"FAIL: {name} PDF header or trailer missing.");
    var pages = Regex.Matches(text, @"/Type\s*/Page\b").Count;
    if (pages < 1 || (count > 1 && pages < 2))
        throw new InvalidOperationException($"FAIL: {name} expected pagination, found {pages} page objects.");
    Console.WriteLine($"PASS: {name} ({count} goods, {pages} pages)");
}

static string TestLogo(int width, int height, SKColor color)
{
    using var bitmap = new SKBitmap(width, height);
    bitmap.Erase(color);
    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return Convert.ToBase64String(data.ToArray());
}

static void CheckXlsx(DocumentRenderContext context, DocumentRenderContext a, DocumentRenderContext b,
    Action<Stream> render, int count)
{
    using var output = new MemoryStream();
    render(output);
    output.Position = 0;
    using var workbook = new XLWorkbook(output);
    Check(workbook.Worksheets.Count >= (count == 1 ? 1 : 2), "custom workbook pagination");
    foreach (var sheet in workbook.Worksheets)
    {
        Check(sheet.Cell(1, 4).GetString() == context.CompanyName, "custom company header");
        Check(sheet.Cell(2, 4).GetString() == context.Tagline, "custom tagline");
        var lastRow = sheet.LastRowUsed()!.RowNumber();
        var footerRow = lastRow - 4;
        Check(sheet.Cell(footerRow, 1).GetString() == context.CompanyName, "custom footer company");
        Check(sheet.Cell(footerRow + 1, 1).GetString() == context.Street, "custom footer street");
        Check(sheet.Cell(footerRow + 2, 1).GetString() == context.PostalCity, "custom footer city");
        Check(sheet.Cell(footerRow + 3, 1).GetString() == context.Country, "custom footer country");
        Check(sheet.Cell(footerRow, 6).GetString() == (context.Bank?.Name ?? ""), "selected bank name");
        Check(sheet.Cell(footerRow + 1, 6).GetString() == (context.Bank?.Address ?? ""), "selected bank address");
        Check(sheet.Cell(footerRow + 2, 6).GetString() == (context.Bank?.AccountNumber ?? ""), "selected bank account");
        Check(sheet.Cell(footerRow + 3, 6).GetString() == (context.Bank?.SwiftCode ?? ""), "selected SWIFT");
        Check(sheet.Cell(footerRow, 4).GetString() == (context.Bank is null ? "" : "Bank Name:"), "optional bank labels");
        if (context.LogoBase64 is null)
            Check(!sheet.Pictures.Any(), "no default logo fallback");
        else
        {
            var picture = sheet.Pictures.Single();
            Check(picture.Width > 0 && picture.Width <= 132 && picture.Height > 0 && picture.Height <= 32,
                "logo respects bounding box");
            Check(picture.TopLeftCell.Address.RowNumber == 1 && picture.TopLeftCell.Address.ColumnNumber == 1,
                "custom logo anchor");
            Check(picture.Width == (context == a ? 132 : 32), "selected logo geometry");
        }
        var cells = sheet.CellsUsed().Where(c => !c.HasFormula).Select(c => c.GetString()).ToArray();
        var other = context.CompanyName == a.CompanyName ? b : a;
        Check(!cells.Contains(other.CompanyName) && !cells.Contains(other.Bank!.AccountNumber) &&
            !cells.Contains(DocumentRenderContext.Legacy.CompanyName) &&
            !cells.Contains(DocumentRenderContext.Legacy.Bank!.AccountNumber), "no foreign/default company data");
        if (context.Bank is null)
            Check(!cells.Contains(b.Bank!.AccountNumber), "hidden bank does not leak prior account");
    }
    Console.WriteLine($"PASS: custom XLSX context ({context.CompanyName}, {count} items, {workbook.Worksheets.Count} pages)");
}

static void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + label);
}
