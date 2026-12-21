using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261221111359_IngredientPicks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "pick_group",
            table: "recipe_ingredients",
            type: "character varying(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<bool>(
            name: "picked_by_default",
            table: "recipe_ingredients",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string[]>(
            name: "picks",
            table: "meal_entries",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "picks",
            table: "cook_sessions",
            type: "text[]",
            nullable: true);

        migrationBuilder.AddColumn<string[]>(
            name: "picks",
            table: "cook_session_dishes",
            type: "text[]",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "pick_group",
            table: "recipe_ingredients");

        migrationBuilder.DropColumn(
            name: "picked_by_default",
            table: "recipe_ingredients");

        migrationBuilder.DropColumn(
            name: "picks",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "picks",
            table: "cook_sessions");

        migrationBuilder.DropColumn(
            name: "picks",
            table: "cook_session_dishes");
    }
}
