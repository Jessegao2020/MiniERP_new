# Phase 1: desktop and document regression

Baseline: company snapshots `9852afe` and takeover documentation `12db843`.
Scope: test code and CI only. No changes to production sources, database schema,
document templates, SDK target, or Avalonia version.

## Verification commands

```sh
dotnet test tests/MiniERP.UiHeadlessTests/MiniERP.UiHeadlessTests.csproj -c Release
dotnet run --project tests/MiniERP.DocumentAcceptance -c Release
dotnet run --project tests/MiniERP.SalesXlsxSmoke -c Release
```

The [CI workflow](../.github/workflows/quotation-regression.yml) runs on
Ubuntu, Windows and macOS. The existing business, disposable SQLite, and
PDF/XLSX regression steps remain in place. The Sales XLSX smoke tests already
assert two-decimal display, full stored unit-price precision, and formula
recalculation after quantity changes.

The new packing-list check exports a fixed, compact synthetic fixture.
It parses PDF page count and text, reopens the XLSX, verifies the customer
name and absence of a redundant CUSTOMER title, and inspects the exact
print area and A4 portrait 100% scaling in the saved spreadsheet. The
optional output argument writes a synthetic PDF/XLSX pair for review:

```sh
dotnet run --project tests/MiniERP.DocumentAcceptance -c Release -- /tmp/minierp-samples
```

The headless suite uses the production ContactPickerWindow and theme
resources without starting the ERP's database or dependency injection.
It checks filtering versus sorting, column alignment before and after resize,
and live light/dark switching. It does not cover the document-list TOTAL
columns or replace native window-manager, dialog, or rendering checks. The document suite
uses no database and does not load a real company profile.

## Recorded Linux results

- The synthetic Packing List acceptance check passed, including parsed PDF
  text/page count and XLSX metadata. Sales XLSX, Company Profile, and
  Company Snapshot integration tests also passed.
- Avalonia desktop and the headless test project built, and all three
  Contact Picker tests passed on the isolated Dot Linux shell.
- These results are not a separate Codex Cloud run or native Excel validation.

## Acceptance

1. Check the CI result for each platform. Record exact failures rather than
   changing a business rule, a template, or an expected assertion to hide them.
2. In Excel Print Preview with A4, open the compact PL sample and verify one
   printed page at actual size; compare the recipient block with the PDF.
   An XLSX sheet count or print metadata alone does not establish Excel's page count.
3. Where available, check Mint, Windows and macOS desktop behavior using isolated
   settings and synthetic data, including maximize, DPI and native export dialogs.
4. Submit results and samples for maintainer review. Do not merge or enter the next
   phase before acceptance.
