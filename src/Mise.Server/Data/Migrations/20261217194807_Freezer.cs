using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261217194807_Freezer : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "recipe_id",
            table: "meal_entries",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<bool>(
            name: "cooked",
            table: "meal_entries",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "extra_to_freeze",
            table: "meal_entries",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "freezer_batch_id",
            table: "meal_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "title",
            table: "meal_entries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "");

        // Existing entries get the title of their recipe, so they keep a name if it's deleted.
        migrationBuilder.Sql("UPDATE meal_entries m SET title = left(r.title, 200) FROM recipes r WHERE r.id = m.recipe_id;");

        migrationBuilder.CreateTable(
            name: "freezer_batches",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                recipe_id = table.Column<Guid>(type: "uuid", nullable: true),
                portions = table.Column<int>(type: "integer", nullable: false),
                frozen_on = table.Column<DateOnly>(type: "date", nullable: false),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_freezer_batches", x => x.id);
                table.CheckConstraint("ck_freezer_batches_portions", "portions BETWEEN 0 AND 100");
                table.ForeignKey(
                    name: "FK_freezer_batches_recipes_recipe_id",
                    column: x => x.recipe_id,
                    principalTable: "recipes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_freezer_batch_id",
            table: "meal_entries",
            column: "freezer_batch_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_extra_to_freeze",
            table: "meal_entries",
            sql: "extra_to_freeze BETWEEN 0 AND 100");

        migrationBuilder.CreateIndex(
            name: "IX_freezer_batches_frozen_on",
            table: "freezer_batches",
            column: "frozen_on");

        migrationBuilder.CreateIndex(
            name: "IX_freezer_batches_recipe_id",
            table: "freezer_batches",
            column: "recipe_id");

        migrationBuilder.AddForeignKey(
            name: "FK_meal_entries_freezer_batches_freezer_batch_id",
            table: "meal_entries",
            column: "freezer_batch_id",
            principalTable: "freezer_batches",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_meal_entries_freezer_batches_freezer_batch_id",
            table: "meal_entries");

        migrationBuilder.DropTable(
            name: "freezer_batches");

        migrationBuilder.DropIndex(
            name: "IX_meal_entries_freezer_batch_id",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_extra_to_freeze",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "cooked",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "extra_to_freeze",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "freezer_batch_id",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "title",
            table: "meal_entries");

        migrationBuilder.AlterColumn<Guid>(
            name: "recipe_id",
            table: "meal_entries",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
