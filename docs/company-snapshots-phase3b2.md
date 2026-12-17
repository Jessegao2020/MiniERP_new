# Company snapshots 3B-2 — payment drafts and derived documents

Base feature/invoice-bank-selection at 1cdba000. Candidate branch
feature/invoice-payment-drafts awaits native desktop acceptance.
Payment status covers currency and payment instructions only. It does
not imply that an invoice was sent or paid, or lock unrelated fields.

## Saving and releasing invoices

- In the desktop editor with a configured company, new PI and commercial
  invoices start with Keep payment editable (draft) selected. Normal Save
  retains this status. A saved draft can change prices, currency, or account.
  The picker starts on Keep saved payment. Choosing Automatic explicitly
  requests the current default. Manual Bank Information overrides Automatic.
- A currency change resets the picker. An incompatible account is never
  carried into another currency. The original logo and company stay intact.
- Clearing the checkbox and saving, exporting or starting a conversion
  prompts for a permanent payment lock. Cancelling that review writes nothing.
  Confirming saves and locks before file selection or opening a derived editor.
  Cancelling a subsequent file picker does not undo the lock.
- Prior records without PaymentState remain Standard. No existing record
  is inferred to be a draft. Old explicit selections stay locked. Automatic
  records require review if their actual printed payment changes. Downstream
  references prevent currency and payment changes. New headless requests
  without a desktop edit still use the previous creation contract.
- Use the same build for a shared database. The flags live in snapshot
  JSON and older binaries cannot enforce them. No schema migration.
- The repository checks the saved payment, company revision on fresh
  selection, downstream links and confirmation inside the write transaction.
  Only active accounts in the document currency can be selected. A retired
  saved draft account must be replaced before it can be printed.

## Source rules

Use the persisted source identity, logo and address when company ID and
printed name still match. A changed identity requires separate creation.
Unidentified legacy branding uses current company settings for new documents.
Target visibility settings apply. The source document is never rewritten.

- For existing conversion paths from quotations, contracts and invoices,
  invoice editors suggest the active, unchanged, printed source account.
  Automatic still means the current default. Callers can request the source
  suggestion via GetBankSelectionAsync and pass the ID to ConvertAsync.
- Invoice and contract saves compare printed destinations, including
  manual instructions. Changes require confirmation, checked again at save.
  A contract prefers the eligible source account and otherwise proposes
  the current same-currency default. Subsequent edits also require review.
- A linked packing list uses only the eligible printed source account.
  Manual, hidden or retired accounts result in an omitted footer. PL has
  no payment editor. A standalone PL still has no currency or bank.
- No new conversion paths, document templates, intermediary bank layout,
  MCP writes or full issuance workflow are included.

## Acceptance

Run dotnet run --project tests/MiniERP.InvoiceBankIntegration -c Release
and dotnet build Desktop/MiniERP.Desktop.Avalonia -c Release.
Use a disposable desktop profile and synthetic data only.

1. Save a PI and a commercial invoice using a nondefault USD account.
   Reopen, change the account and cancel review. Check original facts in
   a fresh editor. Confirm on another attempt. Check the masked destination.
2. Switch USD to CNY. Check prices, line identity and absence of USD account.
   Modify the profile while a new account selection is pending and verify
   the editor asks to reload the list.
3. Cancel finalization, reopen and verify draft state. Confirm, then check
   PDF and XLSX and verify payment and currency are locked.
4. Change the default account between quotation, PI, contract, invoice
   and PL. Check source branding, selected bank and cancellation on override.
   Retire the source account and check the PL omits payment instructions.
5. Check old automatic records require confirmation on manual text changes
   and saved explicit selections remain protected.

CI samples are synthetic. Native desktop checks remain separate.
