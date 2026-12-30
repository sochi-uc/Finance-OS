using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceOs.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BrokerPayInAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DepositBank",
                table: "Accounts",
                type: "TEXT",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SealedDeposit",
                table: "Accounts",
                type: "TEXT",
                maxLength: 1000,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DepositBank",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "SealedDeposit",
                table: "Accounts");
        }
    }
}
