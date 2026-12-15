using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZenShop.Data.Migrations
{
    /// <inheritdoc />
    public partial class ListedAtIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_item_listed_at",
                table: "item",
                column: "listed_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_item_listed_at",
                table: "item");
        }
    }
}
