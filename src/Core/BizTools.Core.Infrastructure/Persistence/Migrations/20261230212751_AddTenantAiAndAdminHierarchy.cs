using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BizTools.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantAiAndAdminHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                schema: "core",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "tenant_ai_settings",
                schema: "core",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    EncryptedApiKey = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    ApiKeyLast4 = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Model = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    BaseUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    IsChatEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AllowSharedPlatformAi = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedByEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenant_ai_settings", x => x.TenantId);
                    table.ForeignKey(
                        name: "FK_tenant_ai_settings_tenants_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "core",
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_users_CreatedByUserId",
                schema: "core",
                table: "users",
                column: "CreatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tenant_ai_settings",
                schema: "core");

            migrationBuilder.DropIndex(
                name: "IX_users_CreatedByUserId",
                schema: "core",
                table: "users");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                schema: "core",
                table: "users");
        }
    }
}
