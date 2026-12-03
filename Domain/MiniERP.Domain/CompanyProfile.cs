namespace MiniERP.Domain;

/// <summary>One company per ERP database. CompanyId is stable across backups and future hosting.</summary>
public sealed class CompanyProfile
{
    public int Id { get; set; } = 1;
    public Guid CompanyId { get; set; } = Guid.NewGuid();
    public int Revision { get; set; }
    public string Name { get; set; } = "";
    public string Tagline { get; set; } = "";
    public string Street { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
    public string Website { get; set; } = "";
    public string? LogoBase64 { get; set; }
    public bool ShowLogo { get; set; } = true;
    public bool ShowBankOnQuotation { get; set; }
    public bool ShowBankOnProforma { get; set; } = true;
    public bool ShowBankOnInvoice { get; set; } = true;
    public bool ShowBankOnContract { get; set; } = true;
    public bool ShowBankOnPackingList { get; set; }
    public List<CompanyBankAccount> BankAccounts { get; set; } = new();
}
