# Shared editable XLSX exports

All five sales document types now offer XLSX export, with existing PDF output
unchanged. The desktop keeps the existing save-before-export behavior and file
picker. XLSX rendering remains in the independent MiniERP.Documents project.

Quotation, PI, commercial invoice and contract map their stored snapshots to
SalesXlsxDocument, then share SalesXlsxRenderer and XlsxPageLayout. Contract
keeps its seller/buyer, terms and signature sections. Quotation and invoices
have their own metadata and notes, without signature blocks. The new editable
formats reuse the approved contract workbook geometry and brand header/footer;
they are not pixel-identical copies of their respective PDFs.

The original price calculation rounded the effective discounted unit price
before multiplication. The workbook now stores the unrounded effective price
and calculates ROUND(price * quantity, 2), then sums line amounts, consistent
with Domain for ordinary supported business values. Unit prices display two
fractional digits, matching PDF, while retaining the unrounded numeric value.
Displayed unit price times quantity can differ from the calculated line amount
when the effective price has additional fractional digits. Excel's numeric
precision limits still apply. The
discount is incorporated into the effective unit price, not a separate editable
discount input. Existing PDF price display is unchanged.

PackingListXlsxExporter shares logo, branding, footer and actual-size print
configuration. Separate numeric dimensions, carton count, per-carton weight and
CBM cells support editing. Hidden formula helper columns multiply per-carton
weight and rounded CBM by count, and totals aggregate across all pages. Existing
legacy count fallback is preserved. One worksheet per planned print page; very
long descriptions, addresses or notes may need manual adjustment of row heights.
Editing content or adding rows in Excel does not automatically repaginate.

Verification:

    dotnet run --project tests/MiniERP.SalesXlsxSmoke -c Release
    dotnet run --project tests/MiniERP.ContractXlsxSmoke -c Release
    dotnet run --project tests/MiniERP.DocumentsSmoke -c Release

The new headless suite exports/reopens one- and multi-page documents, checks
metadata, logo, print settings, formulas, Domain totals and recalculation on
quantity/count edits. Manual print-preview validation in Excel/WPS/LibreOffice
is still necessary. Company identity remains hardcoded pending a separate
configuration phase. No database, permission, MCP or PDF template changes.

Packing-list pagination refinement: ordinary metadata uses compact row heights,
with extra height for longer values; section headers and the summary are more
compact. Body capacity reserves continuation space before the existing shared
footer. Print scale stays 100%. A five-goods/one-package fixture checks single
PDF page and single XLSX worksheet, printable row height, retained details and
all summary formulas. This does not promise equal pagination for arbitrary
content: XLSX includes specification and remarks that can use extra space,
and spreadsheet applications control the final physical print layout.
