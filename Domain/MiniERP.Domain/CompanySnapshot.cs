namespace MiniERP.Domain;

/// <summary>Persisted sales documents carry a versioned, immutable company snapshot.
/// Null is reserved for documents created before snapshot migration.</summary>
public interface ICompanySnapshotDocument
{
    int Id { get; }
    string? CompanySnapshotJson { get; set; }
}

public sealed record CompanyBankSnapshot(Guid? AccountId, string Currency, string Beneficiary,
    string BankName, string BankAddress, string AccountNumber, string SwiftCode, string IntermediaryBank);

public sealed record CompanySnapshot(int Version, Guid? CompanyId, int? ProfileRevision,
    DateTime CapturedUtc, bool LegacyReconstruction, string Name, string Tagline, string Street,
    string PostalCode, string City, string Country, string Website, string? LogoHash,
    string Currency, bool ShowBank, CompanyBankSnapshot? Bank)
{
    /// <summary>True only for PI/invoices with an intentional account choice at their first save.</summary>
    public bool InvoiceBankSelectionExplicit { get; init; }
}

/// <summary>Content-addressed image. Replacing a profile logo never alters an old asset.</summary>
public sealed class CompanyBrandAsset
{
    public string Hash { get; set; } = "";
    public string LogoBase64 { get; set; } = "";
}

public sealed record CompanySnapshotRenderData(CompanySnapshot Snapshot, string? LogoBase64);
