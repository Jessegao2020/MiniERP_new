# Packing List core decoupling

PackingListRules handles typed preparation, catalog snapshots, numbering,
company defaults and validation. IPackingListWorkflow exposes DTO-based create,
update, convert, detail, history and delete methods; its prepared entity path
is for trusted in-process desktop input only. Both goods and package row IDs
are synchronized after save. Update replaces both collections; omitted rows
are removed. Foreign or duplicate row IDs are rejected.

PackingAmounts in Domain owns the original calculation: dimensions in cm,
weight in kg per carton, CBM rounded per carton to four decimals (away from
zero) before multiplying by the number of cartons. The UI and persisted
document totals use the same formula for valid rows. Existing legacy behavior
of treating a stored nonpositive carton count as one for historical totals
is retained; newly saved rows require a positive count. Nonnegative dimensions
and weights, including zero for incomplete information, remain allowed.
The refactor does not add a gross-versus-net restriction or require matching
goods quantities to free-text package contents.

Header-only and goods-only saves remain permitted. Export preparation requires
at least one goods line and one package row, as before. Conversion from
Quotation, PI, Commercial Invoice or Contract retains historical snapshots and
source identity, without copying prices or inventing carton data. The desktop
copy service returns an unsaved draft; the DTO ConvertAsync operation saves
it explicitly. Existing source provenance cannot be changed. Existing upstream
deletion/currency guards still recognize packing-list references.

PackingListPolicy supports optional NumberPrefix (default PL) and DeliveryTerm
(default FCA Baoding) in settings.json. No new settings UI or database schema.
Existing timestamp numbering and duplicate checks are retained.

Run from the repository root:

    dotnet run --project tests/MiniERP.PackingListIntegration -c Release
    dotnet run --project Desktop/MiniERP.Desktop.Avalonia

The integration suite uses two temporary SQLite databases and the real
repositories; CI runs the earlier quotation, invoice, contract, currency
and contract XLSX suites as well. Test PDF layout manually. No export renderer
changes, additional XLSX buttons, migrations, MCP write endpoints, distributed
number allocation, authorization or cross-device concurrency in this phase.
The independent Documents project and additional XLSX formats are next.
