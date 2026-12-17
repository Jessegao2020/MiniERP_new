using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MiniERP.ApplicationLayer.Services;
using MiniERP.ApplicationLayer.Invoices;
using MiniERP.Domain;
using MiniERP.Infrastructure.Data;

namespace MiniERP.Infrastructure.Repositories;

/// <summary>Snapshot storage shares the document repository's DbContext and transaction.
/// It does not save independently on the normal create/update path.</summary>
public sealed class CompanySnapshotStore(ApplicationDbContext db) : ICompanySnapshotReader
{
    private Task<CompanyProfile?> ProfileAsync() => db.CompanyProfiles.AsNoTracking()
        .Include(p => p.BankAccounts).SingleOrDefaultAsync(p => p.Id == 1);

    private async Task<string?> StoreLogoAsync(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        CompanyProfileService.ValidateLogo(base64);
        var bytes = Convert.FromBase64String(base64);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!db.CompanyBrandAssets.Local.Any(a => a.Hash == hash) &&
            !await db.CompanyBrandAssets.AnyAsync(a => a.Hash == hash))
            db.CompanyBrandAssets.Add(new CompanyBrandAsset { Hash = hash, LogoBase64 = Convert.ToBase64String(bytes) });
        return hash;
    }

    public async Task CaptureNewAsync(ICompanySnapshotDocument document)
    {
        if (document is Contract contract)
            await EnsureSourceReadyAsync(contract.SourceDocumentType, contract.SourceDocumentId);
        if (document is PackingList packing)
            await EnsureSourceReadyAsync(packing.SourceDocumentType, packing.SourceDocumentId);
        // Never trust a cloned/incoming snapshot on a new document.
        var profile = await ProfileAsync();
        var (kind, currency) = await IdentityAsync(document);
        var hash = await StoreLogoAsync(profile?.ShowLogo == true ? profile.LogoBase64 : null);
        document.CompanySnapshotJson = CompanySnapshotRules.Serialize(
            CompanySnapshotRules.Capture(profile, kind, currency, hash));
    }

    public async Task<InvoiceBankSelection> GetInvoiceBankSelectionAsync(InvoiceType type, string currency,
        int? sourceProformaId, Guid? selectedAccountId, string? bankInformation)
    {
        var profile = await ProfileAsync();
        var source = await GetSourceProformaAsync(sourceProformaId);
        return InvoiceBankSelectionRules.Resolve(profile, type, currency, source, selectedAccountId, bankInformation).Selection;
    }

    private async Task EnsureSourceReadyAsync(DocumentSourceType kind, int? id)
    {
        if (id is null || kind is not (DocumentSourceType.ProformaInvoice or DocumentSourceType.CommercialInvoice)) return;
        var json = await db.Invoices.Where(i => i.Id == id).Select(i => i.CompanySnapshotJson).SingleOrDefaultAsync();
        if (json is not null && CompanySnapshotRules.Parse(json).PaymentState == InvoicePaymentState.Draft)
            throw new InvalidOperationException("Finalize the source invoice payment before creating downstream documents.");
    }

    public async Task<(InvoiceBankSelection Selection, CompanySnapshot Snapshot)> ReviewPaymentAsync(
        Invoice current, Invoice proposed, Guid? selectedId, InvoicePaymentEdit edit)
        => InvoiceBankSelectionRules.ReviewDraft(await ProfileAsync(), current, proposed, selectedId, edit);

    public async Task CaptureInvoiceAsync(Invoice invoice, Guid? selectedAccountId, string? confirmationToken,
        InvoicePaymentEdit? edit)
    {
        await EnsureSourceReadyAsync(invoice.SourceDocumentType, invoice.SourceDocumentId);
        var profile = await ProfileAsync();
        var source = await GetSourceProformaAsync(invoice.Type == InvoiceType.Commercial &&
            invoice.SourceDocumentType == DocumentSourceType.ProformaInvoice
                ? invoice.SourceDocumentId ?? throw new InvalidOperationException("Source PI ID is required.")
                : null);
        var (selection, bank) = InvoiceBankSelectionRules.Resolve(profile, invoice.Type, invoice.Currency, source,
            selectedAccountId, invoice.BankInformation);
        if (edit is not null)
        {
            InvoiceBankSelectionRules.CheckOptions(edit, selection.OptionsStamp);
            if (edit.KeepSavedBank || edit.SavedStamp is not null)
                throw new InvalidOperationException("New invoices cannot reuse saved payment instructions.");
            if (edit.KeepDraft && (profile is null || string.IsNullOrWhiteSpace(profile.Name)))
                throw new InvalidOperationException("Set the company name before saving a payment draft.");
        }
        InvoiceBankSelectionRules.ValidateBeneficiary(bank, profile?.Name ?? "", selection.ShowsConfiguredBank,
            selection.UsesManualBankInformation);
        if (selection.RequiresConfirmation && confirmationToken is null)
            throw new InvalidOperationException("Confirm the payment destination change from the source PI before saving.");
        if (!string.Equals(confirmationToken, selection.ConfirmationToken, StringComparison.Ordinal))
            throw new InvalidOperationException("Bank selection or source PI changed. Review and confirm the current payment destination before saving.");

        var (kind, currency) = await IdentityAsync(invoice);
        var hash = await StoreLogoAsync(profile?.ShowLogo == true ? profile.LogoBase64 : null);
        invoice.CompanySnapshotJson = CompanySnapshotRules.Serialize(
            CompanySnapshotRules.Capture(profile, kind, currency, hash) with
            {
                Bank = bank, InvoiceBankSelectionExplicit = selectedAccountId is not null,
                PaymentState = edit?.KeepDraft == true ? InvoicePaymentState.Draft :
                    selection.RequiresConfirmation ? InvoicePaymentState.Locked : InvoicePaymentState.Standard
            });
    }

    private async Task<Invoice?> GetSourceProformaAsync(int? sourceProformaId)
    {
        if (sourceProformaId is null) return null;
        return await db.Invoices.AsNoTracking().SingleOrDefaultAsync(i =>
            i.Id == sourceProformaId.Value && i.Type == InvoiceType.Proforma)
            ?? throw new InvalidOperationException("Source PI was not found.");
    }

    public async Task PreserveOnUpdateAsync(ICompanySnapshotDocument stored, ICompanySnapshotDocument incoming)
    {
        if (stored.CompanySnapshotJson is null)
        {
            // In normal desktop use startup has already reconstructed legacy
            // rows. Do not silently stamp current data onto an unclassified row.
            if (await ProfileAsync() is not null)
                throw new InvalidOperationException("Missing historical company snapshot. Reopen MiniERP to complete database initialization.");
            incoming.CompanySnapshotJson = null;
            return;
        }
        var old = CompanySnapshotRules.Parse(stored.CompanySnapshotJson);
        var (kind, currency) = await IdentityAsync(incoming);
        // A draft saved before company setup can be completed once, using the
        // first configured identity. It could not be exported while blank.
        if (!old.LegacyReconstruction && string.IsNullOrWhiteSpace(old.Name))
        {
            await CaptureNewAsync(incoming);
            stored.CompanySnapshotJson = incoming.CompanySnapshotJson;
            return;
        }
        var updated = CompanySnapshotRules.ChangeCurrency(old, await ProfileAsync(), currency);
        if (updated != old) stored.CompanySnapshotJson = CompanySnapshotRules.Serialize(updated);
        incoming.CompanySnapshotJson = stored.CompanySnapshotJson;
    }

    private async Task<(DocumentSourceType Kind, string Currency)> IdentityAsync(ICompanySnapshotDocument doc)
        => doc switch
        {
            Quotation q => (DocumentSourceType.Quotation, CompanySnapshotRules.Currency(q.Currency)),
            Invoice i => (i.Type == InvoiceType.Proforma ? DocumentSourceType.ProformaInvoice : DocumentSourceType.CommercialInvoice,
                CompanySnapshotRules.Currency(i.Currency)),
            Contract c => (DocumentSourceType.Contract, CompanySnapshotRules.Currency(c.Currency)),
            PackingList p => (DocumentSourceType.PackingList, await SourceCurrencyAsync(p.SourceDocumentType, p.SourceDocumentId)),
            _ => throw new InvalidOperationException("Unsupported company snapshot document.")
        };

    private async Task<string> SourceCurrencyAsync(DocumentSourceType kind, int? id)
    {
        if (id is null) return "";
        string? currency = kind switch
        {
            DocumentSourceType.Quotation => await db.Quotations.Where(q => q.Id == id).Select(q => q.Currency).SingleOrDefaultAsync(),
            DocumentSourceType.ProformaInvoice => await db.Invoices.Where(i => i.Id == id && i.Type == InvoiceType.Proforma).Select(i => i.Currency).SingleOrDefaultAsync(),
            DocumentSourceType.CommercialInvoice => await db.Invoices.Where(i => i.Id == id && i.Type == InvoiceType.Commercial).Select(i => i.Currency).SingleOrDefaultAsync(),
            DocumentSourceType.Contract => await db.Contracts.Where(c => c.Id == id).Select(c => c.Currency).SingleOrDefaultAsync(),
            _ => null
        };
        return CompanySnapshotRules.Currency(currency);
    }

    public async Task<CompanySnapshotRenderData> GetAsync(DocumentSourceType kind, int id)
    {
        // Resolve by saved identity rather than trusting a ViewModel clone.
        string? json = kind switch
        {
            DocumentSourceType.Quotation => await db.Quotations.Where(q => q.Id == id).Select(q => q.CompanySnapshotJson).SingleOrDefaultAsync(),
            DocumentSourceType.ProformaInvoice => await db.Invoices.Where(i => i.Id == id && i.Type == InvoiceType.Proforma).Select(i => i.CompanySnapshotJson).SingleOrDefaultAsync(),
            DocumentSourceType.CommercialInvoice => await db.Invoices.Where(i => i.Id == id && i.Type == InvoiceType.Commercial).Select(i => i.CompanySnapshotJson).SingleOrDefaultAsync(),
            DocumentSourceType.Contract => await db.Contracts.Where(c => c.Id == id).Select(c => c.CompanySnapshotJson).SingleOrDefaultAsync(),
            DocumentSourceType.PackingList => await db.PackingLists.Where(p => p.Id == id).Select(p => p.CompanySnapshotJson).SingleOrDefaultAsync(),
            _ => null
        };
        if (json is null) throw new InvalidOperationException("Saved company snapshot was not found.");
        var snapshot = CompanySnapshotRules.Parse(json);
        string? logo = null;
        if (snapshot.LogoHash is { } hash)
        {
            logo = await db.CompanyBrandAssets.Where(a => a.Hash == hash).Select(a => a.LogoBase64).SingleOrDefaultAsync()
                ?? throw new InvalidOperationException("Historical company logo is missing.");
            if (Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(logo))) != hash)
                throw new InvalidOperationException("Historical company logo failed integrity verification.");
        }
        return new(snapshot, logo);
    }

    /// <summary>Reconstruct old outputs from the former fixed renderer inputs,
    /// NOT from the current, possibly edited profile. No historical certainty is implied.</summary>
    public async Task BackfillLegacyAsync(CompanyProfile legacy)
    {
        var quotations = await db.Quotations.Where(q => q.CompanySnapshotJson == null).ToListAsync();
        var invoices = await db.Invoices.Where(i => i.CompanySnapshotJson == null).ToListAsync();
        var contracts = await db.Contracts.Where(c => c.CompanySnapshotJson == null).ToListAsync();
        var packing = await db.PackingLists.Where(p => p.CompanySnapshotJson == null).ToListAsync();
        var docs = quotations.Cast<ICompanySnapshotDocument>().Concat(invoices).Concat(contracts).Concat(packing).ToList();
        if (docs.Count == 0) return;
        var hash = await StoreLogoAsync(legacy.LogoBase64);
        var bank = legacy.BankAccounts.SingleOrDefault();
        foreach (var doc in docs)
        {
            var (kind, currency) = await IdentityAsync(doc);
            var snapshot = CompanySnapshotRules.Capture(legacy, kind, currency, hash) with
            {
                CompanyId = null, ProfileRevision = null, LegacyReconstruction = true,
                ShowBank = true, Bank = bank is null ? null : CompanySnapshotRules.FreezeBank(bank) with { AccountId = null }
            };
            doc.CompanySnapshotJson = CompanySnapshotRules.Serialize(snapshot);
        }
        // Asset and all reconstructed document references persist atomically.
        await db.SaveChangesAsync();
    }
}
