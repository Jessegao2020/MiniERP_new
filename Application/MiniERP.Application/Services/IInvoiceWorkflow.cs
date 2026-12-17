using MiniERP.ApplicationLayer.Invoices;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public interface IInvoiceWorkflow
{
    Task<InvoiceDetailDto> CreateAsync(InvoiceRequest request);
    Task<InvoiceDetailDto> UpdateAsync(int id, InvoiceRequest request);
    Task<InvoiceBankSelection> ReviewPaymentAsync(Invoice invoice, Guid? selectedId, InvoicePaymentEdit edit);

    Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId = null, Guid? selectedAccountId = null, string? bankInformation = null,
        DocumentSourceType sourceType = DocumentSourceType.ProformaInvoice);
    Task<InvoiceDetailDto> ConvertAsync(DocumentSourceType sourceType, int sourceId, InvoiceType targetType,
        Guid? selectedBankAccountId = null, string? bankConfirmationToken = null);
    Task<InvoiceDetailDto?> GetDetailAsync(int id);
    Task<IReadOnlyList<InvoiceSummaryDto>> GetHistoryAsync(int customerId, InvoiceType? type = null);
    Task DeleteAsync(int id);
    // Trusted desktop edit-buffer adapter only; never bind remote input to entities.
    Task<string?> SavePreparedAsync(Invoice invoice, bool isNew, int? contactId = null,
        Guid? selectedBankAccountId = null, string? bankConfirmationToken = null, InvoicePaymentEdit? paymentEdit = null);
}
