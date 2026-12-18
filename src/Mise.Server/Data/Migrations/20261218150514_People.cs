using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261218150514_People : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "people",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                name_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                role = table.Column<short>(type: "smallint", nullable: false),
                portion = table.Column<decimal>(type: "numeric(3,2)", nullable: false),
                allergies = table.Column<string[]>(type: "text[]", nullable: false),
                dislikes = table.Column<string[]>(type: "text[]", nullable: false),
                avatar_colour = table.Column<short>(type: "smallint", nullable: false),
                age = table.Column<short>(type: "smallint", nullable: true),
                subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                subject_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                claimable_by_name = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_people", x => x.id);
                table.CheckConstraint("ck_people_age", "age IS NULL OR age BETWEEN 0 AND 120");
                table.CheckConstraint("ck_people_avatar_colour", "avatar_colour BETWEEN 1 AND 5");
                table.CheckConstraint("ck_people_portion", "portion IN (0.5, 0.75, 1, 1.5)");
                table.CheckConstraint("ck_people_role", "role BETWEEN 1 AND 2");
            });

        migrationBuilder.CreateIndex(
            name: "IX_people_name_key",
            table: "people",
            column: "name_key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_people_subject",
            table: "people",
            column: "subject",
            unique: true,
            filter: "subject IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "people");
    }
}
