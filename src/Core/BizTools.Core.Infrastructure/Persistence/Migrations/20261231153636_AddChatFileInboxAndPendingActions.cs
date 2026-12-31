using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BizTools.Core.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddChatFileInboxAndPendingActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_chat_pending_actions",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToolName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ToolTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsDestructive = table.Column<bool>(type: "boolean", nullable: false),
                    ArgumentsJson = table.Column<string>(type: "text", nullable: false),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ResultJson = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_chat_pending_actions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ai_chat_pending_actions_ai_chat_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "core",
                        principalTable: "ai_chat_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "chat_upload_tokens",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    PurposeHint = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UploadedFileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConsumedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_upload_tokens", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_uploaded_files",
                schema: "core",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChatSessionId = table.Column<Guid>(type: "uuid", nullable: true),
                    FileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false),
                    UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProcessingSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_uploaded_files", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_chat_pending_actions_SessionId_CreatedAt",
                schema: "core",
                table: "ai_chat_pending_actions",
                columns: new[] { "SessionId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ai_chat_pending_actions_UserId_Status",
                schema: "core",
                table: "ai_chat_pending_actions",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_upload_tokens_ExpiresAt",
                schema: "core",
                table: "chat_upload_tokens",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_chat_upload_tokens_TokenHash",
                schema: "core",
                table: "chat_upload_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_uploaded_files_ChatSessionId",
                schema: "core",
                table: "chat_uploaded_files",
                column: "ChatSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_uploaded_files_ExpiresAt",
                schema: "core",
                table: "chat_uploaded_files",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_chat_uploaded_files_OwnerUserId_UploadedAt",
                schema: "core",
                table: "chat_uploaded_files",
                columns: new[] { "OwnerUserId", "UploadedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_chat_pending_actions",
                schema: "core");

            migrationBuilder.DropTable(
                name: "chat_upload_tokens",
                schema: "core");

            migrationBuilder.DropTable(
                name: "chat_uploaded_files",
                schema: "core");
        }
    }
}
