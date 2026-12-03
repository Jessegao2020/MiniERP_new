using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MiniERP.Infrastructure.Data;

#nullable disable

namespace MiniERP.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261203090000_AddCompanyProfile")]
public sealed class AddCompanyProfile : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CompanyProfiles",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                CompanyId = table.Column<Guid>(type: "TEXT", nullable: false),
                Revision = table.Column<int>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Tagline = table.Column<string>(type: "TEXT", nullable: false),
                Street = table.Column<string>(type: "TEXT", nullable: false),
                PostalCode = table.Column<string>(type: "TEXT", nullable: false),
                City = table.Column<string>(type: "TEXT", nullable: false),
                Country = table.Column<string>(type: "TEXT", nullable: false),
                Website = table.Column<string>(type: "TEXT", nullable: false),
                LogoBase64 = table.Column<string>(type: "TEXT", nullable: true),
                ShowLogo = table.Column<bool>(type: "INTEGER", nullable: false),
                ShowBankOnQuotation = table.Column<bool>(type: "INTEGER", nullable: false),
                ShowBankOnProforma = table.Column<bool>(type: "INTEGER", nullable: false),
                ShowBankOnInvoice = table.Column<bool>(type: "INTEGER", nullable: false),
                ShowBankOnContract = table.Column<bool>(type: "INTEGER", nullable: false),
                ShowBankOnPackingList = table.Column<bool>(type: "INTEGER", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CompanyProfiles", x => x.Id);
                table.CheckConstraint("CK_CompanyProfiles_Singleton", "\"Id\" = 1");
            });
        migrationBuilder.CreateTable(
            name: "CompanyBankAccounts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                CompanyProfileId = table.Column<int>(type: "INTEGER", nullable: false),
                Label = table.Column<string>(type: "TEXT", nullable: false),
                Beneficiary = table.Column<string>(type: "TEXT", nullable: false),
                Currency = table.Column<string>(type: "TEXT", nullable: false),
                BankName = table.Column<string>(type: "TEXT", nullable: false),
                BankAddress = table.Column<string>(type: "TEXT", nullable: false),
                AccountNumber = table.Column<string>(type: "TEXT", nullable: false),
                SwiftCode = table.Column<string>(type: "TEXT", nullable: false),
                IntermediaryBank = table.Column<string>(type: "TEXT", nullable: false),
                IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CompanyBankAccounts", x => x.Id);
                table.ForeignKey("FK_CompanyBankAccounts_CompanyProfiles_CompanyProfileId",
                    x => x.CompanyProfileId, "CompanyProfiles", "Id", onDelete: ReferentialAction.Cascade);
            });
        migrationBuilder.CreateIndex("IX_CompanyBankAccounts_CompanyProfileId", "CompanyBankAccounts", "CompanyProfileId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("CompanyBankAccounts");
        migrationBuilder.DropTable("CompanyProfiles");
    }
}
