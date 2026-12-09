using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Overflow.ChatService.Data.Migrations;

/// <inheritdoc />
public partial class _20261209212631_AddMessageSources : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<List<string>>(
            name: "SearchQueries",
            table: "Messages",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Sources",
            table: "Messages",
            type: "jsonb",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SearchQueries",
            table: "Messages");

        migrationBuilder.DropColumn(
            name: "Sources",
            table: "Messages");
    }
}
