using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Desktop.ViewModels.Settings;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;

var root = Path.Combine(Path.GetTempPath(), "minierp-company-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    var fresh = Path.Combine(root, "fresh");
    Directory.CreateDirectory(fresh);
    using (var provider = Build(fresh))
    {
        Upgrade(provider, fresh);
        Check(!File.Exists(DatabaseStartupMigrator.CompanyProfileBackupPath(Path.Combine(fresh, "erp.db"))),
            "fresh installation does not need a pre-company backup");
        var blank = new CompanyProfile();
        await Run(provider, async s => { await s.InitializeAsync(blank); return true; });
        var saved = (await Run(provider, s => s.GetAsync()))!;
        Check(saved.Name == "" && saved.BankAccounts.Count == 0 && saved.LogoBase64 is null &&
            saved.CompanyId == blank.CompanyId, "fresh company remains neutral");
        Check(!saved.ShowBankOnQuotation && !saved.ShowBankOnPackingList && saved.ShowBankOnProforma &&
            saved.ShowBankOnInvoice && saved.ShowBankOnContract, "fresh display defaults");
        var originalId = saved.CompanyId;
        await Run(provider, async s =>
        {
            await s.InitializeAsync(new CompanyProfile { Name = "Must not overwrite" });
            return true;
        });
        Check((await Run(provider, s => s.GetAsync()))!.CompanyId == originalId, "initialization is idempotent");

        var profile = (await Run(provider, s => s.GetAsync()))!;
        profile.Name = " Example GmbH ";
        profile.Street = "Example Street 1";
        profile.Country = "Germany";
        profile.Website = "example.invalid";
        profile.LogoBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aOQAAAABJRU5ErkJggg==";
        profile.BankAccounts.Add(Account("USD primary", "usd", true));
        // Reproduce editing an initially USD account to another currency.
        var second = Account("EUR primary", "USD", true);
        var editor = new BankAccountEditor(second);
        var changes = new List<string?>();
        editor.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        editor.Currency = "EUR";
        Check(second.Currency == "EUR" && changes.Contains(nameof(BankAccountEditor.Currency)),
            "edited currency updates persistence model and list");
        editor.IsActive = false;
        Check(!second.IsDefault && changes.Contains(nameof(BankAccountEditor.IsDefault)),
            "deactivation clears default and notifies controls");
        editor.IsDefault = true;
        Check(!second.IsDefault, "inactive account cannot be selected as default in editor");
        editor.IsActive = true;
        editor.IsDefault = true;
        Check(second.IsDefault && editor.StateLabel == "Default", "activation and default state synchronized");
        profile.BankAccounts.Add(second);
        profile.BankAccounts.Add(Account("USD alternative", "USD", false));
        await Run(provider, async s => { await s.SaveAsync(profile); return true; });
        var loaded = (await Run(provider, s => s.GetAsync()))!;
        Check(loaded.Name == "Example GmbH" && loaded.CompanyId == originalId && loaded.Revision == 1 &&
            loaded.BankAccounts.Count == 3 && loaded.LogoBase64 == profile.LogoBase64 &&
            loaded.BankAccounts.Count(a => a.IsDefault && a.Currency == "USD") == 1, "profile, logo and multiple accounts persisted");

        var stale = (await Run(provider, s => s.GetAsync()))!;
        var primary = loaded.BankAccounts.Single(a => a.Label == "USD primary");
        var alternate = loaded.BankAccounts.Single(a => a.Label == "USD alternative");
        primary.IsDefault = false;
        alternate.IsDefault = true;
        alternate.BankName = "Updated bank";
        var eur = loaded.BankAccounts.Single(a => a.Currency == "EUR");
        loaded.BankAccounts.Remove(eur);
        var cny = Account("CNY primary", "USD", true);
        var cnyEditor = new BankAccountEditor(cny);
        cnyEditor.Currency = "CNY";
        loaded.BankAccounts.Add(cny);
        await Run(provider, async s => { await s.SaveAsync(loaded); return true; });
        var updated = (await Run(provider, s => s.GetAsync()))!;
        Check(updated.Revision == 2 && updated.BankAccounts.Count == 3 &&
            updated.BankAccounts.Any(a => a.Id == alternate.Id && a.IsDefault && a.BankName == "Updated bank") &&
            !updated.BankAccounts.Any(a => a.Id == eur.Id) &&
            updated.BankAccounts.Any(a => a.Currency == "CNY" && a.IsDefault), "atomic account updates, insert and removal");
        stale.Name = "Stale update";
        await Reject(() => Run(provider, async s => { await s.SaveAsync(stale); return true; }), "reload");
        updated.BankAccounts.Add(Account("Conflicting default", "USD", true));
        await Reject(() => Run(provider, async s => { await s.SaveAsync(updated); return true; }), "one active default");
        var unchanged = (await Run(provider, s => s.GetAsync()))!;
        Check(unchanged.Name == "Example GmbH" && unchanged.Revision == 2 && unchanged.BankAccounts.Count == 3,
            "failed writes preserve existing data");
        unchanged.BankAccounts.Single(a => a.IsDefault && a.Currency == "USD").IsActive = false;
        await Reject(() => Run(provider, async s => { await s.SaveAsync(unchanged); return true; }), "active default");
        unchanged = (await Run(provider, s => s.GetAsync()))!;
        unchanged.LogoBase64 = "not base64";
        await Reject(() => Run(provider, async s => { await s.SaveAsync(unchanged); return true; }), "base64");
        unchanged = (await Run(provider, s => s.GetAsync()))!;
        unchanged.Name = "";
        await Reject(() => Run(provider, async s => { await s.SaveAsync(unchanged); return true; }), "company name");
        Console.WriteLine("PASS: fresh company, validation, persistence and concurrent revision protection");
    }

    // Build a genuine pre-company schema by applying the prior migration
    // chain, including the catalogue bootstrap, then upgrade that database.
    var old = Path.Combine(root, "upgrade");
    Directory.CreateDirectory(old);
    using (var provider = Build(old))
    {
        Upgrade(provider, old);
        using (var scope = provider.CreateScope())
        {
            var erp = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            erp.Database.GetService<IMigrator>().Migrate(DatabaseStartupMigrator.CleanupMigration);
            erp.Customers.Add(new Customer { Name = "Historical customer" });
            erp.SaveChanges();
            var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            catalog.Articles.Add(new Article { Name = "Historical article", Price = 123m });
            catalog.SaveChanges();
        }
        Upgrade(provider, old);
        var backup = DatabaseStartupMigrator.CompanyProfileBackupPath(Path.Combine(old, "erp.db"));
        Check(File.Exists(backup), "upgrade created a separate consistent backup");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = backup, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Customers WHERE Name='Historical customer'";
            Check(Convert.ToInt64(cmd.ExecuteScalar()) == 1L, "backup contains historical customer");
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='CompanyProfiles'";
            Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0L, "backup is from before company migration");
        }
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            Check(db.Database.GetAppliedMigrations().Contains(DatabaseStartupMigrator.CompanyProfileMigration),
                "new migration applied");
            Check(db.Customers.Any(c => c.Name == "Historical customer") &&
                catalog.Articles.Any(a => a.Name == "Historical article"), "business and catalog data retained");
        }
        var legacy = new CompanyProfile { Name = "Legacy example", ShowBankOnQuotation = true, ShowBankOnPackingList = true };
        legacy.BankAccounts.Add(new CompanyBankAccount { Label = "Legacy review", BankName = "Example bank",
            AccountNumber = "TEST-001", Currency = "", IsActive = false, IsDefault = false });
        await Run(provider, async s => { await s.InitializeAsync(legacy); return true; });
        await Run(provider, async s => { await s.InitializeAsync(new CompanyProfile()); return true; });
        var upgraded = (await Run(provider, s => s.GetAsync()))!;
        Check(upgraded.CompanyId == legacy.CompanyId && upgraded.BankAccounts.Count == 1 &&
            !upgraded.BankAccounts[0].IsActive && !upgraded.BankAccounts[0].IsDefault, "legacy details retained for review");
        var backupBytes = File.ReadAllBytes(backup);
        Upgrade(provider, old);
        Check(backupBytes.SequenceEqual(File.ReadAllBytes(backup)), "restart does not overwrite upgrade backup");
        Check((await Run(provider, s => s.GetAsync()))!.CompanyId == legacy.CompanyId, "upgrade restart retains company identity");
        Console.WriteLine("PASS: pre-company migration, backup, business data and repeated startup");
    }
}
finally
{
    SqliteConnection.ClearAllPools();
    Directory.Delete(root, recursive: true);
}
Console.WriteLine("PASS: Company profile integration");

