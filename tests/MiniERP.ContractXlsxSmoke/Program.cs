using System.IO.Compression;
using System.Xml.Linq;
using ClosedXML.Excel;
using MiniERP.Desktop.Infrastructure;
using MiniERP.Domain;

// Exercise the exact exporter used by the desktop, without opening a window
// or accessing a real customer database.
foreach (var count in new[] { 1, 35 })
{
    var contract = new Contract
    {
        ContractNumber = "CON-XLSX-TEST",
        ContractDate = new DateTime(2026, 1, 2),
        CustomerNameSnapshot = "Test Customer",
        CustomerAddressSnapshot = "Berlin, Germany",
        SalesContactNameSnapshot = "Test Sales",
        Currency = "USD", ExchangeRate = 7m,
        DeliveryTerm = "FCA Baoding", PaymentTerm = "100% prepayment",
        LeadTime = "2 business days",
        TermsAndConditions = "Warranty: 12 months."
    };
    for (var index = 0; index < count; index++)
    {
        contract.Items.Add(new ContractItem
        {
            SortOrder = index, ArticleName = $"Test board {index + 1}",
            Description = "Embedded computing board",
            Specification = "4GB RAM, 32GB eMMC",
            Quantity = 2m, UnitPrice = 35m, Unit = "PCS",
            Currency = "USD", ExchangeRateSnapshot = 7m
        });
    }

    using var output = new MemoryStream();
    ContractXlsxPdfScaleExporter.Export(contract, output);
    Check(output.Length > 0, "export produced bytes");

    output.Position = 0;
    using (var workbook = new XLWorkbook(output))
    {
        Check(count == 1 ? workbook.Worksheets.Count == 1 : workbook.Worksheets.Count > 1,
            "expected pagination");
        foreach (var sheet in workbook.Worksheets)
        {
            var picture = sheet.Pictures.Single();
            Check(picture.Width == 132 && picture.Height > 0, "official logo size");
            Check(picture.TopLeftCell.Address.RowNumber == 1 &&
                picture.TopLeftCell.Address.ColumnNumber == 1, "official logo anchored at A1");
        }
        Check(workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed())
            .Any(cell => cell.GetString().Contains(contract.ContractNumber)), "contract number preserved");
        Check(workbook.Worksheets.SelectMany(sheet => sheet.CellsUsed())
            .Any(cell => cell.HasFormula), "editable amount formulas retained");
    }

    output.Position = 0;
    using (var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
    {
        var sheets = archive.Entries.Where(entry =>
            entry.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal) &&
            entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        Check(sheets.Count > 0, "worksheet package entries present");
        foreach (var entry in sheets)
        {
            using var input = entry.Open();
            var root = XDocument.Load(input).Root!;
            var page = root.Element(root.Name.Namespace + "pageSetup");
            Check((string?)page?.Attribute("scale") == "100" &&
                page?.Attribute("fitToWidth") is null && page?.Attribute("fitToHeight") is null,
                "actual-size print configuration");
        }
    }
    Console.WriteLine($"PASS: Contract XLSX export and reopen ({count} items)");
}

static void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException("FAIL: " + label);
}
