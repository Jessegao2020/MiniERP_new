using System.Security.Cryptography;
using System.Text.Json;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public sealed record PaymentSource(DocumentSourceType Kind, int Id, CompanySnapshot? Snapshot, string? Manual);

/// <summary>Shared rules for draft review and the authoritative first-save capture.</summary>
public static class InvoiceBankSelectionRules
{
    public static (InvoiceBankSelection Selection, CompanyBankSnapshot? Bank) Resolve(
        CompanyProfile? profile, InvoiceType type, string documentCurrency, PaymentSource? source,
        Guid? selectedAccountId, string? bankInformation)
    {
        var kind = type switch
        {
            InvoiceType.Proforma => DocumentSourceType.ProformaInvoice,
            InvoiceType.Commercial => DocumentSourceType.CommercialInvoice,
            _ => throw new InvalidOperationException("Unsupported invoice type.")
        };
        var currency = CompanySnapshotRules.Currency(documentCurrency);
        // Do not broaden the current invoice currency set just because company settings
        // can store three-letter ISO currencies outside it.
        if (!QuotationRules.IsSupportedCurrency(currency))
            throw new InvalidOperationException("Unsupported invoice currency.");

        var eligible = profile?.BankAccounts.Where(a => a.IsActive &&
                CompanySnapshotRules.Currency(a.Currency) == currency)
            .OrderByDescending(a => a.IsDefault).ThenBy(a => a.Label, StringComparer.Ordinal)
            .ThenBy(a => a.Id).ToArray() ?? [];
        var options = eligible.Select(a =>
            new InvoiceBankOption(a.Id, a.Label, a.BankName, Mask(a.AccountNumber), a.IsDefault)).ToArray();
        var hasManual = !string.IsNullOrWhiteSpace(bankInformation);
        var showsBank = profile is not null && CompanySnapshotRules.ShowBank(profile, kind);
        CompanyBankSnapshot? bank;
        if (selectedAccountId is { } requested)
        {
            if (hasManual)
                throw new InvalidOperationException("Clear manual Bank Information before selecting a configured bank account.");
            if (!showsBank)
                throw new InvalidOperationException("The configured bank footer is hidden for this document type. Review Company Settings before selecting an account.");
            var account = eligible.SingleOrDefault(a => a.Id == requested)
                ?? throw new InvalidOperationException($"Choose an active bank account for {currency}.");
            bank = CompanySnapshotRules.FreezeBank(account);
        }
        else
            bank = CompanySnapshotRules.SelectDefault(profile, currency);

        if (selectedAccountId is not null)
            ValidateBeneficiary(bank, profile!.Name, showsBank, hasManual);

        var comparison = Compare(source, kind, currency, profile?.CompanyId, bank, bankInformation, showsBank);
        return (comparison with
        {
            Options = options,
            HasCompany = !string.IsNullOrWhiteSpace(profile?.Name),
            SuggestedSourceAccountId = showsBank && !hasManual
                ? EligibleSourceBank(profile, source, currency)?.AccountId : null,
            OptionsStamp = OptionsStamp(profile, type, currency)
        }, bank);
    }

    public static CompanyBankSnapshot? EligibleSourceBank(CompanyProfile? profile, PaymentSource? source, string currency)
    {
        if (source?.Snapshot is not { LegacyReconstruction: false, ShowBank: true, Bank: { } bank } saved ||
            !string.IsNullOrWhiteSpace(source.Manual) || profile is null || saved.CompanyId != profile.CompanyId ||
            saved.Name != profile.Name || bank.Currency != currency || saved.Currency != currency)
            return null;
        return profile.BankAccounts.Any(a => a.IsActive && CompanySnapshotRules.FreezeBank(a) == bank) ? bank : null;
    }

