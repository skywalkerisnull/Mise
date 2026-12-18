using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218173523_StepTimingRules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "minutes_per_kg",
            table: "recipe_steps",
            type: "numeric(6,2)",
            precision: 6,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<int>(
            name: "plus_minutes",
            table: "recipe_steps",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<short>(
            name: "roast_stage",
            table: "recipe_steps",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<short>(
            name: "timing_kind",
            table: "recipe_steps",
            type: "smallint",
            nullable: false,
            defaultValue: (short)1);

        migrationBuilder.AddColumn<int>(
            name: "timing_minutes",
            table: "recipe_steps",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_recipe_steps_timing",
            table: "recipe_steps",
            sql: "timing_kind BETWEEN 1 AND 4 AND (timing_kind <> 2 OR timing_minutes BETWEEN 1 AND 1440) AND (timing_kind <> 3 OR (minutes_per_kg > 0 AND minutes_per_kg <= 600 AND plus_minutes BETWEEN 0 AND 1440)) AND (timing_kind <> 4 OR roast_stage BETWEEN 1 AND 3)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_recipe_steps_timing",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "minutes_per_kg",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "plus_minutes",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "roast_stage",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "timing_kind",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "timing_minutes",
            table: "recipe_steps");
    }
}
