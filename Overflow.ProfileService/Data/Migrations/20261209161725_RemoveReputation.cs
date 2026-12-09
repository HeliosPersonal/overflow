using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Overflow.ProfileService.Data.Migrations;

/// <inheritdoc />
public partial class RemoveReputation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Reputation",
            table: "UserProfiles");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Reputation",
            table: "UserProfiles",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }
}
