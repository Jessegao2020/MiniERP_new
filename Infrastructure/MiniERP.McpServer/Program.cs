using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MiniERP.ApplicationLayer.Services;
using MiniERP.Infrastructure;
using MiniERP.McpServer;
using ModelContextProtocol.Server;

if (args.Length == 2 && args[0] == "--seed-demo")
{
    await DemoData.SeedAsync(args[1]);
    return;
}
if (args.Length != 0)
    throw new ArgumentException("Usage: MiniERP.McpServer [--seed-demo NEW_DIRECTORY]");

var writeEnabled = Environment.GetEnvironmentVariable("MINIERP_ENABLE_QUOTATION_WRITE") == "1";
var dataDirectory = Environment.GetEnvironmentVariable("MINIERP_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDirectory))
{
    if (writeEnabled)
        throw new InvalidOperationException("MCP write mode requires an explicit MINIERP_DATA_DIR.");
    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(localAppData))
        throw new InvalidOperationException("Set MINIERP_DATA_DIR to the directory containing erp.db and catalog.db.");
    dataDirectory = Path.Combine(localAppData, "MiniERP");
}

dataDirectory = Path.GetFullPath(dataDirectory);
var erp = ConnectionString(dataDirectory, "erp.db", writeEnabled ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly);
var catalog = ConnectionString(dataDirectory, "catalog.db", SqliteOpenMode.ReadOnly);

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddInfrastructure(erp, catalog);
builder.Services.AddApplication();
var mcp = builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<ReadOnlyTools>();
if (writeEnabled)
{
    var directory = dataDirectory;
    builder.Services.AddScoped<QuotationPolicy>(_ => LocalQuotationSettings.Load(directory));
    builder.Services.AddSingleton(new QuotationSessions(directory));
    builder.Services.AddSingleton<CustomerReviewSessions>();
    mcp.WithTools<QuotationTools>().WithTools<CustomerTools>();
}

using var host = builder.Build();
await host.RunAsync();

static string ConnectionString(string directory, string name, SqliteOpenMode mode)
{
    var path = Path.GetFullPath(Path.Combine(directory, name));
    if (!File.Exists(path))
        throw new FileNotFoundException($"MiniERP database not found: {path}. Start MiniERP first or set MINIERP_DATA_DIR.", path);
    // Never create or migrate databases during MCP startup.
    return new SqliteConnectionStringBuilder
    {
        DataSource = path, Mode = mode, ForeignKeys = true
    }.ToString();
}