    public static InvoiceBankSelection Compare(PaymentSource? source, DocumentSourceType kind,
        string currency, Guid? companyId, CompanyBankSnapshot? bank, string? manual, bool show, bool legacy = false)
    {
        var old = source?.Snapshot;
        var from = source is null ? null : EffectivePayment(old?.Bank, source.Manual,
            old?.ShowBank == true, old?.LegacyReconstruction == true);
        var to = EffectivePayment(bank, manual, show, legacy);
        var changed = from is not null && from != to;
        var token = changed ? Stamp(new { SourceKind = source!.Kind, SourceId = source.Id,
            old?.CompanyId, TargetCompany = companyId, kind, currency, From = from, To = to }) : null;
        return new InvoiceBankSelection([], to.Bank is null ? null : bank?.AccountId, changed,
            from is null ? "" : Display(from), Display(to), token, to.Manual is not null, show)
            { DestinationChanged = changed };
    }

    public static (InvoiceBankSelection Selection, CompanySnapshot Snapshot) ReviewStandard(
        CompanyProfile? profile, Invoice stored, Invoice proposed)
    {
        var old = CompanySnapshotRules.Parse(stored.CompanySnapshotJson!);
        if (old.PaymentState != InvoicePaymentState.Standard || old.InvoiceBankSelectionExplicit ||
            stored.Type != proposed.Type || stored.Id != proposed.Id)
            throw new InvalidOperationException("Payment information and currency are locked for this invoice.");
        var next = CompanySnapshotRules.ChangeCurrency(old, profile, proposed.Currency);
        var kind = stored.Type == InvoiceType.Proforma ? DocumentSourceType.ProformaInvoice : DocumentSourceType.CommercialInvoice;
        var review = Compare(new PaymentSource(kind, stored.Id, old, stored.BankInformation),
            kind, next.Currency, next.CompanyId, next.Bank, proposed.BankInformation, next.ShowBank, next.LegacyReconstruction);
        if (review.RequiresConfirmation && !old.LegacyReconstruction)
            ValidateBeneficiary(next.Bank, next.Name, next.ShowBank, review.UsesManualBankInformation);
        return (review with { ReviewingSavedPayment = true }, next);
    }

