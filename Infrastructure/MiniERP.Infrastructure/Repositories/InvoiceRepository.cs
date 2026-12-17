using Microsoft.EntityFrameworkCore;
using MiniERP.ApplicationLayer.Interfaces;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Infrastructure.Data;

namespace MiniERP.Infrastructure.Repositories;

public sealed class InvoiceRepository : Repository<Invoice>, IInvoiceRepository
{
    public InvoiceRepository(ApplicationDbContext context) : base(context) { }

    public override async Task<IEnumerable<Invoice>> GetAllAsync()
        => await Query().OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id).ToListAsync();

    public override async Task<Invoice?> GetByIdAsync(int id)
        => await Query().FirstOrDefaultAsync(i => i.Id == id);

    public Task<Invoice?> GetByNumberAsync(string invoiceNumber)
        => Query().FirstOrDefaultAsync(i => i.InvoiceNumber == invoiceNumber);

    public async Task<IEnumerable<Invoice>> GetByTypeAsync(InvoiceType type)
        => await Query().Where(i => i.Type == type).OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id).ToListAsync();

    public async Task<IEnumerable<Invoice>> GetByCustomerIdAsync(int customerId)
        => await Query().Where(i => i.CustomerId == customerId).OrderByDescending(i => i.InvoiceDate).ToListAsync();

    public async Task<InvoiceBankSelection> ReviewPaymentAsync(Invoice invoice, Guid? selectedId, InvoicePaymentEdit edit)
    {
        var current = await GetByIdAsync(invoice.Id) ?? throw new InvalidOperationException("Invoice no longer exists.");
        return (await new CompanySnapshotStore(_context).ReviewPaymentAsync(current, invoice, selectedId, edit)).Selection;
    }

    public Task UpdatePaymentAsync(Invoice invoice, Guid? selectedId, string? token, InvoicePaymentEdit edit)
        => UpdateCoreAsync(invoice, selectedId, token, edit);

    public Task<InvoiceBankSelection> GetBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation,
        DocumentSourceType sourceType = DocumentSourceType.ProformaInvoice)
        => new CompanySnapshotStore(_context).GetInvoiceBankSelectionAsync(type, currency, sourceProformaId,
            selectedAccountId, bankInformation, sourceType);

    public override Task<Invoice> AddAsync(Invoice entity) => AddWithBankSelectionAsync(entity, null, null);

    public async Task<Invoice> AddWithBankSelectionAsync(Invoice invoice, Guid? selectedBankAccountId, string? bankConfirmationToken, InvoicePaymentEdit? paymentEdit = null)
    {
        if (invoice.Id != 0) throw new InvalidOperationException("Bank selection is only available before the first save.");
        // SQLite's transaction covers the source/profile re-read, the selected snapshot,
        // the logo asset, and the document write. A concurrent settings change cannot
        // replace the destination after confirmation but before the save.
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync() : null;
        await new CompanySnapshotStore(_context).CaptureInvoiceAsync(invoice, selectedBankAccountId, bankConfirmationToken, paymentEdit);
        await _dbSet.AddAsync(invoice);
        await _context.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
        return invoice;
    }

    public override Task UpdateAsync(Invoice invoice) => UpdateCoreAsync(invoice, null, null, null);

    private async Task UpdateCoreAsync(Invoice invoice, Guid? selectedId, string? token, InvoicePaymentEdit? edit)
    {
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync() : null;
        // Do not review a tracked version retained from an earlier operation in this scope.
        if (_dbSet.Local.Any(i => i.Id == invoice.Id))
        {
            var tracked = _dbSet.Local.Single(i => i.Id == invoice.Id);
            var persisted = await _dbSet.AsNoTracking().SingleOrDefaultAsync(i => i.Id == invoice.Id);
            if (persisted is null || persisted.CompanySnapshotJson != tracked.CompanySnapshotJson ||
                persisted.BankInformation != tracked.BankInformation || persisted.Currency != tracked.Currency)
                throw new InvalidOperationException("Saved payment information changed. Reopen the document.");
        }
        var existing = await _dbSet.Include(i => i.Items).FirstOrDefaultAsync(i => i.Id == invoice.Id)
            ?? throw new InvalidOperationException($"Invoice {invoice.Id} no longer exists.");

        var store = new CompanySnapshotStore(_context);
        var kind = existing.Type == InvoiceType.Proforma ? DocumentSourceType.ProformaInvoice : DocumentSourceType.CommercialInvoice;
        var snapshot = existing.CompanySnapshotJson is { } json ? CompanySnapshotRules.Parse(json) : null;
        if (snapshot?.PaymentState == InvoicePaymentState.Draft || edit is { ReviewExisting: false })
        {
            if (edit is null || snapshot?.PaymentState != InvoicePaymentState.Draft)
                throw new InvalidOperationException("Only a saved payment draft can use the payment review workflow.");
            if (await new DocumentCurrencyGuard(_context).HasDownstreamAsync(kind, invoice.Id))
                throw new InvalidOperationException("Cannot change draft payment with downstream sales documents.");
            var review = await store.ReviewPaymentAsync(existing, invoice, selectedId, edit);
            if (review.Selection.ConfirmationToken != token)
                throw new InvalidOperationException("Review and confirm the current draft payment before saving.");
            existing.CompanySnapshotJson = invoice.CompanySnapshotJson = CompanySnapshotRules.Serialize(review.Snapshot);
        }
        else
        {
            var manualChanged = (existing.BankInformation ?? "").Trim() != (invoice.BankInformation ?? "").Trim();
            if ((snapshot?.InvoiceBankSelectionExplicit == true || snapshot?.PaymentState == InvoicePaymentState.Locked) &&
                (manualChanged || existing.Currency != invoice.Currency))
                throw new InvalidOperationException("Payment information and currency are locked for this invoice.");
            if ((existing.Currency != invoice.Currency || manualChanged) &&
                await new DocumentCurrencyGuard(_context).HasDownstreamAsync(kind, invoice.Id))
                throw new InvalidOperationException("Cannot change currency or payment: this invoice has downstream sales documents.");
            if (snapshot is not null && (manualChanged || existing.Currency != invoice.Currency || edit is not null))
            {
                var request = edit ?? new InvoicePaymentEdit(false, "", SavedStamp: InvoiceBankSelectionRules.SavedStamp(existing),
                    ReviewExisting: true);
                var review = await store.ReviewPaymentAsync(existing, invoice, selectedId, request);
                if (review.Selection.ConfirmationToken != token)
                    throw new InvalidOperationException("Review and confirm the current payment before saving.");
            }
            await store.PreserveOnUpdateAsync(existing, invoice);
        }
        CopyHeader(invoice, existing);
        var inserted = SyncItems(invoice, existing);
        await _context.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
        foreach (var (incoming, stored) in inserted)
        {
            incoming.Id = stored.Id;
            incoming.InvoiceId = stored.InvoiceId;
        }
    }

    public override async Task DeleteAsync(int id)
    {
        var isUsedAsInvoiceSource =
            await _context.Invoices.AnyAsync(invoice =>
                invoice.SourceDocumentId == id &&
                (invoice.SourceDocumentType == DocumentSourceType.ProformaInvoice ||
                 invoice.SourceDocumentType == DocumentSourceType.CommercialInvoice)) ||
            await _context.PackingLists.AnyAsync(packingList =>
                packingList.SourceDocumentId == id &&
                (packingList.SourceDocumentType == DocumentSourceType.ProformaInvoice ||
                 packingList.SourceDocumentType == DocumentSourceType.CommercialInvoice)) ||
            await _context.Contracts.AnyAsync(contract =>
                contract.SourceDocumentId == id &&
                (contract.SourceDocumentType == DocumentSourceType.ProformaInvoice ||
                 contract.SourceDocumentType == DocumentSourceType.CommercialInvoice));

        if (isUsedAsInvoiceSource)
            throw new InvalidOperationException("This invoice has downstream sales documents and cannot be deleted.");

        await base.DeleteAsync(id);
    }

    private IQueryable<Invoice> Query()
        => _dbSet.AsNoTracking().Include(i => i.Customer).Include(i => i.User).Include(i => i.Items);

    private List<(InvoiceItem Incoming, InvoiceItem Stored)> SyncItems(Invoice source, Invoice target)
    {
        var inserted = new List<(InvoiceItem Incoming, InvoiceItem Stored)>();
        var incoming = source.Items.ToList();
        var incomingIds = incoming.Where(i => i.Id > 0).Select(i => i.Id).ToHashSet();

        foreach (var old in target.Items.Where(i => !incomingIds.Contains(i.Id)).ToList())
            _context.InvoiceItems.Remove(old);

        foreach (var item in incoming)
        {
            var tracked = item.Id > 0 ? target.Items.FirstOrDefault(i => i.Id == item.Id) : null;
            if (tracked is null)
            {
                var stored = CloneItem(item);
                target.Items.Add(stored);
                inserted.Add((item, stored));
                continue;
            }
            CopyItem(item, tracked);
            tracked.LastModifiedAt = DateTime.Now;
        }
        return inserted;
    }

    private static void CopyHeader(Invoice source, Invoice target)
    {
        target.Type = source.Type;
        target.InvoiceNumber = source.InvoiceNumber;
        target.InvoiceDate = source.InvoiceDate;
        target.DueDate = source.DueDate;
        target.CustomerId = source.CustomerId;
        target.UserId = source.UserId;
        target.Currency = source.Currency;
        target.ExchangeRate = source.ExchangeRate;
        target.DeliveryTerm = source.DeliveryTerm;
        target.PaymentTerm = source.PaymentTerm;
        target.BankInformation = source.BankInformation;
        target.Remarks = source.Remarks;
        target.CustomerPoNumber = source.CustomerPoNumber;
        target.CustomerPoDate = source.CustomerPoDate;
        target.CustomerNameSnapshot = source.CustomerNameSnapshot;
        target.CustomerAddressSnapshot = source.CustomerAddressSnapshot;
        target.CustomerContactSnapshot = source.CustomerContactSnapshot;
        target.SalesContactNameSnapshot = source.SalesContactNameSnapshot;
        target.SalesContactPhoneSnapshot = source.SalesContactPhoneSnapshot;
        target.SalesContactEmailSnapshot = source.SalesContactEmailSnapshot;
        target.SourceDocumentType = source.SourceDocumentType;
        target.SourceDocumentId = source.SourceDocumentId;
        target.SourceDocumentNumber = source.SourceDocumentNumber;
        target.LastModifiedBy = source.LastModifiedBy;
        target.LastModifiedAt = DateTime.Now;
    }

    private static InvoiceItem CloneItem(InvoiceItem source)
        => new()
        {
            SortOrder = source.SortOrder,
            SourceArticleId = source.SourceArticleId,
            ArticleName = source.ArticleName,
            Description = source.Description,
            Specification = source.Specification,
            Quantity = source.Quantity,
            Unit = source.Unit,
            UnitPrice = source.UnitPrice,
            DiscountPercent = source.DiscountPercent,
            Currency = source.Currency,
            ExchangeRateSnapshot = source.ExchangeRateSnapshot,
            CreatedBy = source.CreatedBy,
            CreatedAt = source.CreatedAt ?? DateTime.Now,
            LastModifiedBy = source.LastModifiedBy,
            LastModifiedAt = DateTime.Now
        };

    private static void CopyItem(InvoiceItem source, InvoiceItem target)
    {
        target.SortOrder = source.SortOrder;
        target.SourceArticleId = source.SourceArticleId;
        target.ArticleName = source.ArticleName;
        target.Description = source.Description;
        target.Specification = source.Specification;
        target.Quantity = source.Quantity;
        target.Unit = source.Unit;
        target.UnitPrice = source.UnitPrice;
        target.DiscountPercent = source.DiscountPercent;
        target.Currency = source.Currency;
        target.ExchangeRateSnapshot = source.ExchangeRateSnapshot;
        target.LastModifiedBy = source.LastModifiedBy;
    }
}
