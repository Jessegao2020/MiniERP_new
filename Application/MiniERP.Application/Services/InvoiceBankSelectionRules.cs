using System.Security.Cryptography;
using System.Text.Json;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

/// <summary>Shared rules for draft review and the authoritative first-save capture.</summary>
public static class InvoiceBankSelectionRules
{
    public static (InvoiceBankSelection Selection, CompanyBankSnapshot? Bank) Resolve(
        CompanyProfile? profile, InvoiceType type, string documentCurrency, Invoice? sourceProforma,
        Guid? selectedAccountId, string? bankInformation)
    {
        var kind = type switch
        {
            InvoiceType.Proforma => DocumentSourceType.ProformaInvoice,
            InvoiceType.Commercial => DocumentSourceType.CommercialInvoice,
            _ => throw new InvalidOperationException("Unsupported invoice type.")
        };
        if (sourceProforma is not null && (sourceProforma.Type != InvoiceType.Proforma || type != InvoiceType.Commercial))
            throw new InvalidOperationException("Payment destination comparison requires a PI and a commercial invoice.");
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
            if (!string.Equals(account.Beneficiary.Trim(), profile!.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The selected bank beneficiary differs from the company name and cannot be represented by the current footer.");
            bank = CompanySnapshotRules.FreezeBank(account);
        }
        else
            bank = CompanySnapshotRules.SelectDefault(profile, currency);

        var effectiveTarget = EffectivePayment(bank, bankInformation, showsBank, legacy: false);
        Payment? effectiveSource = null;
        string? token = null;
        if (sourceProforma is not null)
        {
            var snapshot = sourceProforma.CompanySnapshotJson is { } json ? CompanySnapshotRules.Parse(json) : null;
            effectiveSource = EffectivePayment(snapshot?.Bank, sourceProforma.BankInformation,
                snapshot?.ShowBank == true, snapshot?.LegacyReconstruction == true);
            if (effectiveSource != effectiveTarget)
            {
                // The confirmation is an acknowledgement of this exact preview, not
                // an authorization primitive. Hash unmasked values, not display labels.
                var review = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    SourceId = sourceProforma.Id, CompanyId = profile?.CompanyId, Type = type,
                    Currency = currency, Source = effectiveSource, Target = effectiveTarget
                });
                token = Convert.ToHexString(SHA256.HashData(review));
            }
        }

        return (new InvoiceBankSelection(options, effectiveTarget.Bank is null ? null : bank?.AccountId,
            token is not null, effectiveSource is null ? "" : Display(effectiveSource),
            Display(effectiveTarget), token, hasManual, showsBank), bank);
    }

    private static Payment EffectivePayment(CompanyBankSnapshot? bank, string? manual, bool showBank, bool legacy)
    {
        var text = string.IsNullOrWhiteSpace(manual) ? null : manual.Trim();
        // Mirror SavedDocumentRender: explicitly entered text suppresses the
        // configured footer unless this is a reconstructed legacy document.
        // ID/address/intermediary are not the destination being compared.
        var effectiveBank = showBank && (legacy || text is null) && bank is not null
            ? new PrintedAccount(bank.Currency, bank.Beneficiary, bank.BankName, bank.AccountNumber, bank.SwiftCode)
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

    private sealed record PrintedAccount(string Currency, string Beneficiary, string BankName, string Number, string SwiftCode);
    private sealed record Payment(PrintedAccount? Bank, string? Manual);
}
