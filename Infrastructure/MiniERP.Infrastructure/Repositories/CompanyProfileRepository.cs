using Microsoft.EntityFrameworkCore;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Domain;
using MiniERP.Infrastructure.Data;

namespace MiniERP.Infrastructure.Repositories;

public sealed class CompanyProfileRepository(ApplicationDbContext context) : ICompanyProfileRepository
{
    public Task<CompanyProfile?> GetAsync() => context.CompanyProfiles.AsNoTracking()
        .Include(p => p.BankAccounts).SingleOrDefaultAsync(p => p.Id == 1);

    public async Task InsertAsync(CompanyProfile profile)
    {
        context.CompanyProfiles.Add(profile);
        await context.SaveChangesAsync();
    }

    public async Task SaveAsync(CompanyProfile profile)
    {
        var stored = await context.CompanyProfiles.Include(p => p.BankAccounts).SingleAsync(p => p.Id == 1);
        if (stored.CompanyId != profile.CompanyId || stored.Revision != profile.Revision)
            throw new InvalidOperationException("Company configuration changed. Reload before saving.");
        var nextRevision = checked(stored.Revision + 1);
        context.Entry(stored).CurrentValues.SetValues(profile);
        stored.Revision = nextRevision;
        var incoming = profile.BankAccounts.ToDictionary(a => a.Id);
        foreach (var existing in stored.BankAccounts.ToList())
        {
            if (incoming.Remove(existing.Id, out var updated))
                context.Entry(existing).CurrentValues.SetValues(updated);
            else
                context.CompanyBankAccounts.Remove(existing);
        }
        foreach (var added in incoming.Values)
            context.CompanyBankAccounts.Add(added);
        try { await context.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException)
        { throw new InvalidOperationException("Company configuration changed. Reload before saving."); }
        profile.Revision = nextRevision;
    }
}
