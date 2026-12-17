namespace MiniERP.ApplicationLayer.Invoices;

/// <summary>A same-currency bank choice safe to render in a local draft picker.</summary>
public sealed record InvoiceBankOption(Guid AccountId, string Label, string BankName,
    string MaskedAccountNumber, bool IsDefault);

public sealed record InvoiceBankSelection(IReadOnlyList<InvoiceBankOption> Options,
    Guid? SelectedAccountId, bool RequiresConfirmation, string SourcePaymentDisplay,
    string TargetPaymentDisplay, string? ConfirmationToken, bool UsesManualBankInformation,
    bool ShowsConfiguredBank)
{
    public string OptionsStamp { get; init; } = "";
    public bool IsDraftReview { get; init; }
    public bool Finalizing { get; init; }
    public bool DestinationChanged { get; init; }
    public Guid? SuggestedSourceAccountId { get; init; }
    public bool HasCompany { get; init; }
    public bool ReviewingSavedPayment { get; init; }
}

/// <summary>Only new invoices can opt in. Stored state is authoritative for later edits.</summary>
public sealed record InvoicePaymentEdit(bool KeepDraft, string OptionsStamp,
    bool KeepSavedBank = false, string? SavedStamp = null, bool ReviewExisting = false);
