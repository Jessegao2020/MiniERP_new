using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.PackingLists;
using MiniERP.ApplicationLayer.Quotations;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.ApplicationLayer.Contracts;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;

var directory = Path.Combine(Path.GetTempPath(), "minierp-packing-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    var services = new ServiceCollection();
    services.AddInfrastructure(Connection("erp.db"), Connection("catalog.db"));
    services.AddApplication();
    services.AddSingleton(new QuotationPolicy { CnyPerUsd = 7m });
    services.AddSingleton(new InvoicePolicy { CnyPerUsd = 7m });
    services.AddSingleton(new ContractPolicy { CnyPerUsd = 7m });
    var policy = new PackingListPolicy { NumberPrefix = "PK", DeliveryTerm = "EXW" };
    services.AddSingleton(policy);
    using var provider = services.BuildServiceProvider();

    int customerId, contactId, foreignContactId, inactiveId, userId, articleId;
    using (var scope = provider.CreateScope())
    {
        var erp = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await erp.Database.EnsureCreatedAsync();
        await catalog.Database.EnsureCreatedAsync();
        var customer = new Customer { Name = "Test customer", Country = "DE" };
        var contact = new CustomerContact { Name = "Alice", Title = "Ms." };
        customer.Contacts.Add(contact);
        var other = new Customer { Name = "Other customer" };
        var foreign = new CustomerContact { Name = "Bob" };
        other.Contacts.Add(foreign);
        var inactive = new Customer { Name = "Inactive customer", IsActive = false };
        var user = new User { Name = "Test sales", Code = 3 };
        erp.Customers.AddRange(customer, other, inactive);
        erp.Users.Add(user);
        await erp.SaveChangesAsync();
        var article = new Article { Name = "RK3568", Name_EN = "Board", Description_EN = "Test board", Price = 700m };
        catalog.Articles.Add(article);
        await catalog.SaveChangesAsync();
        customerId = customer.Id; contactId = contact.Id; foreignContactId = foreign.Id;
        inactiveId = inactive.Id; userId = user.Id; articleId = article.Id;
    }

    var date = new DateTime(2026, 1, 2, 12, 34, 56, 789);
    Check(PackingListRules.NewNumber(date, new PackingListPolicy()) == "PL-20260102-123456789", "legacy number format");
    Check(PackingListRules.NewNumber(date, policy) == "PK-20260102-123456789", "configurable number prefix");
    Check(PackingAmounts.Cbm(45m, 32m, 40m) == 0.0576m, "centimeters to cubic meters");
    Check(PackingAmounts.Cbm(1m, 1m, 50m) == 0.0001m &&
        PackingAmounts.Total(PackingAmounts.Cbm(1m, 1m, 50m), 3) == 0.0003m, "round per carton before multiplication");

    var goods = new PackingGoodsRequest[] { new(articleId, 20m), new(null, 5m, ArticleName: "Cable", Unit: "pcs") };
    var cartons = new PackingPackageRequest[]
    {
        new("1-3", 3, "Boards", 45m, 32m, 40m, 4m, 5m),
        new("4-5", 2, "Cables", 30m, 25m, 24m, 2m, 2.5m)
    };
    var request = new PackingListRequest(customerId, userId, goods, cartons, ContactId: contactId, Date: date,
        CustomerPoNumber: "PO-01", CustomerPoDate: date.AddDays(-1), Remarks: "Handle with care");
    var created = await With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request));
    var id = created.Summary.Id;
    var g1 = created.Items[0].Id; var g2 = created.Items[1].Id;
    var p1 = created.Packages[0].Id; var p2 = created.Packages[1].Id;
    Check(id > 0 && g1 > 0 && g2 > 0 && g1 != g2 && p1 > 0 && p2 > 0 && p1 != p2, "real SQLite identities for both collections");
    Check(created.Summary.Number.StartsWith("PK-") && created.DeliveryTerm == "EXW" && created.Summary.Date == date, "company defaults");
    Check(created.Items[0].Name == "Board" && created.Items[0].Description == "Test board" && created.Items[1].Unit == "PCS", "catalog and manual goods");
    Check(created.CustomerContact == "Ms. Alice" && created.CustomerPoNumber == "PO-01" && created.Remarks == request.Remarks, "header snapshots and PO");
    Check(created.Summary.TotalQuantity == 25m && created.Summary.TotalCartons == 5 &&
        created.Summary.TotalNetWeight == 16m && created.Summary.TotalGrossWeight == 20m &&
        created.Summary.TotalCbm == 0.2088m, "goods, carton, weight and volume totals");
    var loaded = await With<IPackingListWorkflow, PackingListDetailDto?>(w => w.GetDetailAsync(id));
    Check(loaded is not null && loaded.Summary.TotalCbm == 0.2088m && loaded.Packages[0].Id == p1, "fresh SQLite scope");

    await Reject("missing customer", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { CustomerId = int.MaxValue })), "Customer");
    await Reject("missing user", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { UserId = int.MaxValue })), "User");
    await Reject("foreign contact", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { ContactId = foreignContactId })), "Contact");
    await Reject("inactive customer", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { CustomerId = inactiveId, ContactId = null })), "inactive");
    await Reject("missing article", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { Items = new[] { new PackingGoodsRequest(int.MaxValue, 1m) } })), "Article");
    await Reject("invalid quantity", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { Items = new[] { goods[0] with { Quantity = 0m } } })), "Quantity");
    await Reject("invalid carton count", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { Packages = new[] { cartons[0] with { PackageCount = 0 } } })), "count");
    await Reject("negative dimensions", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { Packages = new[] { cartons[0] with { LengthCm = -1m } } })), "negative");
    await Reject("duplicate number", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with { Number = created.Summary.Number })), "already exists");
    Check((await With<IPackingListWorkflow, IReadOnlyList<PackingListSummaryDto>>(w => w.GetHistoryAsync(customerId))).Count == 1, "rejections do not persist records");

    var quote = await With<IQuotationWorkflow, QuotationDetailDto>(w => w.CreateAsync(new CreateQuotationRequest(customerId, userId,
        new[] { new QuotationItemRequest(articleId, 12m) }, ContactId: contactId, QuotationNumber: "TEST-QUOTE")));
    var pi = await With<IInvoiceWorkflow, InvoiceDetailDto>(w => w.CreateAsync(new InvoiceRequest(InvoiceType.Proforma, customerId, userId,
        new[] { new InvoiceItemRequest(articleId, 12m) }, ContactId: contactId, Number: "TEST-PI", CustomerPoNumber: "SOURCE-PO")));
    var invoice = await With<IInvoiceWorkflow, InvoiceDetailDto>(w => w.CreateAsync(new InvoiceRequest(InvoiceType.Commercial, customerId, userId,
        new[] { new InvoiceItemRequest(articleId, 12m) }, Number: "TEST-INV")));
    var contract = await With<IContractWorkflow, ContractDetailDto>(w => w.CreateAsync(new ContractRequest(customerId, userId,
        new[] { new ContractItemRequest(articleId, 12m) }, Number: "TEST-CON")));
    using (var scope = provider.CreateScope())
    {
        var erp = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        (await erp.Customers.SingleAsync(c => c.Id == customerId)).Name = "Renamed customer";
        (await catalog.Articles.SingleAsync(a => a.Id == articleId)).Name_EN = "Renamed board";
        await erp.SaveChangesAsync(); await catalog.SaveChangesAsync();
    }

    var update = request with
    {
        Number = created.Summary.Number, ContactId = null, DeliveryTerm = created.DeliveryTerm,
        Items = new[] { goods[0] with { ItemId = g1, Quantity = 30m }, new PackingGoodsRequest(articleId, 2m) },
        Packages = new[] { cartons[0] with { PackageId = p1, PackageCount = 4 }, new PackingPackageRequest("5", 1, "Other", 10m, 10m, 10m, 1m, 2m) }
    };
    var updated = await With<IPackingListWorkflow, PackingListDetailDto>(w => w.UpdateAsync(id, update));
    var newGoodsId = updated.Items[1].Id;
    var newPackageId = updated.Packages[1].Id;
    Check(updated.Items[0].Id == g1 && newGoodsId > 0 && newGoodsId != g1 && newGoodsId != g2 &&
        updated.Packages[0].Id == p1 && newPackageId > 0 && newPackageId != p1 && newPackageId != p2, "new and retained IDs for both collections");
    Check(updated.Summary.TotalQuantity == 32m && updated.Summary.TotalCartons == 5 &&
        updated.Summary.TotalNetWeight == 17m && updated.Summary.TotalGrossWeight == 22m &&
        updated.Summary.TotalCbm == 0.2314m, "updated totals");
    Check(updated.Summary.CustomerName == "Test customer" && updated.Items[0].Name == "Board" &&
        updated.Items[1].Name == "Renamed board" && updated.CustomerContact == "Ms. Alice", "historical snapshots and current catalog");
    var repeat = update with
    {
        Items = new[] { update.Items[0], update.Items[1] with { ItemId = newGoodsId } },
        Packages = new[] { update.Packages[0], update.Packages[1] with { PackageId = newPackageId } }
    };
    var repeated = await With<IPackingListWorkflow, PackingListDetailDto>(w => w.UpdateAsync(id, repeat));
    Check(repeated.Items.Select(x => x.Id).SequenceEqual(new[] { g1, newGoodsId }) &&
        repeated.Packages.Select(x => x.Id).SequenceEqual(new[] { p1, newPackageId }), "repeated save retains identities");
    using (var scope = provider.CreateScope())
    {
        var erp = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Check(await erp.PackingListItems.CountAsync(x => x.PackingListId == id) == 2 &&
            await erp.PackingPackages.CountAsync(x => x.PackingListId == id) == 2, "no duplicate rows after repeated save");
    }

    var converted = new List<PackingListDetailDto>();
    foreach (var (type, sourceId, sourceNumber) in new[]
    {
        (DocumentSourceType.Quotation, quote.Summary.Id, quote.Summary.Number),
        (DocumentSourceType.ProformaInvoice, pi.Summary.Id, pi.Summary.Number),
        (DocumentSourceType.CommercialInvoice, invoice.Summary.Id, invoice.Summary.Number),
        (DocumentSourceType.Contract, contract.Summary.Id, contract.Summary.Number)
    })
    {
        var result = await With<IPackingListWorkflow, PackingListDetailDto>(w => w.ConvertAsync(type, sourceId));
        Check(result.Summary.SourceType == type && result.Summary.SourceId == sourceId &&
            result.Summary.SourceNumber == sourceNumber && result.Summary.Number.StartsWith("PK-") &&
            result.Summary.CustomerName == "Test customer" && result.Items[0].Name == "Board" &&
            result.Items[0].Quantity == 12m && result.Packages.Count == 0, "conversion preserves source snapshots: " + type);
        converted.Add(result);
    }
    Check(converted[1].CustomerPoNumber == "SOURCE-PO", "invoice PO retained");
    await Reject("incorrect source type", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.ConvertAsync(DocumentSourceType.CommercialInvoice, pi.Summary.Id)), "source type");
    await Reject("foreign goods ID", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.UpdateAsync(id,
        repeat with { Items = new[] { repeat.Items[0] with { ItemId = converted[0].Items[0].Id } } })), "belong");
    await Reject("duplicate package ID", () => With<IPackingListWorkflow, PackingListDetailDto>(w => w.UpdateAsync(id,
        repeat with { Packages = new[] { repeat.Packages[0], repeat.Packages[0] } })), "duplicate");

    using (var scope = provider.CreateScope())
    {
        var workflow = scope.ServiceProvider.GetRequiredService<IPackingListWorkflow>();
        var crud = scope.ServiceProvider.GetRequiredService<IPackingListService>();
        var entity = (await crud.GetPackingListByIdAsync(id))!;
        entity.SourceDocumentType = DocumentSourceType.Quotation;
        entity.SourceDocumentId = quote.Summary.Id;
        Check((await workflow.SavePreparedAsync(entity, false))?.Contains("provenance") == true, "prepared path cannot change existing provenance");
    }

    var header = await With<IPackingListWorkflow, PackingListDetailDto>(w => w.CreateAsync(request with
    { Number = "EMPTY-PL", Items = Array.Empty<PackingGoodsRequest>(), Packages = Array.Empty<PackingPackageRequest>() }));
    Check(header.Items.Count == 0 && header.Packages.Count == 0, "header-only draft allowed");
    var draft = PackingListRules.CreateDraft(date, policy);
    var sampleCustomer = new Customer { Id = customerId, Name = "Test" };
    var sampleUser = new User { Id = userId, Name = "Test" };
    Check(!PackingListRules.TryPrepare(draft, true, true, sampleCustomer, sampleUser, null, date, null,
        Array.Empty<PackingListItem>(), Array.Empty<PackingPackage>(), out var missingGoods, out _, out _) &&
        missingGoods.Contains("item"), "export requires goods");
    Check(!PackingListRules.TryPrepare(draft, true, true, sampleCustomer, sampleUser, null, date, null,
        new[] { new PackingListItem { ArticleName = "Test", Quantity = 1m } }, Array.Empty<PackingPackage>(),
        out var missingPackages, out _, out _) && missingPackages.Contains("package"), "export requires packages");

    await Reject("quotation downstream guard", () => With<IQuotationWorkflow, bool>(async w => { await w.DeleteAsync(quote.Summary.Id); return true; }), "downstream");
    await Reject("invoice downstream guard", () => With<IInvoiceWorkflow, bool>(async w => { await w.DeleteAsync(pi.Summary.Id); return true; }), "downstream");
    await Reject("contract downstream guard", () => With<IContractWorkflow, bool>(async w => { await w.DeleteAsync(contract.Summary.Id); return true; }), "downstream");
    foreach (var listId in converted.Select(x => x.Summary.Id).Concat(new[] { id, header.Summary.Id }))
        await With<IPackingListWorkflow, bool>(async w => { await w.DeleteAsync(listId); return true; });
    Check((await With<IPackingListWorkflow, IReadOnlyList<PackingListSummaryDto>>(w => w.GetHistoryAsync(customerId))).Count == 0, "delete packing lists");

    Console.WriteLine("PASS: Packing List SQLite integration");

    string Connection(string name) => new SqliteConnectionStringBuilder
    { DataSource = Path.Combine(directory, name), ForeignKeys = true, Pooling = false }.ToString();

    async Task<TResult> With<TService, TResult>(Func<TService, Task<TResult>> action) where TService : notnull
    {
        using var scope = provider.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }
}
finally { Directory.Delete(directory, recursive: true); }

static void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}
static async Task Reject(string label, Func<Task> action, string expected)
{
    try { await action(); }
    catch (InvalidOperationException ex) when (ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase))
    { Console.WriteLine("PASS: " + label); return; }
    throw new InvalidOperationException("FAIL: expected rejection for " + label);
}
