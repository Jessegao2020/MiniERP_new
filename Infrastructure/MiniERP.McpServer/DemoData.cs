using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;

namespace MiniERP.McpServer;

internal static class DemoData
{
    public static async Task SeedAsync(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            throw new InvalidOperationException("Demo directory must be new or empty. Existing data is never overwritten.");
        Directory.CreateDirectory(directory);
        // Restrict the fixture to explicitly selected paths; never resolve the current desktop database.
        string Connection(string name) => new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, name), Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false, ForeignKeys = true
        }.ToString();
        var services = new ServiceCollection();
        services.AddInfrastructure(Connection("erp.db"), Connection("catalog.db"));
        services.AddApplication();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        DatabaseStartupMigrator.Upgrade(db, catalog, Path.Combine(directory, "erp.db"), Path.Combine(directory, "catalog.db"));

        var customer = new Customer
        {
            Name = "Example Automation GmbH", AddressLine1 = "Demo Street 1",
            PostalCode = "10115", City = "Berlin", Country = "Germany"
        };
        customer.Contacts.Add(new CustomerContact { Name = "Alice Example", Title = "Ms." });
        db.Customers.Add(customer);
        db.Users.Add(new User { Name = "Demo Sales", Code = 9, Email = "sales@example.invalid" });
        await db.SaveChangesAsync();
        catalog.Articles.AddRange(
            new Article { Name = "DEMO-RK3568", Name_EN = "DEMO-RK3568", Price = 700m,
                Description_EN = "Synthetic RK3568 industrial development kit", Specs_EN = "4GB RAM / 32GB eMMC", Category = "Demo SBC" },
            new Article { Name = "DEMO-RK3588", Name_EN = "DEMO-RK3588", Price = 1400m,
                Description_EN = "Synthetic RK3588 industrial development kit", Specs_EN = "8GB RAM / 64GB eMMC", Category = "Demo SBC" });
        await catalog.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<ICompanyProfileService>().InitializeAsync(new CompanyProfile
        {
            Name = "Example Embedded Systems Ltd. 测试", Tagline = "Synthetic quotation fixture",
            Street = "测试地址 1", City = "Demo City", Country = "China", ShowLogo = false
        });
        await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), JsonSerializer.Serialize(new
        {
            CnyPerUsd = 7m, DefaultValidityDays = 30,
            QuotationPolicy = new QuotationPolicy
            {
                NumberCode = "DEMO", DefaultCurrency = "USD", DeliveryTerm = "FCA Demo City",
                PaymentTerm = "100% prepayment", LeadTime = "2 business days"
            }
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("Created synthetic MiniERP demo at " + directory);
    }
}
