# Company branding — phase 1: per-export context

All five PDF and XLSX exports now accept an explicit immutable
DocumentRenderContext (company name, tagline, street, postal code, city,
country, optional PNG/JPEG encoded as Base64, optional DocumentBankDetails).
Renderers do not read settings or a database. A missing logo or bank is
intentional and does not fall back to the legacy company. The logo preserves
its aspect ratio within the existing 132 by 32 bounding area.

Existing two-argument export overloads still call the immutable Legacy context
for compatibility with the desktop and existing tests. The existing embedded
company identity remains only in this compatibility context and logo resource;
this is not yet a neutral commercial distribution. Removing old values from
the working tree later does not remove them from Git history.

XLSX footer alignment now uses the actual footer row recorded during base
rendering (or returned by the packing-list footer builder), not a search for
the company name or a bank label. Page geometry and the legacy logo size and
offset remain unchanged. Optional bank fields may be omitted per call.
The existing per-document free-text BankInformation notes remain unchanged;
selection, precedence, currency matching and historical snapshots are phase 2/3
tasks. This phase does not change default account display rules or resolve
possible note/footer differences. No database, settings UI, migration or
numbering changes. Custom contexts do not yet come from desktop Settings.

Run:
    dotnet run --project tests/MiniERP.DocumentsSmoke -c Release
    dotnet run --project tests/MiniERP.SalesXlsxSmoke -c Release
    dotnet run --project tests/MiniERP.ContractXlsxSmoke -c Release

DocumentsSmoke tests both the legacy and explicit-context PDF paths, and exports
all five XLSX types using two synthetic company identities plus a no-logo/no-bank
context. Tests inspect every page's header/footer, account values, image geometry
and absence of other brand data. The PDF smoke test checks the file envelope and
pagination, not extracted PDF text or visual fidelity. Manual preview is required.

Next: SQLite company profile, bank accounts, settings editor and safe migration;
then immutable snapshots and account selection. Long custom names/addresses and
unusual logos require visual validation with the actual rendering fonts.
