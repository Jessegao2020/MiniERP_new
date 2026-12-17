namespace MiniERP.Desktop.Infrastructure;

internal static class AppDataPaths
{
    public static string GetDataDirectory()
    {
        // Allow the demo desktop to explicitly open the same isolated databases as MCP.
        var overridePath = Environment.GetEnvironmentVariable("MINIERP_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            var explicitDirectory = Path.GetFullPath(overridePath);
            if (!File.Exists(Path.Combine(explicitDirectory, "erp.db")) ||
                !File.Exists(Path.Combine(explicitDirectory, "catalog.db")))
                throw new InvalidOperationException("MINIERP_DATA_DIR must contain initialized erp.db and catalog.db.");
            return explicitDirectory;
        }
        var basePath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(basePath))
            basePath = AppContext.BaseDirectory;

        var dataDirectory = Path.Combine(basePath, "MiniERP");
        Directory.CreateDirectory(dataDirectory);
        return dataDirectory;
    }

    public static string GetDatabasePath()
        => Path.Combine(GetDataDirectory(), "erp.db");

    public static string GetCatalogDatabasePath()
        => Path.Combine(GetDataDirectory(), "catalog.db");

    public static string GetSettingsPath()
        => Path.Combine(GetDataDirectory(), "settings.json");
}
