using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261217193400_MealPlans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "meal_entries",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                slot = table.Column<short>(type: "smallint", nullable: false),
                recipe_id = table.Column<Guid>(type: "uuid", nullable: false),
                servings = table.Column<int>(type: "integer", nullable: false),
                status = table.Column<short>(type: "smallint", nullable: false),
                created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_meal_entries", x => x.id);
                table.CheckConstraint("ck_meal_entries_servings", "servings BETWEEN 1 AND 100");
                table.CheckConstraint("ck_meal_entries_slot", "slot BETWEEN 1 AND 3");
                table.CheckConstraint("ck_meal_entries_status", "status BETWEEN 1 AND 2");
                table.ForeignKey(
                    name: "FK_meal_entries_recipes_recipe_id",
                    column: x => x.recipe_id,
                    principalTable: "recipes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "shopping_checks",
            columns: table => new
            {
                week_start = table.Column<DateOnly>(type: "date", nullable: false),
                item_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shopping_checks", x => new { x.week_start, x.item_key });
            });

        migrationBuilder.CreateTable(
            name: "meal_votes",
            columns: table => new
            {
                entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                voter_subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                voter_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_meal_votes", x => new { x.entry_id, x.voter_subject });
                table.ForeignKey(
                    name: "FK_meal_votes_meal_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "meal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_date_slot",
            table: "meal_entries",
            columns: new[] { "date", "slot" });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_recipe_id",
            table: "meal_entries",
            column: "recipe_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "meal_votes");

        migrationBuilder.DropTable(
            name: "shopping_checks");

        migrationBuilder.DropTable(
            name: "meal_entries");
    }
}
