using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261220100913_DishesAndCourses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_slot",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_absences_slot",
            table: "absences");

        migrationBuilder.AddColumn<short>(
            name: "course",
            table: "recipes",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<short>(
            name: "course",
            table: "meal_entries",
            type: "smallint",
            nullable: false,
            defaultValue: (short)0);

        migrationBuilder.AddColumn<Guid>(
            name: "with_entry_id",
            table: "meal_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_recipes_course",
            table: "recipes",
            sql: "course BETWEEN 0 AND 5");

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_with_entry_id",
            table: "meal_entries",
            column: "with_entry_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_course",
            table: "meal_entries",
            sql: "course BETWEEN 0 AND 5");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries",
            sql: "kind BETWEEN 1 AND 5");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries",
            sql: "(kind = 1 AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 2 AND recipe_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 3 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 4 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL) OR (kind = 5 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_slot",
            table: "meal_entries",
            sql: "slot BETWEEN 1 AND 5");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_with",
            table: "meal_entries",
            sql: "with_entry_id IS NULL OR with_entry_id <> id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_absences_slot",
            table: "absences",
            sql: "slot BETWEEN 1 AND 5");

        migrationBuilder.AddForeignKey(
            name: "FK_meal_entries_meal_entries_with_entry_id",
            table: "meal_entries",
            column: "with_entry_id",
            principalTable: "meal_entries",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_meal_entries_meal_entries_with_entry_id",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_recipes_course",
            table: "recipes");

        migrationBuilder.DropIndex(
            name: "IX_meal_entries_with_entry_id",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_course",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_slot",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_with",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_absences_slot",
            table: "absences");

        migrationBuilder.DropColumn(
            name: "course",
            table: "recipes");

        migrationBuilder.DropColumn(
            name: "course",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "with_entry_id",
            table: "meal_entries");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind",
            table: "meal_entries",
            sql: "kind BETWEEN 1 AND 4");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_kind_link",
            table: "meal_entries",
            sql: "(kind = 1 AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 2 AND recipe_id IS NULL AND leftovers_of_entry_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 3 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND takeaway_place_id IS NULL) OR (kind = 4 AND recipe_id IS NULL AND freezer_batch_id IS NULL AND leftovers_of_entry_id IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_slot",
            table: "meal_entries",
            sql: "slot BETWEEN 1 AND 3");

        migrationBuilder.AddCheckConstraint(
            name: "ck_absences_slot",
            table: "absences",
            sql: "slot BETWEEN 1 AND 3");
    }
}
