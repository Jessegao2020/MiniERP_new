using MiniERP.Domain;

namespace MiniERP.Desktop.Infrastructure;

internal static class CompanyProfileDefaults
{
    public static CompanyProfile ForUpgrade()
    {
        var legacy = DocumentRenderContext.Legacy;
        var profile = new CompanyProfile
        {
            Name = legacy.CompanyName, Tagline = legacy.Tagline, Street = legacy.Street,
            PostalCode = legacy.PostalCode, City = legacy.City, Country = legacy.Country,
            LogoBase64 = legacy.LogoBase64,
            ShowBankOnQuotation = true, ShowBankOnPackingList = true
        };
        if (legacy.Bank is { } bank)
        {
            // The old hardcoded footer has no verified currency or beneficiary
            // account metadata. Keep the information, but require review
            // before allowing it to become a default payment destination.
            profile.BankAccounts.Add(new CompanyBankAccount
            {
                Label = "Legacy account - review required", Beneficiary = legacy.CompanyName,
                BankName = bank.Name, BankAddress = bank.Address,
                AccountNumber = bank.AccountNumber, SwiftCode = bank.SwiftCode,
                Currency = "", IsActive = false, IsDefault = false
            });
        }
        return profile;
    }

    public static DocumentRenderContext Preview(CompanyProfile profile)
    {
        var selected = profile.ShowBankOnQuotation ? profile.BankAccounts.SingleOrDefault(a =>
            a.IsActive && a.IsDefault && a.Currency == "USD") : null;
        return new DocumentRenderContext(profile.Name, profile.Tagline, profile.Street, profile.PostalCode,
            profile.City, profile.Country, profile.ShowLogo ? profile.LogoBase64 : null,
            selected is null ? null : new DocumentBankDetails(selected.BankName, selected.BankAddress,
                selected.AccountNumber, selected.SwiftCode));
    }
}
