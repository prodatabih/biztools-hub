using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BizTools.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantStatutoryHeaderFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccountantLicenseNumber",
                schema: "core",
                table: "tenants",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccountantName",
                schema: "core",
                table: "tenants",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ActivityCodeKd",
                schema: "core",
                table: "tenants",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccountNumber",
                schema: "core",
                table: "tenants",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DirectorName",
                schema: "core",
                table: "tenants",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Municipality",
                schema: "core",
                table: "tenants",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RegistrationNumberMb",
                schema: "core",
                table: "tenants",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccountantLicenseNumber",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "AccountantName",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "ActivityCodeKd",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "BankAccountNumber",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "DirectorName",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "Municipality",
                schema: "core",
                table: "tenants");

            migrationBuilder.DropColumn(
                name: "RegistrationNumberMb",
                schema: "core",
                table: "tenants");
        }
    }
}
