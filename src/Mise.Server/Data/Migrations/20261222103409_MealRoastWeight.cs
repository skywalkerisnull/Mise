using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261222103409_MealRoastWeight : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "doneness",
            table: "meal_entries",
            type: "smallint",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "weight_grams",
            table: "meal_entries",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<short>(
            name: "doneness",
            table: "cook_session_dishes",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<int>(
            name: "weight_grams",
            table: "cook_session_dishes",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_roast",
            table: "meal_entries",
            sql: "(weight_grams IS NULL OR weight_grams BETWEEN 100 AND 15000) AND (doneness IS NULL OR doneness BETWEEN 0 AND 5)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_roast",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "doneness",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "weight_grams",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "doneness",
            table: "cook_session_dishes");

        migrationBuilder.DropColumn(
            name: "weight_grams",
            table: "cook_session_dishes");
    }
}
