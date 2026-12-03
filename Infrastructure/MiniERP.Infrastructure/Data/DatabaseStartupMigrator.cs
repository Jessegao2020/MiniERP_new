using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MiniERP.Infrastructure.Data;

/// <summary>
/// Orders the old ERP migrations, the verified Article copy, and finally
/// the destructive cleanup. Application callers must use this instead of
/// applying ApplicationDbContext.Migrations directly.
/// </summary>
public static class DatabaseStartupMigrator
{
    public const string LastLegacyMigration = "20261111030000_UniqueQuotationNumber";
    public const string CleanupMigration = "20261119093000_RemoveLegacyArticles";
    public const string CompanyProfileMigration = "20261203090000_AddCompanyProfile";
    public const string CompanySnapshotsMigration = "20261203150000_AddCompanySnapshots";
    public static string CompanySnapshotsBackupPath(string erpPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(erpPath))!, "erp.pre-company-snapshots.db");

    public static string CompanyProfileBackupPath(string erpPath)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(erpPath))!, "erp.pre-company-profile.db");

    private static void BackupDatabase(string erpPath, string backup)
    {
        if (File.Exists(backup)) return;
        var temporary = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var source = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = erpPath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            using (var target = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = temporary, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
                using var command = target.CreateCommand();
                command.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(command.ExecuteScalar() as string, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Company profile upgrade backup failed integrity verification.");
            }
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(temporary, backup);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void Upgrade(
        ApplicationDbContext erp,
        CatalogDbContext catalog,
        string erpPath,
        string catalogPath)
    {
        CatalogDatabaseBootstrapper.BackupLegacyDatabaseBeforeFirstSplit(erpPath, catalogPath);

        var alreadyApplied = erp.Database.GetAppliedMigrations().ToHashSet(StringComparer.Ordinal);
        if (alreadyApplied.Count > 0 && !alreadyApplied.Contains(CompanyProfileMigration))
            BackupDatabase(erpPath, CompanyProfileBackupPath(erpPath));
        if (alreadyApplied.Contains(CompanyProfileMigration) && !alreadyApplied.Contains(CompanySnapshotsMigration))
            BackupDatabase(erpPath, CompanySnapshotsBackupPath(erpPath));

        if (!alreadyApplied.Contains(CleanupMigration) &&
            !alreadyApplied.Contains(LastLegacyMigration))
        {
            // A first-time install or an older ERP database must receive the
            // pre-split schema BEFORE we attempt to copy its Article rows.
            erp.Database.GetService<IMigrator>().Migrate(LastLegacyMigration);
        }

        catalog.Database.Migrate();
        CatalogDatabaseBootstrapper.Initialize(erpPath, catalogPath);

        if (!alreadyApplied.Contains(CleanupMigration))
        {
            CatalogDatabaseBootstrapper.BackupCatalogBeforeLegacyDrop(catalogPath);
            CatalogDatabaseBootstrapper.AuthorizeLegacyArticleRemoval(erpPath, catalogPath);
        }

        erp.Database.Migrate();
    }
}
