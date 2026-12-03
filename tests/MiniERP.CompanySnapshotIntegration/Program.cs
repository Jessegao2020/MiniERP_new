using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Documents;
using MiniERP.Domain;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;
using MiniERP.Infrastructure.Repositories;
using SkiaSharp;

var folder = Path.Combine(Path.GetTempPath(), "minierp-snapshots-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(folder);
try
{
    string Connection(string file) => new SqliteConnectionStringBuilder
    { DataSource = Path.Combine(folder, file), Pooling = false, ForeignKeys = true }.ToString();
    var services = new ServiceCollection();
    services.AddInfrastructure(Connection("erp.db"), Connection("catalog.db"));
    services.AddApplication();
    using var provider = services.BuildServiceProvider();
    Upgrade();
    int customerId, userId;
    using (var scope = provider.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var customer = new Customer { Name = "Test customer" };
        var user = new User { Name = "Test salesperson", Code = 3 };
        db.Customers.Add(customer);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        customerId = customer.Id; userId = user.Id;
    }
    var logoA = Logo(SKColors.Blue);
    var logoB = Logo(SKColors.Red);
    var company = new CompanyProfile
    {
        Name = "Example Alpha GmbH", Tagline = "Alpha engineering",
        Street = "Alpha Street 1", City = "Berlin", PostalCode = "10115", Country = "Germany",
        LogoBase64 = logoA, ShowBankOnQuotation = true, ShowBankOnPackingList = true
    };
    company.BankAccounts.Add(Account(company.Name, "USD", "TEST-USD-A"));
    company.BankAccounts.Add(Account(company.Name, "CNY", "TEST-CNY-A"));
    await With<ICompanyProfileService>(s => s.InitializeAsync(company));

    var q = Quote("Q-A", "USD");
    await With<IQuotationService>(s => s.CreateQuotationAsync(q));
    var pi = InvoiceDoc("PI-A", InvoiceType.Proforma);
    await With<IInvoiceService>(s => s.CreateInvoiceAsync(pi));
    var invoice = InvoiceDoc("INV-A", InvoiceType.Commercial);
    await With<IInvoiceService>(s => s.CreateInvoiceAsync(invoice));
    var contract = new Contract { ContractNumber = "CON-A", CustomerId = customerId, UserId = userId,
        CustomerNameSnapshot = "Test customer", Currency = "USD", ExchangeRate = 7m };
    contract.Items.Add(new ContractItem { ArticleName = "Board", Quantity = 1m, Unit = "PCS",
        UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
    await With<IContractService>(s => s.CreateContractAsync(contract));
    var packing = new PackingList { PackingListNumber = "PL-A", CustomerId = customerId, UserId = userId,
        CustomerNameSnapshot = "Test customer", SourceDocumentType = DocumentSourceType.Quotation,
        SourceDocumentId = q.Id, SourceDocumentNumber = q.QuotationNumber };
    packing.Items.Add(new PackingListItem { ArticleName = "Board", Quantity = 1m, Unit = "PCS" });
    packing.Packages.Add(new PackingPackage { CartonNumber = "1", PackageCount = 1, LengthCm = 20m,
        WidthCm = 20m, HeightCm = 20m, NetWeightKg = 1m, GrossWeightKg = 2m });
    await With<IPackingListService>(s => s.CreatePackingListAsync(packing));

    var documents = new (DocumentSourceType Kind, int Id, Action<DocumentRenderContext, Stream> Pdf,
        Action<DocumentRenderContext, Stream> Xlsx)[]
    {
        (DocumentSourceType.Quotation, q.Id, (ctx, stream) => QuotationPdfExporter.Export(q, ctx, stream),
            (ctx, stream) => SalesDocumentXlsxExporter.ExportQuotation(q, ctx, stream)),
        (DocumentSourceType.ProformaInvoice, pi.Id, (ctx, stream) => SalesDocumentPdfExporter.ExportInvoice(pi, ctx, stream),
            (ctx, stream) => SalesDocumentXlsxExporter.ExportInvoice(pi, ctx, stream)),
        (DocumentSourceType.CommercialInvoice, invoice.Id, (ctx, stream) => SalesDocumentPdfExporter.ExportInvoice(invoice, ctx, stream),
            (ctx, stream) => SalesDocumentXlsxExporter.ExportInvoice(invoice, ctx, stream)),
        (DocumentSourceType.Contract, contract.Id, (ctx, stream) => ContractPdfExporter.Export(contract, ctx, stream),
            (ctx, stream) => ContractXlsxPdfScaleExporter.Export(contract, ctx, stream)),
        (DocumentSourceType.PackingList, packing.Id, (ctx, stream) => SalesDocumentPdfExporter.ExportPackingList(packing, ctx, stream),
            (ctx, stream) => PackingListXlsxExporter.Export(packing, ctx, stream))
    };
    var original = await Read(DocumentSourceType.Quotation, q.Id);
    Check(original.Snapshot.CompanyId == company.CompanyId && original.Snapshot.Bank?.AccountNumber == "TEST-USD-A" &&
        !original.Snapshot.LegacyReconstruction && original.LogoBase64 == logoA, "first save captures company and currency-specific bank");
    foreach (var doc in documents)
    {
        var saved = await Read(doc.Kind, doc.Id);
        Check(saved.Snapshot.Name == company.Name && saved.LogoBase64 == logoA &&
            saved.Snapshot.Currency == "USD" && saved.Snapshot.Bank?.AccountNumber == "TEST-USD-A",
            "snapshot for " + doc.Kind);
    }
    Check(await Assets() == 1, "five documents share one immutable logo asset");

    var profile = (await Get<ICompanyProfileService, CompanyProfile?>(s => s.GetAsync()))!;
    profile.Name = "Example Beta GmbH";
    profile.LogoBase64 = logoB;
    profile.BankAccounts.Clear();
    profile.BankAccounts.Add(Account(profile.Name, "USD", "TEST-USD-B"));
    profile.BankAccounts.Add(Account(profile.Name, "CNY", "TEST-CNY-B"));
    await With<ICompanyProfileService>(s => s.SaveAsync(profile));

    // Incoming clones are not authoritative. Even a deliberately missing or
    // replaced snapshot must not overwrite the persisted original.
    q.Remarks = "Updated remarks";
    q.CompanySnapshotJson = null;
    await With<IQuotationService>(s => s.UpdateQuotationAsync(q));
    Check((await Read(DocumentSourceType.Quotation, q.Id)).Snapshot == original.Snapshot,
        "ordinary edit preserves historical company and bank");

    var newer = Quote("Q-B", "USD");
    newer.CompanySnapshotJson = q.CompanySnapshotJson;
    await With<IQuotationService>(s => s.CreateQuotationAsync(newer));
    var newerSaved = await Read(DocumentSourceType.Quotation, newer.Id);
    Check(newerSaved.Snapshot.Name == profile.Name && newerSaved.LogoBase64 == logoB &&
        newerSaved.Snapshot.Bank?.AccountNumber == "TEST-USD-B", "new document captures new company even with a copied snapshot");
    Check(await Assets() == 2, "new logo creates a second asset, retaining the first");
    foreach (var doc in documents)
    {
        var saved = await Read(doc.Kind, doc.Id);
        Check(saved.Snapshot.Name == "Example Alpha GmbH" && saved.LogoBase64 == logoA &&
            saved.Snapshot.Bank?.AccountNumber == "TEST-USD-A", "deleted current account does not alter " + doc.Kind);
        var render = SavedDocumentRender.From(saved);
        CheckPdf(doc.Pdf, render.Context);
        CheckXlsx(doc.Xlsx, render.Context, "Example Alpha GmbH", "TEST-USD-A", "TEST-USD-B");
    }
    var newRender = SavedDocumentRender.From(newerSaved);
    CheckPdf((ctx, stream) => QuotationPdfExporter.Export(newer, ctx, stream), newRender.Context);
    CheckXlsx((ctx, stream) => SalesDocumentXlsxExporter.ExportQuotation(newer, ctx, stream),
        newRender.Context, "Example Beta GmbH", "TEST-USD-B", "TEST-USD-A");

    newer.Currency = "CNY";
    foreach (var line in newer.Items) line.Currency = "CNY";
    await With<IQuotationService>(s => s.UpdateQuotationAsync(newer));
    var converted = await Read(DocumentSourceType.Quotation, newer.Id);
    Check(converted.Snapshot.Name == profile.Name && converted.LogoBase64 == logoB &&
        converted.Snapshot.Currency == "CNY" && converted.Snapshot.Bank?.AccountNumber == "TEST-CNY-B",
        "explicit currency change selects only matching current default");
    var manual = SavedDocumentRender.From(await Read(DocumentSourceType.ProformaInvoice, pi.Id), "Explicit test account");
    Check(manual.Context.Bank is null && manual.Warning is not null, "explicit bank text suppresses conflicting structured footer");

    var standalone = new PackingList { PackingListNumber = "PL-STANDALONE", CustomerId = customerId, UserId = userId };
    await With<IPackingListService>(s => s.CreatePackingListAsync(standalone));
    var standaloneData = await Read(DocumentSourceType.PackingList, standalone.Id);
    Check(standaloneData.Snapshot.Currency == "" && SavedDocumentRender.From(standaloneData).Context.Bank is null,
        "standalone packing list never guesses a currency or account");

    profile = (await Get<ICompanyProfileService, CompanyProfile?>(s => s.GetAsync()))!;
    profile.ShowLogo = false; profile.ShowBankOnQuotation = false;
    await With<ICompanyProfileService>(s => s.SaveAsync(profile));
    var hidden = Quote("Q-HIDDEN", "USD");
    await With<IQuotationService>(s => s.CreateQuotationAsync(hidden));
    var hiddenRender = SavedDocumentRender.From(await Read(DocumentSourceType.Quotation, hidden.Id));
    Check(hiddenRender.Context.LogoBase64 is null && hiddenRender.Context.Bank is null,
        "disabled logo and bank do not fall back to hardcoded brand");
    Check(await Assets() == 2, "hiding logo does not delete historical assets");

    // Roll back only the new schema on a disposable fixture, not production.
    // The resulting pre-snapshot database contains genuine existing documents
    // and a company profile already changed to Beta.
    using (var scope = provider.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.GetService<IMigrator>().Migrate(DatabaseStartupMigrator.CompanyProfileMigration);
    }
    Upgrade();
    var backup = DatabaseStartupMigrator.CompanySnapshotsBackupPath(Path.Combine(folder, "erp.db"));
    Check(File.Exists(backup), "pre-snapshot database backup created");
    using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = backup, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
    {
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Quotations";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 3, "backup retains all pre-migration quotations");
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='CompanyBrandAssets'";
        Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "backup predates snapshot schema");
    }
    var legacy = new CompanyProfile { Name = "Legacy Fixed Brand", LogoBase64 = logoA };
    legacy.BankAccounts.Add(new CompanyBankAccount { Label = "Legacy", BankName = "Legacy bank",
        AccountNumber = "TEST-LEGACY", Currency = "", IsActive = false });
    await With<CompanySnapshotStore>(s => s.BackfillLegacyAsync(legacy));
    foreach (var doc in documents)
    {
        var reconstructed = await Read(doc.Kind, doc.Id);
        Check(reconstructed.Snapshot.LegacyReconstruction && reconstructed.Snapshot.Name == legacy.Name &&
            reconstructed.Snapshot.CompanyId is null && reconstructed.Snapshot.ProfileRevision is null &&
            reconstructed.Snapshot.Bank?.AccountNumber == "TEST-LEGACY",
            "legacy reconstruction never uses edited current profile: " + doc.Kind);
    }
    var beforeRestart = await Read(DocumentSourceType.Quotation, q.Id);
    legacy.Name = "Do not overwrite";
    await With<CompanySnapshotStore>(s => s.BackfillLegacyAsync(legacy));
    Check((await Read(DocumentSourceType.Quotation, q.Id)).Snapshot == beforeRestart.Snapshot,
        "repeated backfill does not overwrite snapshots");
    Check(await Assets() == 1, "legacy reconstruction shares immutable logo");
    Console.WriteLine("PASS: company snapshot integration");

    void Upgrade()
    {
        using var scope = provider.CreateScope();
        DatabaseStartupMigrator.Upgrade(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
            scope.ServiceProvider.GetRequiredService<CatalogDbContext>(), Path.Combine(folder, "erp.db"), Path.Combine(folder, "catalog.db"));
    }
    async Task With<T>(Func<T, Task> action) where T : notnull
    {
        using var scope = provider.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<T>());
    }
    async Task<TResult> Get<T, TResult>(Func<T, Task<TResult>> action) where T : notnull
    {
        using var scope = provider.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<T>());
    }
    Task<CompanySnapshotRenderData> Read(DocumentSourceType kind, int id)
        => Get<ICompanySnapshotReader, CompanySnapshotRenderData>(s => s.GetAsync(kind, id));
    Task<int> Assets() => Get<ApplicationDbContext, int>(db => db.CompanyBrandAssets.CountAsync());
    Quotation Quote(string number, string currency)
    {
        var doc = new Quotation { QuotationNumber = number, CustomerId = customerId, UserId = userId,
            CustomerNameSnapshot = "Test customer", Currency = currency, ExchangeRate = 7m,
            ValidUntil = DateTime.Today.AddDays(30) };
        doc.Items.Add(new QuotationItem { ArticleName = "Board", Quantity = 1m, Unit = "PCS",
            UnitPrice = 35m, Currency = currency, ExchangeRateSnapshot = 7m });
        return doc;
    }
    Invoice InvoiceDoc(string number, InvoiceType type)
    {
        var doc = new Invoice { InvoiceNumber = number, Type = type, CustomerId = customerId, UserId = userId,
            CustomerNameSnapshot = "Test customer", Currency = "USD", ExchangeRate = 7m };
        doc.Items.Add(new InvoiceItem { ArticleName = "Board", Quantity = 1m, Unit = "PCS",
            UnitPrice = 35m, Currency = "USD", ExchangeRateSnapshot = 7m });
        return doc;
    }
}
finally
{
    SqliteConnection.ClearAllPools();
    Directory.Delete(folder, recursive: true);
}

