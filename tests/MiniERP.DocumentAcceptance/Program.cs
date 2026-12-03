using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClosedXML.Excel;
using MiniERP.Documents;
using MiniERP.Domain;
using UglyToad.PdfPig;

if (args.Length is not (0 or 1))
    throw new ArgumentException("Supply zero arguments or one sample output directory.");

var packing = new PackingList
{
    PackingListNumber = "PL-REGRESSION-01",
    PackingDate = new DateTime(2026, 1, 2),
    CustomerNameSnapshot = "Example Recipient",
    CustomerAddressSnapshot = "Berlin, Germany",
    CustomerPoNumber = "PO-SYNTHETIC-01"
};
for (var row = 0; row < 5; row++)
    packing.Items.Add(new PackingListItem
    {
        SortOrder = row, ArticleName = $"Board {row + 1}", Description = "Embedded board",
        Specification = "4GB RAM", Quantity = 2m, Unit = "PCS"
    });
packing.Packages.Add(new PackingPackage
{
    CartonNumber = "1", PackageCount = 1, Contents = "Boards",
    LengthCm = 45m, WidthCm = 32m, HeightCm = 40m, NetWeightKg = 4m, GrossWeightKg = 5m
});

// An explicit synthetic context keeps default company and bank details out of the samples.
var context = new DocumentRenderContext("Example Supplier", "Synthetic regression fixture",
    "Sample Street 1", "10115", "Berlin", "Germany", null, null);
using var pdfStream = new MemoryStream();
using var xlsxStream = new MemoryStream();
SalesDocumentPdfExporter.ExportPackingList(packing, context, pdfStream);
PackingListXlsxExporter.Export(packing, context, xlsxStream);
var pdfBytes = pdfStream.ToArray();
var xlsxBytes = xlsxStream.ToArray();

if (args.Length == 1)
{
    Directory.CreateDirectory(args[0]);
    File.WriteAllBytes(Path.Combine(args[0], "PL-REGRESSION-01.pdf"), pdfBytes);
    File.WriteAllBytes(Path.Combine(args[0], "PL-REGRESSION-01.xlsx"), xlsxBytes);
}

using (var pdf = PdfDocument.Open(pdfBytes))
{
    Check(pdf.NumberOfPages == 1, $"expected one PDF page, got {pdf.NumberOfPages}");
    var page = pdf.GetPage(1);
    var glyphText = Regex.Replace(string.Concat(page.Letters.Select(letter => letter.Value)), @"\s+", "");
    Check(glyphText.Contains("PL-REGRESSION-01", StringComparison.Ordinal) &&
          glyphText.Contains("ExampleRecipient", StringComparison.Ordinal) &&
          glyphText.Contains("ExampleSupplier", StringComparison.Ordinal) &&
          glyphText.Contains("Board5", StringComparison.Ordinal), "PDF text contains fixture identity and goods");
    Console.WriteLine("PASS: parsed PL PDF page count and fixture text");
}

int lastRow;
using (var book = new XLWorkbook(new MemoryStream(xlsxBytes)))
{
    Check(book.Worksheets.Count == 1, $"expected one worksheet, got {book.Worksheets.Count}");
    var sheet = book.Worksheet(1);
    lastRow = sheet.LastRowUsed()?.RowNumber() ?? throw new InvalidOperationException("Empty worksheet.");
    Check(sheet.Cell("A6").GetString() == packing.CustomerNameSnapshot, "recipient is at the expected position");
    Check(!sheet.CellsUsed().Any(cell => !cell.HasFormula &&
        cell.GetString().Trim().Equals("CUSTOMER", StringComparison.OrdinalIgnoreCase)), "no redundant CUSTOMER title");
}
using (var package = new ZipArchive(new MemoryStream(xlsxBytes)))
{
    XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var bookXml = ReadXml(package, "xl/workbook.xml");
    var areas = bookXml.Descendants(ns + "definedName")
        .Where(x => (string?)x.Attribute("name") == "_xlnm.Print_Area").ToArray();
    Check(areas.Length == 1 && (string?)areas[0].Attribute("localSheetId") == "0",
        "print area belongs to the only worksheet");
    Check(areas[0].Value.EndsWith("!$A$1:$I$" + lastRow.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
        "print area covers the visible columns and all used rows exactly");
    var sheetXml = ReadXml(package, "xl/worksheets/sheet1.xml");
    var setup = sheetXml.Root?.Element(ns + "pageSetup");
    Check((string?)setup?.Attribute("paperSize") == "9" &&
        (string?)setup?.Attribute("orientation") == "portrait" &&
        (string?)setup?.Attribute("scale") == "100" &&
        setup?.Attribute("fitToWidth") is null && setup?.Attribute("fitToHeight") is null,
        "A4 portrait, actual size, without competing fit-to-page dimensions");
    var fit = (string?)sheetXml.Root?.Element(ns + "sheetPr")?.Element(ns + "pageSetUpPr")?.Attribute("fitToPage");
    Check(fit is null or "0" or "false", "worksheet does not enable fit-to-page");
    Console.WriteLine("PASS: PL XLSX recipient header and OOXML print settings");
}
Console.WriteLine("Excel Print Preview remains a separate native acceptance check.");

static XDocument ReadXml(ZipArchive package, string name)
{
    using var input = (package.GetEntry(name) ?? throw new InvalidOperationException($"Missing {name}")).Open();
    return XDocument.Load(input);
}

static void Check(bool ok, string expectation)
{
    if (!ok) throw new InvalidOperationException("PL acceptance: " + expectation);
}
