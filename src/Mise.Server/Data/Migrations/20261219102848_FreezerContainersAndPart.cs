using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261219102848_FreezerContainersAndPart : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "part",
            table: "freezer_batches",
            type: "character varying(100)",
            maxLength: 100,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "portions_per_container",
            table: "freezer_batches",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddCheckConstraint(
            name: "ck_freezer_batches_portions_per_container",
            table: "freezer_batches",
            sql: "portions_per_container BETWEEN 0 AND 100");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_freezer_batches_portions_per_container",
            table: "freezer_batches");

        migrationBuilder.DropColumn(
            name: "part",
            table: "freezer_batches");

        migrationBuilder.DropColumn(
            name: "portions_per_container",
            table: "freezer_batches");
    }
}
