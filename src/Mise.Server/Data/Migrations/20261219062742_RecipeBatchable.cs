using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261219062742_RecipeBatchable : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "batchable",
            table: "recipes",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "batchable",
            table: "recipes");
    }
}
