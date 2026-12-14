using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ZenShop.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "seller",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    shop = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_seller", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "shop_state",
                columns: table => new
                {
                    shop = table.Column<short>(type: "smallint", nullable: false),
                    simulated_now = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    next_sku_number = table.Column<long>(type: "bigint", nullable: false),
                    simulated_days = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shop_state", x => x.shop);
                });

            migrationBuilder.CreateTable(
                name: "item",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    seller_id = table.Column<int>(type: "integer", nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<short>(type: "smallint", nullable: false),
                    listed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_item_seller_seller_id",
                        column: x => x.seller_id,
                        principalTable: "seller",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_item_seller_id",
                table: "item",
                column: "seller_id");

            migrationBuilder.CreateIndex(
                name: "ix_item_sku",
                table: "item",
                column: "sku",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_item_status_id",
                table: "item",
                columns: new[] { "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_item_status_listed_at",
                table: "item",
                columns: new[] { "status", "listed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_item_updated_at",
                table: "item",
                column: "updated_at");

            migrationBuilder.CreateIndex(
                name: "ix_seller_shop",
                table: "seller",
                column: "shop");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "item");

            migrationBuilder.DropTable(
                name: "shop_state");

            migrationBuilder.DropTable(
                name: "seller");
        }
    }
}
