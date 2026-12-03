# Company snapshots: 3B invoice payment destination

## Scope

Start from the accepted `feature/takeover-regression@559bea8` (company
snapshot baseline `9852afe`). This phase covers new PI and commercial invoice
account selection and PI-to-commercial payment confirmation. No invoice
lifecycle redesign, schema migration, PL/Quotation/Contract behavior change,
intermediary bank layout, or MCP write access.

## Rules

- Automatic uses the current active default for the exact document currency.
  An explicit selection is a local draft choice, separate from company defaults.
  Inactive accounts and accounts in other currencies cannot be selected or saved.
  No matching default means no structured bank footer; there is no cross-currency fallback.
- The repository resolves the authoritative company/account at creation and
  freezes the selected payment destination in the existing snapshot. PDF and
  XLSX use that snapshot. Later settings changes do not rewrite it. An explicitly
  selected account is first-save only; changing its payment destination after
  saving is out of scope. Existing automatic and historical documents preserve
  the previous edit and legacy free-text behavior.
- PI conversion presents the source and proposed destinations when they differ.
  The acknowledgement is rechecked against the current data when saving; a
  changed destination requires a new review. Cancelling does not create a new
  invoice. The bank picker and confirmation show masked account descriptions.
- Legacy free text and a new explicit structured selection cannot both apply.
  Using the existing manual-only path suppresses the structured footer for
  normal saved snapshots. This phase does not redesign separately printed
  beneficiaries or intermediary bank instructions.

## Verification

```sh
dotnet run --project tests/MiniERP.InvoiceBankIntegration -c Release
dotnet run --project tests/MiniERP.InvoiceIntegration -c Release
dotnet run --project tests/MiniERP.CompanySnapshotIntegration -c Release
dotnet test tests/MiniERP.UiHeadlessTests -c Release
```

The new integration suite uses two temporary SQLite files and synthetic
customers/account numbers. It exercises automatic and explicit selections,
invalid accounts, payment-text conflict, absence of a compatible default,
unconfirmed and stale conversion, confirmation, history, and both export
formats. Pass a test-only output directory after `--` to produce sample files.
The Ubuntu/Windows/macOS CI matrix retains existing regression steps.

For native desktop acceptance, use an isolated, disposable database:

1. Configure two active USD accounts, with only one marked default. Also
   configure an inactive USD account and an active EUR account. Create a USD PI
   and a commercial invoice. Verify that Automatic uses the USD default and
   that the only other choice is the active alternate USD account.
2. Save a PI with the alternate account and compare PDF and XLSX. Change or
   retire that account in settings and re-export the PI; the earlier destination
   remains unchanged. No production company details or databases are needed.
3. Convert the saved PI to a commercial invoice. Verify that the review
   compares masked destinations, that cancel leaves no commercial invoice, and
   that confirmation saves and exports only the reviewed account.
4. Check that the saved UI does not offer structured replacement, and that
   free text and an explicit account cannot compete. Verify change of currency
   in a new draft resets the explicit selection and reloads eligible accounts.

Do not merge or start another phase before acceptance.
