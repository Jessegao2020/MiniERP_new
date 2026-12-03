using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MiniERP.Infrastructure.Data;

#nullable disable

namespace MiniERP.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261203150000_AddCompanySnapshots")]
public sealed class AddCompanySnapshots : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CompanyBrandAssets",
            columns: table => new
            {
                Hash = table.Column<string>(type: "TEXT", nullable: false),
                LogoBase64 = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_CompanyBrandAssets", x => x.Hash));
        migrationBuilder.AddColumn<string>(name: "CompanySnapshotJson", table: "Quotations", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(name: "CompanySnapshotJson", table: "Invoices", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(name: "CompanySnapshotJson", table: "Contracts", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(name: "CompanySnapshotJson", table: "PackingLists", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // SQLite supports dropping these non-indexed nullable columns directly.
        // No table rebuild or changes to existing keys/relationships are needed.
        migrationBuilder.Sql("ALTER TABLE \"Quotations\" DROP COLUMN \"CompanySnapshotJson\"");
        migrationBuilder.Sql("ALTER TABLE \"Invoices\" DROP COLUMN \"CompanySnapshotJson\"");
        migrationBuilder.Sql("ALTER TABLE \"Contracts\" DROP COLUMN \"CompanySnapshotJson\"");
        migrationBuilder.Sql("ALTER TABLE \"PackingLists\" DROP COLUMN \"CompanySnapshotJson\"");
        migrationBuilder.DropTable("CompanyBrandAssets");
    }
}