    private static string Stamp(object value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    public static string OptionsStamp(CompanyProfile? profile, InvoiceType type, string currency) =>
        Stamp(new { profile?.CompanyId, profile?.Revision, type, Currency = CompanySnapshotRules.Currency(currency) });

    public static string SavedStamp(Invoice invoice) =>
        Stamp(new { invoice.Id, invoice.CompanySnapshotJson, invoice.BankInformation });

    public static string SavedDisplay(CompanySnapshot snapshot, string? manual) =>
        Display(EffectivePayment(snapshot.Bank, manual, snapshot.ShowBank, snapshot.LegacyReconstruction));

    public static void ValidateBeneficiary(CompanyBankSnapshot? bank, string name, bool show, bool manual)
    {
        if (!manual && show && bank is not null &&
            !string.Equals(bank.Beneficiary.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The bank beneficiary differs from the company name. Choose a compatible account.");
    }

    public static void CheckOptions(InvoicePaymentEdit edit, string current)
    {
        if (edit.OptionsStamp != current)
            throw new InvalidOperationException("Company settings have changed. Reload accounts and review your selection.");
    }

    public static (InvoiceBankSelection Selection, CompanySnapshot Snapshot) ReviewDraft(
        CompanyProfile? profile, Invoice stored, Invoice proposed, Guid? selectedId, InvoicePaymentEdit edit)
    {
        var old = CompanySnapshotRules.Parse(stored.CompanySnapshotJson
            ?? throw new InvalidOperationException("Missing saved payment snapshot."));
        if (old.PaymentState != InvoicePaymentState.Draft || old.LegacyReconstruction ||
            stored.Id != proposed.Id || stored.Type != proposed.Type)
            throw new InvalidOperationException("Only a saved payment draft can change accounts.");
        if (edit.SavedStamp != SavedStamp(stored))
            throw new InvalidOperationException("Saved payment information changed. Reopen the draft.");
        var currency = CompanySnapshotRules.Currency(proposed.Currency);
        var manual = !string.IsNullOrWhiteSpace(proposed.BankInformation);
        var next = old with { PaymentState = edit.KeepDraft ? InvoicePaymentState.Draft : InvoicePaymentState.Locked };
        if (edit.KeepSavedBank)
        {
            if (selectedId is not null || currency != old.Currency)
                throw new InvalidOperationException("Select a bank for the new currency.");
            if (manual && old.InvoiceBankSelectionExplicit)
                throw new InvalidOperationException("Choose Automatic before entering manual payment instructions.");
        }
        else
        {
            CheckOptions(edit, OptionsStamp(profile, stored.Type, currency));
            if (profile is null || old.CompanyId != profile.CompanyId || old.Name != profile.Name)
                throw new InvalidOperationException("Company identity changed. Create a new document to use the new company.");
            var resolved = Resolve(profile, stored.Type, currency, null, selectedId, proposed.BankInformation);
            if (resolved.Selection.ShowsConfiguredBank != old.ShowBank)
                throw new InvalidOperationException("Bank visibility has changed. Restore the original setting or create a new document.");
            next = next with { Currency = currency, Bank = resolved.Bank, InvoiceBankSelectionExplicit = selectedId.HasValue };
        }

        // Retain the saved values on ordinary saves, even after a default changes.
        // Before releasing a draft ensure the printed account is still usable.
        ValidateBeneficiary(next.Bank, next.Name, next.ShowBank, manual);
        var from = EffectivePayment(old.Bank, stored.BankInformation, old.ShowBank, false);
        var to = EffectivePayment(next.Bank, proposed.BankInformation, next.ShowBank, false);
        if (to.Bank is not null && (!edit.KeepDraft || from != to) &&
            (profile is null || profile.CompanyId != old.CompanyId || profile.Name != old.Name ||
             !profile.BankAccounts.Any(a => a.IsActive && CompanySnapshotRules.FreezeBank(a) == next.Bank)))
            throw new InvalidOperationException("Saved bank account has changed or is inactive. Select an active account.");
        var confirm = from != to || !edit.KeepDraft || currency != old.Currency;
        var token = confirm ? Stamp(new { edit.SavedStamp, stored.Type, currency, next.PaymentState,
            next.Bank, next.InvoiceBankSelectionExplicit, From = from, To = to }) : null;
        return (new InvoiceBankSelection([], next.Bank?.AccountId, confirm,
            Display(from), Display(to), token, manual, next.ShowBank)
            { IsDraftReview = true, Finalizing = !edit.KeepDraft, DestinationChanged = from != to }, next);
    }

    private static Payment EffectivePayment(CompanyBankSnapshot? bank, string? manual, bool showBank, bool legacy)
    {
        var text = string.IsNullOrWhiteSpace(manual) ? null : manual.Trim();
        // Mirror SavedDocumentRender: explicitly entered text suppresses the
        // configured footer unless this is a reconstructed legacy document.
        // ID/intermediary are not the destination being compared.
        var effectiveBank = showBank && (legacy || text is null) && bank is not null
            ? new PrintedAccount(bank.Currency, bank.Beneficiary, bank.BankName, bank.BankAddress, bank.AccountNumber, bank.SwiftCode)
            : null;
        return new Payment(effectiveBank, text);
    }

    private static string Display(Payment payment)
    {
        var description = payment.Bank is { } bank
            ? $"{bank.Currency} · {bank.BankName} · {Mask(bank.Number)}"
            : null;
        if (payment.Manual is not null)
            return description is not null ? $"{description} + manual Bank Information (legacy)" : "Manual Bank Information";
        return description ?? "No bank information shown";
    }

    private static string Mask(string value)
    {
        var chars = new string(value.Where(char.IsLetterOrDigit).ToArray());
        return chars.Length > 4 ? "••••" + chars[^4..] : "••••";
    }

    private sealed record PrintedAccount(string Currency, string Beneficiary, string BankName, string Address, string Number, string SwiftCode);
    private sealed record Payment(PrintedAccount? Bank, string? Manual);
}
