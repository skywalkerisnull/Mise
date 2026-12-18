using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218122721_MealKindsAndTakeaway : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "kind",
            table: "meal_entries",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<Guid>(
            name: "leftovers_of_entry_id",
            table: "meal_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "note",
            table: "meal_entries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<Guid>(
            name: "takeaway_place_id",
            table: "meal_entries",
            type: "uuid",
            nullable: true);

        // Every existing entry is a recipe or a freezer meal; the default only exists to add the column.
        // Recipe meals are deleted with their recipe, so a null recipe_id is a freezer meal whose batch is gone.
        migrationBuilder.Sql("UPDATE meal_entries SET kind = CASE WHEN freezer_batch_id IS NOT NULL OR recipe_id IS NULL THEN 2 ELSE 1 END;");
        migrationBuilder.Sql("ALTER TABLE meal_entries ALTER COLUMN kind DROP DEFAULT;");

        migrationBuilder.CreateTable(
            name: "takeaway_places",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                name_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                menu_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_takeaway_places", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_leftovers_of_entry_id",
            table: "meal_entries",
            column: "leftovers_of_entry_id");

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_takeaway_place_id",
            table: "meal_entries",
            column: "takeaway_place_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_extra_kind",
            table: "meal_entries",
            sql: "kind = 1 OR extra_to_freeze = 0");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries",
            sql: "kind BETWEEN 1 AND 4");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries",
            sql: "(kind = 1 AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 2 AND recipe_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 3 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 4 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL)");

        migrationBuilder.CreateIndex(
            name: "IX_takeaway_places_name_key",
            table: "takeaway_places",
            column: "name_key",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_meal_entries_meal_entries_leftovers_of_entry_id",
            table: "meal_entries",
            column: "leftovers_of_entry_id",
            principalTable: "meal_entries",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);

        migrationBuilder.AddForeignKey(
            name: "FK_meal_entries_takeaway_places_takeaway_place_id",
            table: "meal_entries",
            column: "takeaway_place_id",
            principalTable: "takeaway_places",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_meal_entries_meal_entries_leftovers_of_entry_id",
            table: "meal_entries");

        migrationBuilder.DropForeignKey(
            name: "FK_meal_entries_takeaway_places_takeaway_place_id",
            table: "meal_entries");

        migrationBuilder.DropTable(
            name: "takeaway_places");

        migrationBuilder.DropIndex(
            name: "IX_meal_entries_leftovers_of_entry_id",
            table: "meal_entries");

        migrationBuilder.DropIndex(
            name: "IX_meal_entries_takeaway_place_id",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_extra_kind",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "kind",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "leftovers_of_entry_id",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "note",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "takeaway_place_id",
            table: "meal_entries");
    }
}
