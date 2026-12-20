using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261220103910_SavedMeals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "saved_meals",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                name_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_saved_meals", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "saved_meal_dishes",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                saved_meal_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<short>(type: "smallint", nullable: false),
                recipe_id = table.Column<Guid>(type: "uuid", nullable: true),
                title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                course = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_saved_meal_dishes", x => x.id);
                table.CheckConstraint("ck_saved_meal_dishes_course", "course BETWEEN 0 AND 5");
                table.ForeignKey(
                    name: "FK_saved_meal_dishes_recipes_recipe_id",
                    column: x => x.recipe_id,
                    principalTable: "recipes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_saved_meal_dishes_saved_meals_saved_meal_id",
                    column: x => x.saved_meal_id,
                    principalTable: "saved_meals",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_saved_meal_dishes_recipe_id",
            table: "saved_meal_dishes",
            column: "recipe_id");

        migrationBuilder.CreateIndex(
            name: "IX_saved_meal_dishes_saved_meal_id",
            table: "saved_meal_dishes",
            column: "saved_meal_id");

        migrationBuilder.CreateIndex(
            name: "IX_saved_meals_name_key",
            table: "saved_meals",
            column: "name_key",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "saved_meal_dishes");

        migrationBuilder.DropTable(
            name: "saved_meals");
    }
}
