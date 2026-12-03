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
    Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation);
    Task CreateInvoiceAsync(Invoice invoice, Guid? selectedBankAccountId = null, string? bankConfirmationToken = null);
    Task UpdateInvoiceAsync(Invoice invoice);
    Task DeleteInvoiceAsync(int id);
}