static CompanyBankAccount Account(string label, string currency, bool isDefault) => new()
{
    Label = label, Currency = currency, Beneficiary = "Example GmbH", BankName = "Test bank",
    AccountNumber = "TEST-" + label, IsActive = true, IsDefault = isDefault
};
static ServiceProvider Build(string folder)
{
    string Connection(string file) => new SqliteConnectionStringBuilder
    { DataSource = Path.Combine(folder, file), Pooling = false, ForeignKeys = true }.ToString();
    var services = new ServiceCollection();
    services.AddInfrastructure(Connection("erp.db"), Connection("catalog.db"));
    services.AddApplication();
    return services.BuildServiceProvider();
}
static void Upgrade(ServiceProvider provider, string folder)
{
    using var scope = provider.CreateScope();
    DatabaseStartupMigrator.Upgrade(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
        scope.ServiceProvider.GetRequiredService<CatalogDbContext>(), Path.Combine(folder, "erp.db"), Path.Combine(folder, "catalog.db"));
}
static async Task<T> Run<T>(ServiceProvider provider, Func<ICompanyProfileService, Task<T>> action)
{
    using var scope = provider.CreateScope();
    return await action(scope.ServiceProvider.GetRequiredService<ICompanyProfileService>());
}
static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException("FAIL: " + label);
    Console.WriteLine("PASS: " + label);
}
static async Task Reject(Func<Task> action, string expected)
{
    try { await action(); }
    catch (InvalidOperationException ex) when (ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase))
    { Console.WriteLine("PASS: rejected " + expected); return; }
    throw new InvalidOperationException("FAIL: expected rejection containing " + expected);
}
