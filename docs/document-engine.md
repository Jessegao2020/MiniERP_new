# Independent document engine — phase 1

The new Documents/MiniERP.Documents project targets net8.0 and references
Domain only, plus the existing versions of SkiaSharp and ClosedXML. It has no
Avalonia, database, Application service or platform UI dependency.
Existing renderers and helpers are moved unchanged except their namespace.
The desktop still controls document preparation, save dialogs, file selection
and user feedback. Its renderer calls resolve through a project reference.

Public entry points (MiniERP.Documents namespace):
- QuotationPdfExporter.Export(Quotation, Stream)
- SalesDocumentPdfExporter.ExportInvoice(Invoice, Stream)
- SalesDocumentPdfExporter.ExportPackingList(PackingList, Stream)
- ContractPdfExporter.Export(Contract, Stream)
- ContractXlsxPdfScaleExporter.Export(Contract, Stream)

All existing geometry, pagination, branding, font fallback, logo anchoring
and workbook formulas are deliberately preserved for migration regression.
The existing Forlinx branding and banking details are still hardcoded;
a configurable company identity/template is a future separate change.
The contract XLSX discount rounding discrepancy is also deferred to the shared
XLSX renderer phase, when it can be tested with other document formats.
No new XLSX buttons, database schema, MCP permissions or .NET upgrade.

Verification:

    dotnet run --project tests/MiniERP.DocumentsSmoke -c Release
    dotnet run --project tests/MiniERP.ContractXlsxSmoke -c Release
    dotnet run --project Desktop/MiniERP.Desktop.Avalonia

Both renderer tests reference the new library directly, not the desktop.
PDF tests generate one- and many-line documents and check the PDF envelope
and page objects; this is not a full PDF parser or a visual comparison.
Contract XLSX tests export and reopen the original layout and inspect print
settings. CI runs these on Linux, Windows and macOS alongside the existing
business regressions. Manual visual comparison of previously accepted
PDF/XLSX files and local publish testing are still necessary.

Next: common editable XLSX layout/data mapping, amount formula reconciliation,
new exporters and desktop buttons for Quotation, PI, Invoice and PL.
