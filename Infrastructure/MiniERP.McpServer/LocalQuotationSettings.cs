using System.Text.Json;
using MiniERP.ApplicationLayer.Services;

namespace MiniERP.McpServer;

// Read the same fields and precedence as the desktop AppSettingsService.
// Reload for each scope so rate/terms changes invalidate a reviewed quote.
internal static class LocalQuotationSettings
{
    private sealed class Settings
    {
        public Settings() { }
        public decimal? CnyPerUsd { get; set; }
        public int DefaultValidityDays { get; set; } = 30;
        public QuotationPolicy? QuotationPolicy { get; set; }
    }

    public static QuotationPolicy Load(string directory)
    {
        var path = Path.Combine(directory, "settings.json");
        var settings = File.Exists(path)
            ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))
                ?? throw new InvalidOperationException("Invalid settings.json.")
            : new Settings();
        var policy = (settings.QuotationPolicy ?? new QuotationPolicy()) with
        {
            CnyPerUsd = settings.CnyPerUsd is > 0m ? settings.CnyPerUsd : null,
            DefaultValidityDays = QuotationRules.NormalizeValidityDays(settings.DefaultValidityDays)
        };
        policy.Validate();
        return policy;
    }
}
