using MiniERP.Domain;
using MiniERP.ApplicationLayer.Invoices;

namespace MiniERP.ApplicationLayer.Services;

public interface IInvoiceService
{
    Task<IEnumerable<Invoice>> GetAllInvoicesAsync();
    Task<IEnumerable<Invoice>> GetInvoicesByCustomerIdAsync(int customerId);
    Task<IEnumerable<Invoice>> GetInvoicesByTypeAsync(InvoiceType type);
    Task<Invoice?> GetInvoiceByIdAsync(int id);
    Task<Invoice?> GetInvoiceByNumberAsync(string invoiceNumber);
    Task<InvoiceBankSelection> ReviewPaymentAsync(Invoice invoice, Guid? selectedId, InvoicePaymentEdit edit);
    Task UpdatePaymentAsync(Invoice invoice, Guid? selectedId, string? token, InvoicePaymentEdit edit);

    Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation,
        DocumentSourceType sourceType = DocumentSourceType.ProformaInvoice);
    Task CreateInvoiceAsync(Invoice invoice, Guid? selectedBankAccountId = null, string? bankConfirmationToken = null, InvoicePaymentEdit? paymentEdit = null);
    Task UpdateInvoiceAsync(Invoice invoice);
    Task DeleteInvoiceAsync(int id);
}
