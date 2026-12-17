using System.Text.Json;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public static class CompanySnapshotRules
{
    public static string Currency(string? value) => (value ?? "").Trim().ToUpperInvariant();

    public static bool ShowBank(CompanyProfile p, DocumentSourceType kind) => kind switch
    {
        DocumentSourceType.Quotation => p.ShowBankOnQuotation,
        DocumentSourceType.ProformaInvoice => p.ShowBankOnProforma,
        DocumentSourceType.CommercialInvoice => p.ShowBankOnInvoice,
        DocumentSourceType.Contract => p.ShowBankOnContract,
        DocumentSourceType.PackingList => p.ShowBankOnPackingList,
        _ => throw new InvalidOperationException("Unsupported document kind.")
    };

    public static CompanyBankSnapshot? SelectDefault(CompanyProfile? profile, string currency)
    {
        if (profile is null || currency.Length != 3) return null;
        var selected = profile.BankAccounts.SingleOrDefault(a => a.IsActive && a.IsDefault &&
            Currency(a.Currency) == currency);
        return selected is null ? null : FreezeBank(selected);
    }

    public static CompanyBankSnapshot FreezeBank(CompanyBankAccount a)
        => new(a.Id, Currency(a.Currency), a.Beneficiary, a.BankName, a.BankAddress,
            a.AccountNumber, a.SwiftCode, a.IntermediaryBank);

    public static CompanySnapshot Capture(CompanyProfile? p, DocumentSourceType kind, string currency, string? logoHash)
        => new(1, p?.CompanyId, p?.Revision, DateTime.UtcNow, false, p?.Name ?? "",
            p?.Tagline ?? "", p?.Street ?? "", p?.PostalCode ?? "", p?.City ?? "",
            p?.Country ?? "", p?.Website ?? "", logoHash, Currency(currency),
            p is not null && ShowBank(p, kind), SelectDefault(p, Currency(currency)));

    // The company identity/logo remain historical. A deliberate currency change
    // must never carry a bank for the previous currency into the new document.
    // Only use a current default when the company identity AND printed name match.
    public static CompanySnapshot ChangeCurrency(CompanySnapshot old, CompanyProfile? current, string currency)
    {
        currency = Currency(currency);
        if (old.Currency == currency) return old;
        if (old.InvoiceBankSelectionExplicit || old.PaymentState == InvoicePaymentState.Locked)
            throw new InvalidOperationException("Payment and currency are locked for this invoice. Create a new document to change the payment destination.");
        var sameCompany = current is not null && current.CompanyId == old.CompanyId &&
            string.Equals(current.Name, old.Name, StringComparison.Ordinal);
        return old with { Currency = currency, Bank = sameCompany ? SelectDefault(current, currency) : null };
    }

    public static string Serialize(CompanySnapshot value) => JsonSerializer.Serialize(value);
    public static CompanySnapshot Parse(string value)
    {
        var snapshot = JsonSerializer.Deserialize<CompanySnapshot>(value)
            ?? throw new InvalidOperationException("Company snapshot is missing.");
        if (snapshot.Version != 1)
            throw new InvalidOperationException("Unsupported company snapshot version.");
        return snapshot;
    }
}

public interface ICompanySnapshotReader
{
    Task<MiniERP.ApplicationLayer.Invoices.InvoiceBankSelection> ReviewContractAsync(Contract contract);
    Task<CompanySnapshotRenderData> GetAsync(DocumentSourceType kind, int id);
}
