using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218151600_AbsencesAndVoters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "person_id",
            table: "meal_votes",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "absences",
            columns: table => new
            {
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                slot = table.Column<short>(type: "smallint", nullable: false),
                note = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_absences", x => new { x.person_id, x.date, x.slot });
                table.CheckConstraint("ck_absences_slot", "slot BETWEEN 1 AND 3");
                table.ForeignKey(
                    name: "FK_absences_people_person_id",
                    column: x => x.person_id,
                    principalTable: "people",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_meal_votes_person_id",
            table: "meal_votes",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_absences_date_slot",
            table: "absences",
            columns: new[] { "date", "slot" });

        migrationBuilder.AddForeignKey(
            name: "FK_meal_votes_people_person_id",
            table: "meal_votes",
            column: "person_id",
            principalTable: "people",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_meal_votes_people_person_id",
            table: "meal_votes");

        migrationBuilder.DropTable(
            name: "absences");

        migrationBuilder.DropIndex(
            name: "IX_meal_votes_person_id",
            table: "meal_votes");

        migrationBuilder.DropColumn(
            name: "person_id",
            table: "meal_votes");
    }
}