static CompanyBankAccount Account(string beneficiary, string currency, string number)
    => new() { Label = currency, Beneficiary = beneficiary, Currency = currency,
        BankName = "Synthetic bank", AccountNumber = number, SwiftCode = "TESTBIC",
        IsActive = true, IsDefault = true };

static string Logo(SKColor color)
{
    using var bitmap = new SKBitmap(120, 24);
    bitmap.Erase(color);
    using var image = SKImage.FromBitmap(bitmap);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return Convert.ToBase64String(data.ToArray());
}

static void CheckPdf(Action<DocumentRenderContext, Stream> export, DocumentRenderContext context)
{
    using var output = new MemoryStream();
    export(context, output);
    Check(System.Text.Encoding.ASCII.GetString(output.ToArray(), 0, 5) == "%PDF-", "saved-context PDF generated");
}
static void CheckXlsx(Action<DocumentRenderContext, Stream> export, DocumentRenderContext context,
    string company, string bank, string forbiddenBank)
{
    using var output = new MemoryStream();
    export(context, output);
    output.Position = 0;
    using var book = new XLWorkbook(output);
    var values = book.Worksheets.SelectMany(s => s.CellsUsed()).Where(c => !c.HasFormula).Select(c => c.GetString()).ToArray();
    Check(values.Contains(company) && values.Contains(bank) && !values.Contains(forbiddenBank),
        "saved-context XLSX contains only selected brand and account");
    Check(book.Worksheets.All(s => s.Pictures.Count() == 1), "saved-context XLSX logo present");
}
static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}
