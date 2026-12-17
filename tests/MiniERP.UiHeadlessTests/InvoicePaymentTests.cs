using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Desktop.Infrastructure;
using MiniERP.Desktop.ViewModels.Invoices;
using MiniERP.Domain;
using MiniERP.Infrastructure;
using MiniERP.Infrastructure.Data;
using Xunit;

namespace MiniERP.UiHeadlessTests;

public sealed class InvoicePaymentTests
{
    [AvaloniaFact]
    public async Task Draft_reopens_cancel_does_not_write_and_conversion_prefers_source()
    {
        var root = Directory.CreateTempSubdirectory("minierp-payment-ui-");
        try
        {
            string Db(string name) => new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(root.FullName, name), Pooling = false, ForeignKeys = true }.ToString();
            var settings = new AppSettingsService(Path.Combine(root.FullName, "settings.json"));
            settings.Current.CnyPerUsd = 7m;
            var services = new ServiceCollection();
            services.AddInfrastructure(Db("erp.db"), Db("catalog.db"));
            services.AddApplication();
            services.AddSingleton(settings.GetInvoicePolicy());
            using var provider = services.BuildServiceProvider();
            var company = new CompanyProfile { Name = "Synthetic Editor Test" };
            CompanyBankAccount Bank(string suffix, bool primary) => new()
            {
                Label = "USD " + suffix, Currency = "USD", Beneficiary = company.Name, BankName = "Sample Bank",
                BankAddress = "Synthetic Street", SwiftCode = "TESTBANK", AccountNumber = "TEST-" + suffix,
                IsActive = true, IsDefault = primary
            };
            var a = Bank("1001", true);
            var b = Bank("2002", false);
            company.BankAccounts.AddRange(new[] { a, b });
            using (var scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.EnsureCreatedAsync();
                db.AddRange(new Customer { Name = "Example Buyer" }, new User { Name = "Example Seller", Code = 9 });
                await db.SaveChangesAsync();
                await scope.ServiceProvider.GetRequiredService<ICompanyProfileService>().InitializeAsync(company);
            }

            async Task<InvoiceEditorViewModel> Open(Invoice? source, InvoiceType type)
            {
                var editor = new InvoiceEditorViewModel(source, type, settings, provider);
                await editor.LoadLookupsAsync();
                await editor.ReloadBankChoicesAsync();
                return editor;
            }

            var first = await Open(null, InvoiceType.Proforma);
            first.Invoice.InvoiceNumber = "PI-UI-001";
            Assert.True(first.KeepPaymentDraft, first.Status);
            first.SelectedBankChoice = first.BankChoices.Single(x => x.AccountId == b.Id);
            Assert.True(await first.SaveAsync(_ => Task.FromResult(false)), first.Status);
            Assert.True(first.IsPaymentDraft);
            Assert.False(first.HasLockedBankSelection);

            async Task<Invoice> Read()
            {
                using var scope = provider.CreateScope();
                return (await scope.ServiceProvider.GetRequiredService<IInvoiceService>().GetInvoiceByIdAsync(first.Invoice.Id))!;
            }
            var reopened = await Open(await Read(), InvoiceType.Proforma);
            Assert.True(reopened.SelectedBankChoice?.Preserve == true);
            Assert.Contains("2002", reopened.SavedPayment);
            reopened.SelectedBankChoice = reopened.BankChoices.Single(x => x.AccountId == a.Id);
            var asked = false;
            Assert.False(await reopened.SaveAsync(review =>
            {
                asked = review.RequiresConfirmation && review.TargetPaymentDisplay.Contains("1001");
                return Task.FromResult(false);
            }));
            Assert.True(asked, reopened.Status);
            Assert.Equal(b.Id, CompanySnapshotRules.Parse((await Read()).CompanySnapshotJson!).Bank?.AccountId);

            var release = await Open(await Read(), InvoiceType.Proforma);
            Assert.False(await release.SaveAsync(_ => Task.FromResult(false), finalize: true));
            Assert.True(release.IsPaymentDraft);
            Assert.True(await release.SaveAsync(r => Task.FromResult(r.Finalizing), finalize: true), release.Status);
            Assert.True(release.HasLockedBankSelection);
            Assert.False(release.CanEditPayment);

            using var copyScope = provider.CreateScope();
            var copy = copyScope.ServiceProvider.GetRequiredService<ISalesDocumentCopyService>();
            var draft = await copy.CreateInvoiceFromInvoiceAsync(first.Invoice.Id, InvoiceType.Commercial);
            var next = await Open(draft, InvoiceType.Commercial);
            Assert.Equal(b.Id, next.SelectedBankChoice?.AccountId);
            Assert.True(next.KeepPaymentDraft);
        }
        finally { root.Delete(true); }
    }
}
