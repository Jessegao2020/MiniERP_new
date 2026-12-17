using System.Text;
using SkiaSharp;

namespace MiniERP.Documents;

/// <summary>
/// Shared print geometry copied from the approved Quotation PDF template.
/// Other sales documents use this so branding, typography and footer geometry
/// stay visually identical while their business content remains document-specific.
/// </summary>
internal static class DocumentPdfStyle
{
    public const float PageWidth = 595f;
    public const float PageHeight = 842f;
    public const float Left = 58f;
    public const float Right = 536f;
    public const float FooterLineY = 750f;

    // Fixed Liberation Sans faces. Always use the exact same bytes in desktop,
    // headless MCP and every OS; never use host family-name matching.
    public static SKTypeface Regular => DocumentFontAssets.Regular;
    public static SKTypeface Bold => DocumentFontAssets.Bold;
    public static SKTypeface Italic => DocumentFontAssets.Italic;

    public static void DrawBrandHeader(SKCanvas canvas, float logoBaseline, float lineY, DocumentRenderContext context)
    {
        // This is the final approved Quotation placement. The source PNG contains
        // transparent top padding, so -17f aligns the visible logo top with the
        // company-name text block.
        DrawOfficialLogo(canvas, Left, logoBaseline - 17f, context);

        using var company = Paint(10.2f, Bold);
        using var tagline = Paint(7.1f, Italic);
        RightText(canvas, context.CompanyName, Right - 3f, logoBaseline - 4f, company);
        RightText(canvas, context.Tagline, Right - 3f, logoBaseline + 9f, tagline);

        using var rule = Stroke(0.8f, new SKColor(70, 70, 70));
        canvas.DrawLine(Left, lineY, Right, lineY, rule);
    }

    public static void DrawFooter(SKCanvas canvas, int pageNumber, int pageCount, DocumentRenderContext context)
    {
        using var rule = Stroke(0.75f, new SKColor(70, 70, 70));
        using var company = Paint(6.5f, Bold);
        using var label = Paint(6.5f, Bold);
        using var text = Paint(6.5f, Regular);
        using var page = Paint(8f, Regular, new SKColor(90, 90, 90));

        canvas.DrawLine(Left, FooterLineY, Right, FooterLineY, rule);

        const float y = 770f;
        const float lineStep = 10.5f;
        DrawText(canvas, context.CompanyName, Left + 2f, y, company);
        DrawText(canvas, context.Street, Left + 2f, y + lineStep, text);
        DrawText(canvas, context.PostalCity, Left + 2f, y + lineStep * 2f, text);
        DrawText(canvas, context.Country, Left + 2f, y + lineStep * 3f, text);

        if (context.Bank is not null)
        {
            DrawMeta(canvas, "Bank Name:", context.Bank?.Name ?? string.Empty, 286f, 359f, y, label, text);
            DrawMeta(canvas, "Bank Address:", context.Bank?.Address ?? string.Empty, 286f, 359f, y + lineStep, label, text);
            DrawMeta(canvas, "Bank Account:", context.Bank?.AccountNumber ?? string.Empty, 286f, 359f, y + lineStep * 2f, label, text);
            DrawMeta(canvas, "Swift Code:", context.Bank?.SwiftCode ?? string.Empty, 286f, 359f, y + lineStep * 3f, label, text);
        }

        CenterText(canvas, $"Page {pageNumber} of {pageCount}", PageWidth / 2f, 826f, page);
    }

    public static void DrawContinuedOnNextPage(SKCanvas canvas, float y)
    {
        using var notice = Paint(7f, Italic, new SKColor(90, 90, 90));
        RightText(canvas, "Continued on next page", Right, y, notice);
    }

    public static SKPaint Paint(float size, SKTypeface typeface, SKColor? color = null)
        => new()
        {
            IsAntialias = true,
            TextSize = size,
            Typeface = typeface,
            Color = color ?? SKColors.Black
        };

    public static SKPaint Stroke(float width, SKColor color)
        => new()
        {
            IsAntialias = true,
            StrokeWidth = width,
            Color = color,
            Style = SKPaintStyle.Stroke
        };

