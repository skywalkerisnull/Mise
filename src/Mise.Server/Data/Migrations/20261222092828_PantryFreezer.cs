using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261222092828_PantryFreezer : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_pantry_items_location",
            table: "pantry_items");

        migrationBuilder.AddCheckConstraint(
            name: "ck_pantry_items_location",
            table: "pantry_items",
            sql: "location BETWEEN 1 AND 4");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_pantry_items_location",
            table: "pantry_items");

        migrationBuilder.AddCheckConstraint(
            name: "ck_pantry_items_location",
            table: "pantry_items",
            sql: "location BETWEEN 1 AND 3");
    }
}
