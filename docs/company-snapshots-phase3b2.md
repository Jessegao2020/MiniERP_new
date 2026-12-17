# Company snapshots 3B-2 — payment drafts

The maintainer accepted 3B-1 on feature/invoice-bank-selection at 1cdba000.
This candidate on feature/invoice-payment-drafts awaits desktop acceptance.
Payment status applies only to the destination and currency. It does not
represent issuance, payment received, or a lock on the rest of an invoice.

## Decisions

- Existing JSON without PaymentState remains Standard. No migration or
  inference from age, exports, or absence of downstream records. Use this
  build consistently with draft data. Older binaries do not enforce the flag.
- New PI and commercial invoice editors offer an unchecked payment draft option.
  Leaving it off preserves the first-save selection policy. New commercial
  conversions from a PI also lock automatic and manual destinations when
  the user confirmed a change. Unchanged conversions keep normal currency rules.
- An opted-in draft defaults to keeping the saved bank on reopen. The user
  can explicitly request Automatic, choose an active same-currency account,
  or use manual instructions with Automatic. Currency conversion resets the
  picker. Only the payment portion changes. Brand, logo and origin remain.
- Review compares the saved and proposed printed destination. The repository
  rechecks the saved snapshot, manual text, profile revision on fresh selection,
  confirmation, and downstream guard inside the SQLite write transaction.
  The revision check also protects first saves from stale desktop choices.
- Clear the option and save to confirm the one-way payment lock. Inactive or
  modified accounts must be reselected before release. The normal saved
  render path and creation of invoices, contracts and packing lists from
  an invoice reject a source still in draft. No changes to their templates,
  other inheritance rules, MCP access or general document lifecycle.

## Acceptance

Use a disposable profile with synthetic customers and two active USD accounts.
Run dotnet run --project tests/MiniERP.InvoiceBankIntegration -c Release
and dotnet build Desktop/MiniERP.Desktop.Avalonia -c Release. The existing
matrix also exercises invoice, snapshot, migration and headless regressions.

1. For each invoice type, opt in before saving with the alternate account.
   Reopen and verify the masked saved payment. Export and conversion must wait.
2. Pick the default. Cancel the review and reopen without saving. Verify
   the original account. Repeat and confirm. Verify the new masked account.
3. Check currency conversion resets the selection. Change company settings
   while a fresh selection is pending. Save must require a refresh.
4. Clear the draft checkbox, save and cancel. Confirm on a second try.
   Check that payment and currency are locked. Verify the same account
   appears in PDF and XLSX after editing the company default.
5. Open pre-existing documents. They must never become editable payment drafts.
   Confirm the normal (unchecked) new document path still works.

CI samples use synthetic data only. Native checks remain separate from CI.
