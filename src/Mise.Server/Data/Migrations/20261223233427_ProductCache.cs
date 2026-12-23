using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Mise.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261223233427_ProductCache : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "product_searches",
            columns: table => new
            {
                words = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                searched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_searches", x => x.words);
            });

        migrationBuilder.CreateTable(
            name: "shop_products",
            columns: table => new
            {
                store = table.Column<short>(type: "smallint", nullable: false),
                stockcode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                brand = table.Column<string>(type: "text", nullable: false),
                title = table.Column<string>(type: "text", nullable: false),
                grocery = table.Column<string>(type: "text", nullable: false),
                size = table.Column<decimal>(type: "numeric", nullable: false),
                unit = table.Column<string>(type: "text", nullable: false),
                price_cents = table.Column<int>(type: "integer", nullable: false),
                barcode = table.Column<string>(type: "text", nullable: false),
                substitute_group = table.Column<string>(type: "text", nullable: false),
                alcohol = table.Column<bool>(type: "boolean", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shop_products", x => new { x.store, x.stockcode });
                table.CheckConstraint("ck_shop_products_store", "store BETWEEN 1 AND 5");
            });

        migrationBuilder.CreateTable(
            name: "product_search_results",
            columns: table => new
            {
                words = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                store = table.Column<short>(type: "smallint", nullable: false),
                stockcode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_product_search_results", x => new { x.words, x.position });
                table.ForeignKey(
                    name: "FK_product_search_results_product_searches_words",
                    column: x => x.words,
                    principalTable: "product_searches",
                    principalColumn: "words",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_product_search_results_shop_products_store_stockcode",
                    columns: x => new { x.store, x.stockcode },
                    principalTable: "shop_products",
                    principalColumns: new[] { "store", "stockcode" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_product_search_results_store_stockcode",
            table: "product_search_results",
            columns: new[] { "store", "stockcode" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "product_search_results");

        migrationBuilder.DropTable(
            name: "product_searches");

        migrationBuilder.DropTable(
            name: "shop_products");
    }
}
