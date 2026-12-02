using MiniERP.ApplicationLayer.PackingLists;
using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public sealed class PackingListWorkflow : IPackingListWorkflow
{
    private readonly IPackingListService _lists;
    private readonly ICustomerService _customers;
    private readonly IUserService _users;
    private readonly IArticleService _articles;
    private readonly ISalesDocumentCopyService _copies;
    private readonly IQuotationService _quotations;
    private readonly IInvoiceService _invoices;
    private readonly IContractService _contracts;
    private readonly PackingListPolicy _policy;

    public PackingListWorkflow(IPackingListService lists, ICustomerService customers, IUserService users,
        IArticleService articles, ISalesDocumentCopyService copies, IQuotationService quotations,
        IInvoiceService invoices, IContractService contracts, PackingListPolicy policy)
    {
        _lists = lists; _customers = customers; _users = users; _articles = articles;
        _copies = copies; _quotations = quotations; _invoices = invoices; _contracts = contracts; _policy = policy;
    }

    public Task<PackingListDetailDto> CreateAsync(PackingListRequest request) => WriteAsync(null, request);
    public Task<PackingListDetailDto> UpdateAsync(int id, PackingListRequest request) => WriteAsync(id, request);

    private async Task<PackingListDetailDto> WriteAsync(int? id, PackingListRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Items);
        ArgumentNullException.ThrowIfNull(request.Packages);
        var old = id is null ? null : await RequireListAsync(id.Value);
        var packing = old is null ? PackingListRules.CreateDraft(DateTime.Now, _policy) : PackingListRules.Clone(old);
        var customer = await RequireCustomerAsync(request.CustomerId);
        var user = await RequireUserAsync(request.UserId);
        var contact = ResolveContact(customer, request.ContactId);
        packing.PackingListNumber = request.Number?.Trim() ?? packing.PackingListNumber;
        packing.PackingDate = request.Date ?? packing.PackingDate;
        packing.DeliveryTerm = old is null ? request.DeliveryTerm ?? packing.DeliveryTerm : request.DeliveryTerm;
        packing.Remarks = request.Remarks;
        packing.CustomerPoNumber = request.CustomerPoNumber;
        packing.CustomerPoDate = request.CustomerPoDate;
        var items = new List<PackingListItem>();
        var packages = new List<PackingPackage>();
        var seen = new HashSet<int>();
        foreach (var input in request.Items)
        {
            ArgumentNullException.ThrowIfNull(input);
            PackingListItem line;
            if (input.ItemId is int itemId)
            {
                if (itemId <= 0 || !seen.Add(itemId)) throw new InvalidOperationException("Invalid or duplicate goods ID.");
                var previous = old?.Items.FirstOrDefault(x => x.Id == itemId)
                    ?? throw new InvalidOperationException("Goods item does not belong to this packing list.");
                if (input.ArticleId is not null && input.ArticleId != previous.SourceArticleId)
                    throw new InvalidOperationException("Use a new goods line to change the source article.");
                line = PackingListRules.CloneItem(previous, items.Count);
            }
            else if (input.ArticleId is int articleId)
            {
                var article = await _articles.GetArticleByIdAsync(articleId)
                    ?? throw new InvalidOperationException($"Article {articleId} was not found.");
                line = PackingListRules.CreateItemSnapshot(article);
            }
            else line = new PackingListItem();
            line.ArticleName = input.ArticleName ?? line.ArticleName;
            line.Description = input.Description ?? line.Description;
            line.Specification = input.Specification ?? line.Specification;
            line.Unit = input.Unit ?? line.Unit;
            line.Quantity = input.Quantity;
            line.SortOrder = items.Count;
            items.Add(line);
        }
        seen.Clear();
        foreach (var input in request.Packages)
        {
            ArgumentNullException.ThrowIfNull(input);
            PackingPackage package;
            if (input.PackageId is int packageId)
            {
                if (packageId <= 0 || !seen.Add(packageId)) throw new InvalidOperationException("Invalid or duplicate package ID.");
                var previous = old?.Packages.FirstOrDefault(x => x.Id == packageId)
                    ?? throw new InvalidOperationException("Package does not belong to this packing list.");
                package = PackingListRules.ClonePackage(previous, packages.Count);
            }
            else package = new PackingPackage();
            package.CartonNumber = input.CartonNumber;
            package.PackageCount = input.PackageCount;
            package.Contents = input.Contents;
            package.LengthCm = input.LengthCm; package.WidthCm = input.WidthCm; package.HeightCm = input.HeightCm;
            package.NetWeightKg = input.NetWeightKg; package.GrossWeightKg = input.GrossWeightKg;
            package.SortOrder = packages.Count;
            packages.Add(package);
        }
        if (!PackingListRules.TryPrepare(packing, false, false, customer, user, contact,
            packing.PackingDate, packing.CustomerPoDate, items, packages, out var error, out _, out _))
            throw new InvalidOperationException(error);
        ThrowOnError(await SavePreparedAsync(packing, old is null, contact?.Id));
        return Detail(packing);
    }

    public async Task<PackingListDetailDto> ConvertAsync(DocumentSourceType sourceType, int sourceId)
    {
        await ValidateSourceIdentityAsync(sourceType, sourceId);
        var packing = sourceType switch
        {
            DocumentSourceType.Quotation => await _copies.CreatePackingListFromQuotationAsync(sourceId),
            DocumentSourceType.ProformaInvoice or DocumentSourceType.CommercialInvoice => await _copies.CreatePackingListFromInvoiceAsync(sourceId),
            DocumentSourceType.Contract => await _copies.CreatePackingListFromContractAsync(sourceId),
            _ => throw new InvalidOperationException("Unsupported packing list source type.")
        };
        PackingListRules.ApplyDraftDefaults(packing, _policy);
        ThrowOnError(await SavePreparedAsync(packing, true));
        return Detail(packing);
    }

    public async Task<string?> SavePreparedAsync(PackingList packing, bool isNew, int? contactId = null)
    {
        ArgumentNullException.ThrowIfNull(packing);
        _policy.Validate();
        if (isNew ? packing.Id != 0 : packing.Id <= 0) return "Packing list identity does not match the requested operation.";
        var old = isNew ? null : await RequireListAsync(packing.Id);
        var customer = await RequireCustomerAsync(packing.CustomerId);
        await RequireUserAsync(packing.UserId);
        ResolveContact(customer, contactId);
        if (!customer.IsActive && (old is null || old.CustomerId != customer.Id)) return "Customer is inactive.";
        if (string.IsNullOrWhiteSpace(packing.PackingListNumber)) return "Packing List number is required.";
        if (packing.PackingDate == default) return "Packing date is required.";
        if (old is not null && (old.SourceDocumentType != packing.SourceDocumentType ||
            old.SourceDocumentId != packing.SourceDocumentId || old.SourceDocumentNumber != packing.SourceDocumentNumber))
            return "Existing packing list source provenance cannot be changed.";
        if (isNew)
        {
            if (packing.SourceDocumentType == DocumentSourceType.None)
            {
                if (packing.SourceDocumentId is not null || !string.IsNullOrWhiteSpace(packing.SourceDocumentNumber))
                    return "Manual packing list cannot carry source provenance.";
            }
            else await ValidateSourceIdentityAsync(packing.SourceDocumentType, packing.SourceDocumentId
                ?? throw new InvalidOperationException("Source document ID is required."));
        }
        var seen = new HashSet<int>();
        foreach (var item in packing.Items)
        {
            if (!PackingListRules.TryValidateItem(item, out var error)) return error;
            if (item.Id < 0 || item.Id > 0 && (!seen.Add(item.Id) || old?.Items.Any(i => i.Id == item.Id) != true))
                return "Goods identity is invalid or belongs to another packing list.";
        }
        seen.Clear();
        foreach (var package in packing.Packages)
        {
            if (!PackingListRules.TryValidatePackage(package, out var error)) return error;
            if (package.Id < 0 || package.Id > 0 && (!seen.Add(package.Id) || old?.Packages.Any(p => p.Id == package.Id) != true))
                return "Package identity is invalid or belongs to another packing list.";
        }
        try { _ = packing.TotalCartons; _ = packing.TotalQuantity; _ = packing.TotalCbm; _ = packing.TotalNetWeight; _ = packing.TotalGrossWeight; }
        catch (OverflowException) { return "Packing list totals exceed the supported range."; }

        packing.PackingListNumber = packing.PackingListNumber.Trim();
        var same = await _lists.GetPackingListByNumberAsync(packing.PackingListNumber);
        if (same is not null && (isNew || same.Id != packing.Id)) return "Packing List number already exists.";
        if (isNew) await _lists.CreatePackingListAsync(packing);
        else await _lists.UpdatePackingListAsync(packing);
        return null;
    }

    private async Task ValidateSourceIdentityAsync(DocumentSourceType type, int id)
    {
        switch (type)
        {
            case DocumentSourceType.Quotation:
                if (await _quotations.GetQuotationByIdAsync(id) is null) throw new InvalidOperationException("Source quotation was not found.");
                break;
            case DocumentSourceType.Contract:
                if (await _contracts.GetContractByIdAsync(id) is null) throw new InvalidOperationException("Source contract was not found.");
                break;
            case DocumentSourceType.ProformaInvoice:
            case DocumentSourceType.CommercialInvoice:
                var invoice = await _invoices.GetInvoiceByIdAsync(id) ?? throw new InvalidOperationException("Source invoice was not found.");
                if ((invoice.Type == InvoiceType.Proforma) != (type == DocumentSourceType.ProformaInvoice))
                    throw new InvalidOperationException("Invoice source type does not match.");
                break;
            default: throw new InvalidOperationException("Unsupported packing list source type.");
        }
    }
    public async Task DeleteAsync(int id) { await RequireListAsync(id); await _lists.DeletePackingListAsync(id); }
    public async Task<PackingListDetailDto?> GetDetailAsync(int id)
    {
        var list = await _lists.GetPackingListByIdAsync(id);
        return list is null ? null : Detail(list);
    }
    public async Task<IReadOnlyList<PackingListSummaryDto>> GetHistoryAsync(int customerId)
    {
        await RequireCustomerAsync(customerId);
        return (await _lists.GetPackingListsByCustomerIdAsync(customerId)).OrderByDescending(p => p.PackingDate)
            .ThenByDescending(p => p.Id).Select(Summary).ToList();
    }
    private async Task<PackingList> RequireListAsync(int id)
        => await _lists.GetPackingListByIdAsync(id) ?? throw new InvalidOperationException($"Packing list {id} was not found.");
    private async Task<Customer> RequireCustomerAsync(int id)
        => await _customers.GetCustomerByIdAsync(id) ?? throw new InvalidOperationException($"Customer {id} was not found.");
    private async Task<User> RequireUserAsync(int id)
        => (await _users.GetAllUsersAsync()).FirstOrDefault(u => u.Id == id) ?? throw new InvalidOperationException($"User {id} was not found.");
    private static CustomerContact? ResolveContact(Customer customer, int? id)
        => id is null ? null : customer.Contacts.FirstOrDefault(c => c.Id == id.Value)
            ?? throw new InvalidOperationException("Contact does not belong to the selected customer.");
    private static void ThrowOnError(string? error) { if (error is not null) throw new InvalidOperationException(error); }
    private static PackingListSummaryDto Summary(PackingList p)
        => new(p.Id, p.PackingListNumber, p.CustomerId, p.CustomerNameSnapshot, p.PackingDate,
            p.TotalQuantity, p.TotalCartons, p.TotalNetWeight, p.TotalGrossWeight, p.TotalCbm,
            p.SourceDocumentType, p.SourceDocumentId, p.SourceDocumentNumber);
    private static PackingListDetailDto Detail(PackingList p)
        => new(Summary(p), p.UserId, p.CustomerAddressSnapshot, p.CustomerContactSnapshot, p.SalesContactNameSnapshot,
            p.SalesContactPhoneSnapshot, p.SalesContactEmailSnapshot, p.DeliveryTerm, p.Remarks, p.CustomerPoNumber, p.CustomerPoDate,
            p.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => new PackingGoodsDto(i.Id,
                i.SourceArticleId, i.ArticleName, i.Description, i.Specification, i.Quantity, i.Unit)).ToList(),
            p.Packages.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => new PackingPackageDto(i.Id, i.CartonNumber,
                i.PackageCount, i.Contents, i.LengthCm, i.WidthCm, i.HeightCm, i.NetWeightKg, i.GrossWeightKg, i.Cbm,
                PackingAmounts.Total(i.Cbm, Math.Max(1, i.PackageCount)), PackingAmounts.Total(i.NetWeightKg, Math.Max(1, i.PackageCount)),
                PackingAmounts.Total(i.GrossWeightKg, Math.Max(1, i.PackageCount)))).ToList());
}
