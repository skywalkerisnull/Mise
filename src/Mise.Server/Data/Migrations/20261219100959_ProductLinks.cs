using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261219100959_ProductLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "product_links",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                recipe_id = table.Column<Guid>(type: "uuid", nullable: true),
                ingredient = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ingredient_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                store = table.Column<short>(type: "smallint", nullable: false),
                url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                stockcode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                pack_quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                pack_unit = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                usual = table.Column<bool>(type: "boolean", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_links", x => x.id);
                table.CheckConstraint("ck_product_links_store", "store BETWEEN 1 AND 5");
                table.ForeignKey(
                    name: "FK_product_links_recipes_recipe_id",
                    column: x => x.recipe_id,
                    principalTable: "recipes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_product_links_recipe_id_ingredient_key_store",
            table: "product_links",
            columns: new[] { "recipe_id", "ingredient_key", "store" },
            unique: true,
            filter: "store < 5")
            .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "product_links");
    }
}
