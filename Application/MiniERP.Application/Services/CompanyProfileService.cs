using MiniERP.Domain;

namespace MiniERP.ApplicationLayer.Services;

public interface ICompanyProfileRepository
{
    Task<CompanyProfile?> GetAsync();
    Task InsertAsync(CompanyProfile profile);
    Task SaveAsync(CompanyProfile profile);
}

public interface ICompanyProfileService
{
    Task<CompanyProfile?> GetAsync();
    Task InitializeAsync(CompanyProfile initial);
    Task SaveAsync(CompanyProfile profile);
}

/// <summary>Application validation and persistence of the current company configuration.</summary>
public sealed class CompanyProfileService(ICompanyProfileRepository repository) : ICompanyProfileService
{
    public const int MaxLogoBytes = 2 * 1024 * 1024;
    public Task<CompanyProfile?> GetAsync() => repository.GetAsync();

    public async Task InitializeAsync(CompanyProfile initial)
    {
        if (await repository.GetAsync() is not null) return;
        Validate(initial, allowBlankName: true);
        await repository.InsertAsync(initial);
    }

    public async Task SaveAsync(CompanyProfile profile)
    {
        Validate(profile);
        await repository.SaveAsync(profile);
    }

    public static void Validate(CompanyProfile p, bool allowBlankName = false)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Id != 1 || p.CompanyId == Guid.Empty || p.Revision < 0)
            throw new InvalidOperationException("Invalid company identity.");
        p.Name = Clean(p.Name, 250, "Company name");
        if (!allowBlankName && p.Name.Length == 0)
            throw new InvalidOperationException("Company name is required.");
        p.Tagline = Clean(p.Tagline, 250, "Tagline");
        p.Street = Clean(p.Street, 500, "Street address");
        p.PostalCode = Clean(p.PostalCode, 40, "Postal code");
        p.City = Clean(p.City, 100, "City");
        p.Country = Clean(p.Country, 100, "Country");
        p.Website = Clean(p.Website, 250, "Website");
        ValidateLogo(p.LogoBase64);
        var ids = new HashSet<Guid>();
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var account in p.BankAccounts)
        {
            if (account.Id == Guid.Empty || !ids.Add(account.Id) || account.CompanyProfileId != p.Id)
                throw new InvalidOperationException("Invalid or duplicate bank account identity.");
            account.Label = Clean(account.Label, 100, "Account label");
            account.Beneficiary = Clean(account.Beneficiary, 250, "Beneficiary");
            account.Currency = Clean(account.Currency, 3, "Currency").ToUpperInvariant();
            account.BankName = Clean(account.BankName, 250, "Bank name");
            account.BankAddress = Clean(account.BankAddress, 500, "Bank address");
            account.AccountNumber = Clean(account.AccountNumber, 150, "Account number");
            account.SwiftCode = Clean(account.SwiftCode, 40, "SWIFT/BIC");
            account.IntermediaryBank = Clean(account.IntermediaryBank, 500, "Intermediary bank");
            if (account.Label.Length == 0)
                throw new InvalidOperationException("Every bank account needs a label.");
            if (account.Currency.Length != 0 && (account.Currency.Length != 3 ||
                !account.Currency.All(c => c is >= 'A' and <= 'Z')))
                throw new InvalidOperationException("Currency must be a three-letter code such as USD or CNY.");
            if (account.IsActive && (account.Currency.Length != 3 ||
                account.Beneficiary.Length == 0 || account.BankName.Length == 0 || account.AccountNumber.Length == 0))
                throw new InvalidOperationException($"Active account '{account.Label}' needs currency, beneficiary, bank name and account number.");
            if (account.IsDefault && !account.IsActive)
                throw new InvalidOperationException($"Inactive account '{account.Label}' cannot be an active default. Activate it or clear Default.");
            if (account.IsDefault && !defaults.TryAdd(account.Currency, account.Label))
                throw new InvalidOperationException($"Only one active default bank account is allowed for {account.Currency}: '{defaults[account.Currency]}' and '{account.Label}'. Clear Default on one account.");
        }
    }

    public static void ValidateLogo(string? encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded)) return;
        if (encoded.Length > ((MaxLogoBytes + 2) / 3) * 4)
            throw new InvalidOperationException("Logo must not exceed 2 MiB.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException) { throw new InvalidOperationException("Logo is not valid Base64."); }
        if (bytes.Length > MaxLogoBytes) throw new InvalidOperationException("Logo must not exceed 2 MiB.");
        var png = bytes.Length >= 24 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 });
        var jpeg = bytes.Length >= 4 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 &&
            bytes[^2] == 255 && bytes[^1] == 217;
        if (!png && !jpeg) throw new InvalidOperationException("Logo must be PNG or JPEG.");
    }

    private static string Clean(string? value, int max, string field)
    {
        var text = (value ?? "").Trim();
        if (text.Length > max) throw new InvalidOperationException($"{field} is too long (maximum {max} characters).");
        return text;
    }
}
