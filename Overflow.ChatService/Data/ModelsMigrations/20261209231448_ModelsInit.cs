using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Overflow.ChatService.Data.ModelsMigrations;

/// <inheritdoc />
public partial class _20261209231448_ModelsInit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "chat_models",
            columns: table => new
            {
                Id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                DisplayName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ContextWindow = table.Column<int>(type: "integer", nullable: false),
                SupportsTools = table.Column<bool>(type: "boolean", nullable: false),
                Enabled = table.Column<bool>(type: "boolean", nullable: false),
                Visibility = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                UpdatedBy = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Revision = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_chat_models", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "model_pulls",
            columns: table => new
            {
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Completed = table.Column<long>(type: "bigint", nullable: false),
                Total = table.Column<long>(type: "bigint", nullable: false),
                Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_model_pulls", x => x.Name);
            });

        migrationBuilder.CreateIndex(
            name: "IX_chat_models_IsDefault",
            table: "chat_models",
            column: "IsDefault",
            unique: true,
            filter: "\"IsDefault\" = true");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "chat_models");

        migrationBuilder.DropTable(
            name: "model_pulls");
    }
}
