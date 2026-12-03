namespace MiniERP.Domain;

public sealed class CompanyBankAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int CompanyProfileId { get; set; } = 1;
    public string Label { get; set; } = "";
    public string Beneficiary { get; set; } = "";
    public string Currency { get; set; } = "";
    public string BankName { get; set; } = "";
    public string BankAddress { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string SwiftCode { get; set; } = "";
    public string IntermediaryBank { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public bool IsDefault { get; set; }
}
