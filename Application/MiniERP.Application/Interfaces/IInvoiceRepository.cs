using MiniERP.Domain;
using MiniERP.ApplicationLayer.Invoices;

namespace MiniERP.ApplicationLayer.Interfaces;

public interface IInvoiceRepository : IRepository<Invoice>
{
    Task<InvoiceBankSelection> ReviewPaymentAsync(Invoice invoice, Guid? selectedId, InvoicePaymentEdit edit);
    Task UpdatePaymentAsync(Invoice invoice, Guid? selectedId, string? token, InvoicePaymentEdit edit);

    Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation,
        DocumentSourceType sourceType = DocumentSourceType.ProformaInvoice);
    Task<Invoice> AddWithBankSelectionAsync(Invoice invoice, Guid? selectedBankAccountId, string? bankConfirmationToken, InvoicePaymentEdit? paymentEdit = null);
    Task<Invoice?> GetByNumberAsync(string invoiceNumber);
    Task<IEnumerable<Invoice>> GetByTypeAsync(InvoiceType type);
    Task<IEnumerable<Invoice>> GetByCustomerIdAsync(int customerId);
}
