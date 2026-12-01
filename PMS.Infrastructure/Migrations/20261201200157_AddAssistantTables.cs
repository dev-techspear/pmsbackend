using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PMS.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assistant_sessions",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastActivityAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_sessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assistant_sessions_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "pms",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_messages",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SessionId = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResponseType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DataJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_messages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assistant_messages_assistant_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "pms",
                        principalTable: "assistant_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assistant_pending_operations",
                schema: "pms",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SessionId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    FormType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ConsumedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assistant_pending_operations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assistant_pending_operations_assistant_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "pms",
                        principalTable: "assistant_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_assistant_pending_operations_users_UserId",
                        column: x => x.UserId,
                        principalSchema: "pms",
                        principalTable: "users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_messages_SessionId",
                schema: "pms",
                table: "assistant_messages",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_messages_SessionId_CreatedAt",
                schema: "pms",
                table: "assistant_messages",
                columns: new[] { "SessionId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_assistant_pending_operations_SessionId",
                schema: "pms",
                table: "assistant_pending_operations",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_pending_operations_UserId",
                schema: "pms",
                table: "assistant_pending_operations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_sessions_UserId",
                schema: "pms",
                table: "assistant_sessions",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_assistant_sessions_UserId_LastActivityAt",
                schema: "pms",
                table: "assistant_sessions",
                columns: new[] { "UserId", "LastActivityAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assistant_messages",
                schema: "pms");

            migrationBuilder.DropTable(
                name: "assistant_pending_operations",
                schema: "pms");

            migrationBuilder.DropTable(
                name: "assistant_sessions",
                schema: "pms");
        }
    }
}
