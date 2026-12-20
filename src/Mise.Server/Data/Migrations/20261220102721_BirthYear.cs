using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261220102721_BirthYear : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_people_age",
            table: "people");

        migrationBuilder.RenameColumn(
            name: "age",
            table: "people",
            newName: "birth_year");

        // The ages typed so far become the year they were born, counted from when each was last saved.
        migrationBuilder.Sql("UPDATE people SET birth_year = extract(year FROM updated_at AT TIME ZONE 'Australia/Brisbane')::smallint - birth_year WHERE birth_year IS NOT NULL;");

        migrationBuilder.AddCheckConstraint(
            name: "ck_people_birth_year",
            table: "people",
            sql: "birth_year IS NULL OR birth_year BETWEEN 1900 AND 2200");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_people_birth_year",
            table: "people");

        migrationBuilder.RenameColumn(
            name: "birth_year",
            table: "people",
            newName: "age");

        migrationBuilder.Sql("UPDATE people SET age = least(greatest(extract(year FROM now())::smallint - age, 0), 120) WHERE age IS NOT NULL;");

        migrationBuilder.AddCheckConstraint(
            name: "ck_people_age",
            table: "people",
            sql: "age IS NULL OR age BETWEEN 0 AND 120");
    }
}
