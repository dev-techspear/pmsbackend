using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMcpIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "mcp_idempotency_keys",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TokenId = table.Column<int>(type: "int", nullable: false),
                    Key = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ResultPayload = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mcp_idempotency_keys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_mcp_idempotency_keys_personal_access_tokens_TokenId",
                        column: x => x.TokenId,
                        principalSchema: "pms",
                        principalTable: "personal_access_tokens",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_mcp_idempotency_keys_TokenId",
                schema: "pms",
                table: "mcp_idempotency_keys",
                column: "TokenId");

            migrationBuilder.CreateIndex(
                name: "IX_mcp_idempotency_keys_TokenId_Key",
                schema: "pms",
                table: "mcp_idempotency_keys",
                columns: new[] { "TokenId", "Key" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mcp_idempotency_keys",
                schema: "pms");
        }
    }
}
