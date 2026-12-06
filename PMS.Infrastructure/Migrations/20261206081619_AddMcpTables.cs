using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMcpTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "personal_access_tokens",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Prefix = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Scopes = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_personal_access_tokens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_personal_access_tokens_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "pms",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "mcp_audit_logs",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TokenId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    ToolName = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    ArgumentsRedacted = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mcp_audit_logs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_mcp_audit_logs_personal_access_tokens_TokenId",
                        column: x => x.TokenId,
                        principalSchema: "pms",
                        principalTable: "personal_access_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_mcp_audit_logs_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "pms",
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "mcp_usage_daily",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TokenId = table.Column<int>(type: "int", nullable: false),
                    UsageDate = table.Column<DateOnly>(type: "date", nullable: false),
                    WriteCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mcp_usage_daily", x => x.Id);
                    table.ForeignKey(
                        name: "FK_mcp_usage_daily_personal_access_tokens_TokenId",
                        column: x => x.TokenId,
                        principalSchema: "pms",
                        principalTable: "personal_access_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mcp_audit_logs_TokenId",
                schema: "pms",
                table: "mcp_audit_logs",
                column: "TokenId");

            migrationBuilder.CreateIndex(
                name: "IX_mcp_audit_logs_TokenId_CreatedAt",
                schema: "pms",
                table: "mcp_audit_logs",
                columns: new[] { "TokenId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_mcp_audit_logs_UserId",
                schema: "pms",
                table: "mcp_audit_logs",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_mcp_usage_daily_TokenId",
                schema: "pms",
                table: "mcp_usage_daily",
                column: "TokenId");

            migrationBuilder.CreateIndex(
                name: "IX_mcp_usage_daily_TokenId_UsageDate",
                schema: "pms",
                table: "mcp_usage_daily",
                columns: new[] { "TokenId", "UsageDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_personal_access_tokens_TokenHash",
                schema: "pms",
                table: "personal_access_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_personal_access_tokens_UserId",
                schema: "pms",
                table: "personal_access_tokens",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_personal_access_tokens_UserId_RevokedAt",
                schema: "pms",
                table: "personal_access_tokens",
                columns: new[] { "UserId", "RevokedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mcp_audit_logs",
                schema: "pms");

            migrationBuilder.DropTable(
                name: "mcp_usage_daily",
                schema: "pms");

            migrationBuilder.DropTable(
                name: "personal_access_tokens",
                schema: "pms");
        }
    }
}
