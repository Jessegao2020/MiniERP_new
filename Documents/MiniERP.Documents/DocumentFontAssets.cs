using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using SkiaSharp;

namespace MiniERP.Documents;

/// <summary>Embedded document fonts shared by every host. The immutable font files
/// are loaded once, independent of the UI, fontconfig or OS font installation.
/// No silent host font substitution is permitted if an asset is missing.</summary>
internal static class DocumentFontAssets
{
    private const string Prefix = "MiniERP.Documents.Fonts.";
    private static readonly Assembly Assets = typeof(DocumentFontAssets).Assembly;

    private static readonly Lazy<SKTypeface> LatinRegular = new(() => LoadLatin(
        "LiberationSans-Regular.ttf", "bade59d822652f76e6941aa87b40a87c13d1cc70db98ededb5011127efafd1d3", SKFontStyle.Normal));
    private static readonly Lazy<SKTypeface> LatinBold = new(() => LoadLatin(
        "LiberationSans-Bold.ttf", "1b5f2da6f4cadce4c05b9ecebe3a6fcd374eb95ae443605e799f4c3287978939", SKFontStyle.Bold));
    private static readonly Lazy<SKTypeface> LatinItalic = new(() => LoadLatin(
        "LiberationSans-Italic.ttf", "93ff5260834141b6f9d8f2b846d427f3a5dc492dbdce8ebdad406e38a38f34bb", SKFontStyle.Italic));

    private static readonly Lazy<SKTypeface> CjkRegular = new(() => LoadCjk(
        "NotoSansCJKsc-Regular.otf", 9, "6626fa2ec0e6e89cb1b167063558af86d504424a7b750a4b93fe39b351341453"));
    private static readonly Lazy<SKTypeface> CjkBold = new(() => LoadCjk(
        "NotoSansCJKsc-Bold.otf", 10, "ea780b90a586c7d284f08f9cd10f2929175f051520f22696c61914140d8b5c45"));

    public static SKTypeface Regular => LatinRegular.Value;
    public static SKTypeface Bold => LatinBold.Value;
    public static SKTypeface Italic => LatinItalic.Value;
    public static SKTypeface CjkFor(SKTypeface latin)
        => latin.FontStyle.Weight >= 600 ? CjkBold.Value : CjkRegular.Value;

    private static SKTypeface LoadLatin(string file, string hash, SKFontStyle style)
    {
        using var stream = Resource(file);
        using var output = new MemoryStream();
        stream.CopyTo(output);
        var face = Decode(output.ToArray(), file, hash);
        if (!string.Equals(face.FamilyName, "Liberation Sans", StringComparison.Ordinal) ||
            face.FontStyle.Slant != style.Slant ||
            (face.FontStyle.Weight >= 600) != (style.Weight >= 600) ||
            !face.ContainsGlyphs("AÇçĞğİıÖöŞşÜü"))
        {
            face.Dispose();
            throw new InvalidOperationException($"Invalid document Latin font: {file}.");
        }
        return face;
    }

    private static SKTypeface LoadCjk(string file, int parts, string hash)
    {
        // Store the full SC face losslessly compressed in numbered resource
        // parts. The chunks are packaging only, never separate font subsets.
        using var compressed = new MemoryStream();
        for (var i = 0; i < parts; i++)
        {
            using var part = Resource($"{file}.gz.part{i:D2}");
            part.CopyTo(compressed);
        }
        compressed.Position = 0;
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        var face = Decode(output.ToArray(), file, hash);
        if (!string.Equals(face.FamilyName, "Noto Sans CJK SC", StringComparison.Ordinal) ||
            !face.ContainsGlyphs("A中℃￥"))
        {
            face.Dispose();
            throw new InvalidOperationException($"Invalid document CJK font: {file}.");
        }
        return face;
    }

    private static SKTypeface Decode(byte[] bytes, string file, string hash)
    {
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Document font integrity check failed: {file}.");
        using var data = SKData.CreateCopy(bytes);
        return SKTypeface.FromData(data)
            ?? throw new InvalidOperationException($"Could not decode document font: {file}.");
    }

    private static Stream Resource(string file)
        => Assets.GetManifestResourceStream(Prefix + file)
           ?? throw new InvalidOperationException($"Document font resource is missing: {file}.");
}
