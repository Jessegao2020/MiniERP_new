namespace MiniERP.Documents;

/// <summary>Selected bank account for this render only; null omits the bank footer.</summary>
public sealed record DocumentBankDetails(string Name, string Address, string AccountNumber, string SwiftCode);

/// <summary>
/// Immutable per-export inputs. No current-company global state, database or UI.
/// LogoBase64 holds encoded PNG/JPEG data, not a mutable shared byte array.
/// </summary>
public sealed record DocumentRenderContext(string CompanyName, string Tagline = "",
    string Street = "", string PostalCode = "", string City = "", string Country = "",
    string? LogoBase64 = null, DocumentBankDetails? Bank = null)
{
    public string PostalCity => string.Join(" ", new[] { PostalCode, City }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string CityAndCountry => string.Join(", ", new[] { PostalCity, Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
    internal byte[]? GetLogoBytes() => string.IsNullOrWhiteSpace(LogoBase64) ? null : Convert.FromBase64String(LogoBase64);

    // Transitional compatibility only. New callers can supply a completely
    // different context; the next phase moves these defaults to company data.
    public static DocumentRenderContext Legacy { get; } = new(
        "Baoding Forlinx Embedded Technology Co., Ltd",
        "Trusted Designer & Manufacturer of System on Module",
        "2699 Xiangyang North Street", "071000", "Baoding", "China",
        Convert.ToBase64String(DocumentBrandAssets.ForlinxLogoPng),
        new DocumentBankDetails("China Construction Bank", "345 Longxing West Rd, Baoding, China",
            "1301 4600 6002 2010 0241", "PCBCCNBJ"));
}
