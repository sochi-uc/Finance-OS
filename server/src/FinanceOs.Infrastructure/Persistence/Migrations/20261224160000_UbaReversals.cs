using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceOs.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// UBA reversal alerts used to be skipped and "REV/" lines filed as plain transfers. This looks at the skipped
    /// alerts again and relabels the lines, leaving any category the owner chose. No table changes.
    /// </summary>
    public partial class UbaReversals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Bank 0 = UBA, Kind 0 = alert, Outcome 7 = unreadable, 0 = look at it again
            migrationBuilder.Sql("UPDATE MailMessages SET Outcome = 0, Detail = '' WHERE Bank = 0 AND Kind = 0 AND Outcome = 7;");
            // Category 11 = transfer, 15 = refund; CategorySource 0 = decided by a rule
            migrationBuilder.Sql("UPDATE BankTransactions SET Category = 15 WHERE Category = 11 AND CategorySource = 0 AND IsCredit = 1 AND Narration LIKE 'REV/%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: both changes are what a fresh read would produce.
        }
    }
}
