using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261221104601_StepHeat : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "appliance",
            table: "recipe_steps",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<int>(
            name: "celsius",
            table: "recipe_steps",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_recipe_steps_heat",
            table: "recipe_steps",
            sql: "appliance BETWEEN 0 AND 2 AND (celsius = 0 OR (appliance > 0 AND celsius BETWEEN 30 AND 300))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_recipe_steps_heat",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "appliance",
            table: "recipe_steps");

        migrationBuilder.DropColumn(
            name: "celsius",
            table: "recipe_steps");
    }
}
