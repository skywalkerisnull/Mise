using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218152620_WhoIsEating : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "portions_taken",
            table: "meal_entries",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "servings_override",
            table: "meal_entries",
            type: "integer",
            nullable: true);

        // Existing meals keep their servings, so lists already bought don't change; a planned freezer meal's
        // servings were the portions it took out of its batch (candidates and skipped meals hold none).
        migrationBuilder.Sql(
            """
            UPDATE meal_entries
            SET servings_override = servings,
                portions_taken = CASE WHEN kind = 2 AND status = 1 THEN servings ELSE 0 END;
            """);

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_servings",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "servings",
            table: "meal_entries");

        migrationBuilder.CreateTable(
            name: "meal_entry_eaters",
            columns: table => new
            {
                entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_meal_entry_eaters", x => new { x.entry_id, x.person_id });
                table.ForeignKey(
                    name: "FK_meal_entry_eaters_meal_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "meal_entries",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_meal_entry_eaters_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_portions_taken",
            table: "meal_entries",
            sql: "portions_taken BETWEEN 0 AND 100");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_servings_override",
            table: "meal_entries",
            sql: "servings_override BETWEEN 1 AND 100");

        migrationBuilder.CreateIndex(
            name: "IX_meal_entry_eaters_person_id",
            table: "meal_entry_eaters",
            column: "person_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "meal_entry_eaters");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_portions_taken",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_servings_override",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "portions_taken",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "servings_override",
            table: "meal_entries");

        migrationBuilder.AddColumn<int>(
            name: "servings",
            table: "meal_entries",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_servings",
            table: "meal_entries",
            sql: "servings BETWEEN 1 AND 100");
    }
}
