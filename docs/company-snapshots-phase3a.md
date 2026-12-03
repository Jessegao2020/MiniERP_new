# Company snapshots — phase 3A

## Scope
The existing company-profile branch has been accepted. This phase connects the
saved profile to the actual five sales document kinds and both PDF/XLSX formats.
Manual account selection and explicit company/bank inheritance decisions for
derived documents will be a separate phase 3B. No MCP write permissions.

## Storage and migration
The additive SQLite migration adds a nullable CompanySnapshotJson column to
each of Quotations, Invoices, Contracts and PackingLists, plus CompanyBrandAssets.
The JSON is versioned and stores the company identity/revision, captured UTC
time, name, address, tagline, website, selected bank values, currency and
display flag. Logo bytes are stored once by SHA-256 hash in CompanyBrandAssets;
old assets are not deleted when the profile changes. The snapshot JSON references
the asset hash; asset lookup verifies the content and fails on missing/corrupt
images. The hash reference is validated in code, not a database foreign key.
The normal repository save persists snapshot and asset in the same EF save.

A database that already has the company-profile migration is backed up with
SQLite backup API and an integrity check before the new migration, as
erp.pre-company-snapshots.db. Do not downgrade the live database. Rollback is
tested on temporary databases only.

At desktop startup, pre-snapshot documents are reconstructed from the former
fixed renderer inputs, not the current company settings (which might already
have been edited in phase 2). Their LegacyReconstruction flag is true,
CompanyId/ProfileRevision are unknown, and CapturedUtc is reconstruction time,
not an asserted historical creation time. The original fixed bank footer is
retained for unchanged historical documents. Existing stored snapshots are
never overwritten by reconstruction. Legacy compatibility inputs remain in
the code pending the neutral-distribution cleanup; this is not yet a generic
external release.

## New documents and export
All repository creates use the saved current company, never a snapshot supplied
by a copied entity. This includes duplicate and conversion creates in this
phase. Source document customer/item snapshots and provenance remain unchanged.
Ordinary saves preserve the stored company snapshot; the incoming desktop
entity is not authoritative. A draft saved before company setup may complete
its initial identity once; export with a blank company name is rejected.

The default account must be active and exactly match the document currency.
No arbitrary account or USD fallback is selected. PL uses a linked source
document currency when known; a standalone PL has no currency and no default
bank. A deliberate currency change preserves the historical brand but replaces
the bank with the matching current default only if company ID and printed
name both match. Otherwise the previous account is cleared. Existing
downstream currency protection is retained.

The desktop resolves the snapshot using the saved document ID, then passes
the explicit render context to the independent Documents library. A missing
bank results in an omitted footer and an export status warning when enabled.
Existing nonempty free-text BankInformation on a new PI/invoice/contract
overrides the structured footer, so two conflicting payment destinations
are not printed. This explicit text is still rendered by the existing
document body; the profile flag controls the structured footer. Historical
legacy body/footer behavior is retained. The current renderer cannot print
a distinct beneficiary or intermediary bank in its fixed four-line footer.
A mismatched beneficiary on a nonlegacy structured account is rejected
before export; dedicated layout/selection improvements remain in phase 3B.

The captured company details do not imply byte-identical historical files
after future renderer changes. Website and intermediary bank are captured
but not rendered by the existing template. There is no new document
issuance/locking workflow, distributed concurrency or manual rebranding.

## Verification
    dotnet run --project tests/MiniERP.CompanySnapshotIntegration -c Release
    dotnet run --project tests/MiniERP.CompanyProfileIntegration -c Release
    dotnet run --project Desktop/MiniERP.Desktop.Avalonia

Integration tests use synthetic companies, logos, accounts and disposable
SQLite files. They exercise five document kinds, old/new identity,
logo deduplication, deletion of current accounts, currency changes, ten
render entry points, and pre-snapshot migration/backfill. XLSX content is
reopened and checked; PDF testing checks generation, not extracted text or
pixel layout. User acceptance should compare actual saved old and new
documents and verify the local backup. No real business database is uploaded.

## Next (3B)
Add explicit account selection, safe account replacement on drafts, review
of derived-document company/bank inheritance, confirmation on payment
destination changes and the complete beneficiary/intermediary bank policy.
Then run final cross-platform and migration acceptance (phase 4).
