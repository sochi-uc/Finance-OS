using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceOs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MarketData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoPrices",
                table: "Portfolios",
                type: "INTEGER",
                nullable: false,
                defaultValue: true); // existing portfolios start with automatic prices on, like new ones

            migrationBuilder.CreateTable(
                name: "DailyCloses",
                columns: table => new
                {
                    Market = table.Column<int>(type: "INTEGER", nullable: false),
                    Symbol = table.Column<string>(type: "TEXT", maxLength: 15, nullable: false),
                    Day = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Price = table.Column<decimal>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyCloses", x => new { x.Market, x.Symbol, x.Day });
                });

            migrationBuilder.CreateTable(
                name: "MarketCache",
                columns: table => new
                {
                    Feed = table.Column<int>(type: "INTEGER", nullable: false),
                    Json = table.Column<string>(type: "TEXT", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketCache", x => x.Feed);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyCloses");

            migrationBuilder.DropTable(
                name: "MarketCache");

            migrationBuilder.DropColumn(
                name: "AutoPrices",
                table: "Portfolios");
        }
    }
}
