using MiniERP.ApplicationLayer.Interfaces;
using MiniERP.Domain;
using MiniERP.ApplicationLayer.Invoices;

namespace MiniERP.ApplicationLayer.Services;

public sealed class InvoiceService : IInvoiceService
{
    private readonly IInvoiceRepository _repository;

    public InvoiceService(IInvoiceRepository repository) => _repository = repository;

    public Task<IEnumerable<Invoice>> GetAllInvoicesAsync() => _repository.GetAllAsync();
    public Task<IEnumerable<Invoice>> GetInvoicesByCustomerIdAsync(int customerId) => _repository.GetByCustomerIdAsync(customerId);
    public Task<IEnumerable<Invoice>> GetInvoicesByTypeAsync(InvoiceType type) => _repository.GetByTypeAsync(type);
    public Task<Invoice?> GetInvoiceByIdAsync(int id) => _repository.GetByIdAsync(id);
    public Task<Invoice?> GetInvoiceByNumberAsync(string invoiceNumber) => _repository.GetByNumberAsync(invoiceNumber);
    public Task<InvoiceBankSelection> ReviewPaymentAsync(Invoice invoice, Guid? selectedId, InvoicePaymentEdit edit)
        => _repository.ReviewPaymentAsync(invoice, selectedId, edit);

    public Task UpdatePaymentAsync(Invoice invoice, Guid? selectedId, string? token, InvoicePaymentEdit edit)
        => _repository.UpdatePaymentAsync(invoice, selectedId, token, edit);

    public Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation,
        DocumentSourceType sourceType = DocumentSourceType.ProformaInvoice)
        => _repository.GetBankSelectionAsync(type, currency, sourceProformaId, selectedAccountId, bankInformation, sourceType);
    public async Task CreateInvoiceAsync(Invoice invoice, Guid? selectedBankAccountId = null, string? bankConfirmationToken = null, InvoicePaymentEdit? paymentEdit = null)
        => await _repository.AddWithBankSelectionAsync(invoice, selectedBankAccountId, bankConfirmationToken, paymentEdit);
    public Task UpdateInvoiceAsync(Invoice invoice) => _repository.UpdateAsync(invoice);
    public Task DeleteInvoiceAsync(int id) => _repository.DeleteAsync(id);
}
