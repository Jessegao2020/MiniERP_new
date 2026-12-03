# Company configuration — phase 2

Settings > Company edits a single enterprise identity per ERP database, with
a stable GUID, company address/contact branding, optional PNG/JPEG logo, per
document bank visibility flags, and multiple accounts. Save commits the full
profile and account collection atomically; the revision token rejects stale
edit buffers. The application allows one active default per currency and
requires active accounts to have currency, beneficiary, bank and account
number. Currency is a three-letter code, not an expansion of the current
USD/CNY sales-document currency support. Remove changes the edit buffer
until Save. Reload explicitly discards unsaved changes.

The migration adds two tables only, CompanyProfiles and CompanyBankAccounts,
to erp.db. Before an existing database is upgraded, the startup migrator makes
a consistent SQLite backup named erp.pre-company-profile.db (never overwritten)
and checks its integrity. Existing catalogue splitting safeguards still apply.
Do not downgrade a working database by dropping these new tables; use copies
or restore from the verified backup if necessary.

A fresh database initializes a blank profile. On an upgrade the desktop
initializes the previous brand from DocumentRenderContext.Legacy, preserving
the old visibility flags. Its imported bank account remains inactive and
non-default with unspecified currency until reviewed, since the legacy
footer did not identify currency and beneficiary explicitly. Initialization
never overwrites an existing profile. The existing sales export calls retain
legacy behavior in this phase; the Settings Preview PDF uses the currently
edited company, optional logo and active USD default (if Quotation bank
visibility is enabled). The preview does not create a business document.

Logo data is kept in the current profile as Base64 for now, limited to 2 MiB
decoded; the UI additionally decodes PNG/JPEG and limits dimensions to 4096
pixels. Immutable deduplicated logo assets and company snapshots are deferred
to the next phase. The website, beneficiary and intermediary bank fields are
stored but the current preview renderer has no corresponding fields for them.
Do not distribute this transitional branch as a neutral external product:
existing real sales export calls still use the legacy default. Profile data
and backups contain business information, not shared catalog data. No remote
company-setting or MCP write endpoints are added.

Run:

    dotnet run --project tests/MiniERP.CompanyProfileIntegration -c Release
    dotnet run --project tests/MiniERP.SalesXlsxSmoke -c Release
    dotnet run --project Desktop/MiniERP.Desktop.Avalonia

The integration test uses real temporary SQLite databases, prior migration
rollback to build a pre-company fixture, additive upgrade, backup inspection,
and multiple-account persistence/validation. It does not exercise the desktop
file picker or actual startup seeding helper. Test these manually with a copy
of an existing ERP database and a separate clean installation.

Next: historical company and account snapshots, currency-aware selection,
normal document render-context integration and removal of hardcoded company
defaults from the general distribution.
