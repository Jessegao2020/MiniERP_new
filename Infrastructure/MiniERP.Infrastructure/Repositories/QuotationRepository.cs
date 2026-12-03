using Microsoft.EntityFrameworkCore;
using MiniERP.ApplicationLayer.Interfaces;
using MiniERP.Domain;
using MiniERP.Infrastructure.Data;

namespace MiniERP.Infrastructure.Repositories
{
    public class QuotationRepository : Repository<Quotation>, IQuotationRepository
    {
        public QuotationRepository(ApplicationDbContext context) : base(context) { }

        public override async Task<IEnumerable<Quotation>> GetAllAsync()
            => await _dbSet.AsNoTracking().Include(q => q.Customer).Include(q => q.User).Include(q => q.Items)
                .OrderByDescending(q => q.QuotationDate).ThenByDescending(q => q.Id).ToListAsync();

        public override async Task<Quotation?> GetByIdAsync(int id)
            => await _dbSet.AsNoTracking().Include(q => q.Customer).Include(q => q.User).Include(q => q.Items)
                .FirstOrDefaultAsync(q => q.Id == id);

        public async Task<Quotation?> GetByNumberAsync(string quotationNumber)
            => await _dbSet.AsNoTracking().Include(q => q.Customer).Include(q => q.User).Include(q => q.Items)
                .FirstOrDefaultAsync(q => q.QuotationNumber == quotationNumber);

        public async Task<IReadOnlyList<string>> GetNumbersByPrefixAsync(string prefix)
            => await _dbSet.AsNoTracking()
                .Where(q => q.QuotationNumber.StartsWith(prefix))
                .Select(q => q.QuotationNumber)
                .ToListAsync();

        public async Task<IEnumerable<Quotation>> GetByCustomerIdAsync(int customerId)
            => await _dbSet.AsNoTracking().Include(q => q.Customer).Include(q => q.User).Include(q => q.Items)
                .Where(q => q.CustomerId == customerId).OrderByDescending(q => q.QuotationDate).ToListAsync();

        public override async Task UpdateAsync(Quotation quotation)
        {
            var existing = await _dbSet.Include(item => item.Items).FirstOrDefaultAsync(item => item.Id == quotation.Id)
                ?? throw new InvalidOperationException($"Quotation {quotation.Id} no longer exists.");

            if (existing.Currency != quotation.Currency &&
                await new DocumentCurrencyGuard(_context).HasDownstreamAsync(DocumentSourceType.Quotation, quotation.Id))
                throw new InvalidOperationException("Cannot change currency: this quotation has downstream sales documents.");

            await new CompanySnapshotStore(_context).PreserveOnUpdateAsync(existing, quotation);
            existing.QuotationNumber = quotation.QuotationNumber;
            existing.CustomerId = quotation.CustomerId;
            existing.UserId = quotation.UserId;
            existing.DeliveryTerm = quotation.DeliveryTerm;
            existing.LeadTime = quotation.LeadTime;
            existing.PaymentTerm = quotation.PaymentTerm;
            existing.Remarks = quotation.Remarks;
            existing.QuotationDate = quotation.QuotationDate;
            existing.ValidUntil = quotation.ValidUntil;
            existing.Currency = quotation.Currency;
            existing.ExchangeRate = quotation.ExchangeRate;
            existing.CustomerNameSnapshot = quotation.CustomerNameSnapshot;
            existing.CustomerAddressSnapshot = quotation.CustomerAddressSnapshot;
            existing.CustomerContactSnapshot = quotation.CustomerContactSnapshot;
            existing.SalesContactNameSnapshot = quotation.SalesContactNameSnapshot;
            existing.SalesContactPhoneSnapshot = quotation.SalesContactPhoneSnapshot;
            existing.SalesContactEmailSnapshot = quotation.SalesContactEmailSnapshot;
            existing.LastModifiedBy = quotation.LastModifiedBy;
            existing.LastModifiedAt = DateTime.Now;

            var incomingItems = quotation.Items.ToList();
            var incomingIds = incomingItems.Where(item => item.Id > 0).Select(item => item.Id).ToHashSet();
            foreach (var oldItem in existing.Items.Where(item => !incomingIds.Contains(item.Id)).ToList())
                _context.QuotationItems.Remove(oldItem);

            var inserted = new List<(QuotationItem Incoming, QuotationItem Stored)>();
            foreach (var incoming in incomingItems)
            {
                var tracked = incoming.Id > 0 ? existing.Items.FirstOrDefault(item => item.Id == incoming.Id) : null;
                if (tracked is not null)
                {
                    CopyItem(incoming, tracked);
                    tracked.LastModifiedAt = DateTime.Now;
                    continue;
                }

                var newItem = new QuotationItem
                {
                    SortOrder = incoming.SortOrder,
                    SourceArticleId = incoming.SourceArticleId,
                    ArticleName = incoming.ArticleName,
                    Description = incoming.Description,
                    Specification = incoming.Specification,
                    Quantity = incoming.Quantity,
                    Unit = incoming.Unit,
                    UnitPrice = incoming.UnitPrice,
                    DiscountPercent = incoming.DiscountPercent,
                    Currency = incoming.Currency,
                    ExchangeRateSnapshot = incoming.ExchangeRateSnapshot,
                    CreatedBy = incoming.CreatedBy,
                    CreatedAt = incoming.CreatedAt ?? DateTime.Now,
                    LastModifiedBy = incoming.LastModifiedBy,
                    LastModifiedAt = DateTime.Now
                };
                existing.Items.Add(newItem);
                inserted.Add((incoming, newItem));
            }

            await _context.SaveChangesAsync();
            foreach (var (incoming, stored) in inserted)
            {
                incoming.Id = stored.Id;
                incoming.QuotationId = stored.QuotationId;
            }
        }

        public override async Task DeleteAsync(int id)
        {
            var hasDownstreamDocuments =
                await _context.Invoices.AnyAsync(invoice => invoice.SourceDocumentType == DocumentSourceType.Quotation && invoice.SourceDocumentId == id) ||
                await _context.PackingLists.AnyAsync(packingList => packingList.SourceDocumentType == DocumentSourceType.Quotation && packingList.SourceDocumentId == id) ||
                await _context.Contracts.AnyAsync(contract => contract.SourceDocumentType == DocumentSourceType.Quotation && contract.SourceDocumentId == id);

            if (hasDownstreamDocuments)
                throw new InvalidOperationException("This quotation has downstream sales documents and cannot be deleted.");

            await base.DeleteAsync(id);
        }

        private static void CopyItem(QuotationItem source, QuotationItem target)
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
}
