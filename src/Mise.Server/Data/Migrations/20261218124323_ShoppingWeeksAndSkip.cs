using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218124323_ShoppingWeeksAndSkip : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_status",
            table: "meal_entries");

        migrationBuilder.AddColumn<DateOnly>(
            name: "moved_from",
            table: "meal_entries",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "reason",
            table: "meal_entries",
            type: "character varying(200)",
            maxLength: 200,
            nullable: false,
            defaultValue: "");

        // Existing meals are bought for in their own week (Saturday start), then the column is required.
        migrationBuilder.AddColumn<DateOnly>(
            name: "shopping_week",
            table: "meal_entries",
            type: "date",
            nullable: true);

        migrationBuilder.Sql("UPDATE meal_entries SET shopping_week = date - ((EXTRACT(DOW FROM date)::int + 1) % 7);");

        migrationBuilder.AlterColumn<DateOnly>(
            name: "shopping_week",
            table: "meal_entries",
            type: "date",
            nullable: false,
            oldClrType: typeof(DateOnly),
            oldType: "date",
            oldNullable: true);

        migrationBuilder.CreateTable(
            name: "shopped_weeks",
            columns: table => new
            {
                week_start = table.Column<DateOnly>(type: "date", nullable: false),
                via = table.Column<short>(type: "smallint", nullable: false),
                shopped_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                shopped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shopped_weeks", x => x.week_start);
                table.CheckConstraint("ck_shopped_weeks_via", "via BETWEEN 1 AND 2");
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_entries_shopping_week",
            table: "meal_entries",
            column: "shopping_week");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_status",
            table: "meal_entries",
            sql: "status BETWEEN 1 AND 3");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "shopped_weeks");

        migrationBuilder.DropIndex(
            name: "IX_meal_entries_shopping_week",
            table: "meal_entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_meal_entries_status",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "moved_from",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "reason",
            table: "meal_entries");

        migrationBuilder.DropColumn(
            name: "shopping_week",
            table: "meal_entries");

        migrationBuilder.AddCheckConstraint(
            name: "ck_meal_entries_status",
            table: "meal_entries",
            sql: "status BETWEEN 1 AND 2");
    }
}
