using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZenShop.Data.Migrations
{
    /// <summary>
    /// Timestamps become JST wall-clock values without a zone, as in production.
    /// The conversion is explicit: a plain type change would use the session time zone (UTC in the container)
    /// and shift every value by 9 hours.
    /// </summary>
    public partial class JstTimestamps : Migration
    {
        private static readonly (string Table, string Column)[] Columns =
        [
            ("item", "listed_at"), ("item", "updated_at"), ("item", "closed_at"), ("shop_state", "simulated_now"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column) in Columns)
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ALTER COLUMN {column} TYPE timestamp without time zone
                    USING {column} AT TIME ZONE 'Asia/Tokyo';
                    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column) in Columns)
                migrationBuilder.Sql($"""
                    ALTER TABLE {table} ALTER COLUMN {column} TYPE timestamp with time zone
                    USING {column} AT TIME ZONE 'Asia/Tokyo';
                    """);
        }
    }
}