    /// <summary>
    /// Draw text with per-glyph fallback. Skia's PDF canvas does not automatically
    /// fall back to another font when the selected typeface lacks a glyph.
    /// </summary>
    public static void DrawText(SKCanvas canvas, string? text, float x, float baseline, SKPaint paint)
    {
        var value = text ?? string.Empty;
        if (value.Length == 0)
            return;

        var currentX = x;
        foreach (var run in BuildFontRuns(value, paint))
        {
            using var runPaint = CopyPaint(paint, run.Typeface);
            canvas.DrawText(run.Text, currentX, baseline, runPaint);
            currentX += runPaint.MeasureText(run.Text);
        }
    }

    public static float MeasureText(string? text, SKPaint paint)
    {
        var value = text ?? string.Empty;
        var width = 0f;
        foreach (var run in BuildFontRuns(value, paint))
        {
            using var runPaint = CopyPaint(paint, run.Typeface);
            width += runPaint.MeasureText(run.Text);
        }
        return width;
    }

    public static void RightText(SKCanvas canvas, string? text, float rightX, float baseline, SKPaint paint)
    {
        var value = text ?? string.Empty;
        DrawText(canvas, value, rightX - MeasureText(value, paint), baseline, paint);
    }

    public static void CenterText(SKCanvas canvas, string? text, float centerX, float baseline, SKPaint paint)
    {
        var value = text ?? string.Empty;
        DrawText(canvas, value, centerX - MeasureText(value, paint) / 2f, baseline, paint);
    }

    private static void DrawOfficialLogo(SKCanvas canvas, float x, float y, DocumentRenderContext context)
    {
        var bytes = context.GetLogoBytes();
        if (bytes is null) return;
        using var bitmap = SKBitmap.Decode(bytes)
            ?? throw new InvalidOperationException("The company logo asset could not be decoded.");
        using var paint = new SKPaint
        {
            IsAntialias = true,
            FilterQuality = SKFilterQuality.High
        };

        var width = Math.Min(132f, 32f * bitmap.Width / bitmap.Height);
        var height = width * bitmap.Height / bitmap.Width;
        canvas.DrawBitmap(bitmap, SKRect.Create(x, y, width, height), paint);
    }

    private static void DrawMeta(
        SKCanvas canvas,
        string label,
        string value,
        float labelX,
        float valueX,
        float y,
        SKPaint labelPaint,
        SKPaint valuePaint)
    {
        DrawText(canvas, label, labelX, y, labelPaint);
        DrawText(canvas, value, valueX, y, valuePaint);
    }

    private static IEnumerable<FontRun> BuildFontRuns(string text, SKPaint paint)
    {
        var latin = paint.Typeface ?? Regular;
        var builder = new StringBuilder();
        SKTypeface? currentTypeface = null;

        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = rune.ToString();
            // Keep Western text in the reviewed Latin face, and only load the
            // fixed CJK companion for missing glyphs. Noto has no italic CJK
            // face; Chinese text in an italic run uses regular Noto.
            var typeface = latin.ContainsGlyphs(glyph)
                ? latin
                : DocumentFontAssets.CjkFor(latin);
            // A missing glyph in both bundled families retains Skia's
            // deterministic missing-glyph behavior instead of host font lookup.
            if (currentTypeface is not null && !ReferenceEquals(typeface, currentTypeface))
            {
                yield return new FontRun(builder.ToString(), currentTypeface);
                builder.Clear();
            }

            currentTypeface = typeface;
            builder.Append(glyph);
        }

        if (builder.Length > 0 && currentTypeface is not null)
            yield return new FontRun(builder.ToString(), currentTypeface);
    }

    private static SKPaint CopyPaint(SKPaint source, SKTypeface typeface)
        => new()
        {
            IsAntialias = source.IsAntialias,
            TextSize = source.TextSize,
            Typeface = typeface,
            Color = source.Color,
            Style = source.Style
        };

    private sealed record FontRun(string Text, SKTypeface Typeface);
}
