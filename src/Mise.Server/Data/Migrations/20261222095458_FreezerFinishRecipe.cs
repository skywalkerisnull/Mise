using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261222095458_FreezerFinishRecipe : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "finish_recipe_id",
            table: "freezer_batches",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_freezer_batches_finish_recipe_id",
            table: "freezer_batches",
            column: "finish_recipe_id");

        migrationBuilder.AddForeignKey(
            name: "FK_freezer_batches_recipes_finish_recipe_id",
            table: "freezer_batches",
            column: "finish_recipe_id",
            principalTable: "recipes",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_freezer_batches_recipes_finish_recipe_id",
            table: "freezer_batches");

        migrationBuilder.DropIndex(
            name: "IX_freezer_batches_finish_recipe_id",
            table: "freezer_batches");

        migrationBuilder.DropColumn(
            name: "finish_recipe_id",
            table: "freezer_batches");
    }
}
