namespace MiniERP.ApplicationLayer.Invoices;

/// <summary>A same-currency bank choice safe to render in a local draft picker.</summary>
public sealed record InvoiceBankOption(Guid AccountId, string Label, string BankName,
    string MaskedAccountNumber, bool IsDefault);

public sealed record InvoiceBankSelection(IReadOnlyList<InvoiceBankOption> Options,
    Guid? SelectedAccountId, bool RequiresConfirmation, string SourcePaymentDisplay,
    string TargetPaymentDisplay, string? ConfirmationToken, bool UsesManualBankInformation,
    bool ShowsConfiguredBank);
