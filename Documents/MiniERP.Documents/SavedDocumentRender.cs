using MiniERP.Domain;

namespace MiniERP.Documents;

/// <summary>Map a saved immutable business snapshot to the independent render context.
/// A free-text bank override on a new invoice/contract is rendered by the existing
/// document body, never together with a second, potentially conflicting footer.</summary>
public sealed record SavedDocumentRender(DocumentRenderContext Context, string? Warning)
{
    public static SavedDocumentRender From(CompanySnapshotRenderData data, string? manualBank = null)
    {
        var s = data.Snapshot;
        if (s.PaymentState == InvoicePaymentState.Draft)
            throw new InvalidOperationException("Finalize payment in Price / Terms before exporting this draft.");
        if (string.IsNullOrWhiteSpace(s.Name))
            throw new InvalidOperationException("Set and save the company name in Settings > Company, then save the draft again before exporting.");
        DocumentBankDetails? bank = null;
        string? warning = null;
        var explicitBank = !string.IsNullOrWhiteSpace(manualBank);
        if (s.ShowBank && (s.LegacyReconstruction || !explicitBank))
        {
            if (s.Bank is { } b)
            {
                if (!s.LegacyReconstruction && b.Currency != s.Currency)
                    throw new InvalidOperationException("The saved bank account does not match the document currency.");
                // The existing footer has no separate beneficiary line. Never
                // imply that a different beneficiary is the printed company.
                if (!s.LegacyReconstruction && !string.Equals(b.Beneficiary.Trim(), s.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The selected bank beneficiary differs from the saved company name. Use an explicit Bank Information field or review the bank account before issuing the document.");
                bank = new DocumentBankDetails(b.BankName, b.BankAddress, b.AccountNumber, b.SwiftCode);
            }
            else if (!string.IsNullOrWhiteSpace(s.Currency))
                warning = $"No saved default bank account for {s.Currency}; bank footer omitted.";
            else warning = "No document currency; bank footer omitted.";
        }
        else if (explicitBank && !s.LegacyReconstruction)
            warning = "Document Bank Information is used instead of the configured bank footer.";
        return new(new DocumentRenderContext(s.Name, s.Tagline, s.Street, s.PostalCode, s.City,
            s.Country, data.LogoBase64, bank), warning);
    }

    public string Status(string success) => Warning is null ? success : success + " " + Warning;
}
