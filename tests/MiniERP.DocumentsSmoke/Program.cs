using System.Text;
using System.Text.RegularExpressions;
using MiniERP.Documents;
using MiniERP.Domain;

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
}
Console.WriteLine("PASS: headless PDF rendering for all five document kinds");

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
