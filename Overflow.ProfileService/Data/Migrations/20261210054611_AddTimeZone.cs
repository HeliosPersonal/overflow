using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Overflow.ProfileService.Data.Migrations;

/// <inheritdoc />
public partial class AddTimeZone : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "TimeZone",
            table: "UserProfiles",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "TimeZone",
            table: "UserProfiles");
    }
}
