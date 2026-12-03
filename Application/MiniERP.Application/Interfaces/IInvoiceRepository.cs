using MiniERP.Domain;
using MiniERP.ApplicationLayer.Invoices;

namespace MiniERP.ApplicationLayer.Interfaces;

public interface IInvoiceRepository : IRepository<Invoice>
{
    Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation);
    Task<Invoice> AddWithBankSelectionAsync(Invoice invoice, Guid? selectedBankAccountId, string? bankConfirmationToken);
    Task<Invoice?> GetByNumberAsync(string invoiceNumber);
    Task<IEnumerable<Invoice>> GetByTypeAsync(InvoiceType type);
    Task<IEnumerable<Invoice>> GetByCustomerIdAsync(int customerId);
}
