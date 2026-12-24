using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Mail;

/// <summary>
/// The banks' own sending addresses. Only these exact addresses are ever read, and only when Google confirms the
/// bank's domain really sent the message; everything else in the inbox is never opened.
/// </summary>
/// <param name="AlertSearch">Extra Gmail search words, for a bank that sends adverts from its alert address.</param>
/// <param name="Words">How an account at this bank is usually named; used to pick it without asking.</param>
public sealed record BankMail(
    MailBank Bank, string Key, string Name, string Domain, string AlertFrom, string AlertSearch, string? StatementFrom, string StatementSearch,
    string PasswordHint, IReadOnlyList<string> Words)
{
    public static readonly IReadOnlyList<BankMail> All =
    [
        new(MailBank.Uba, "uba", "UBA", "ubagroup.com", "uba.alert@ubagroup.com", "", "uba.estatement@ubagroup.com", "has:attachment",
            "UBA sets this for your e-statements.", ["UBA", "UNITED BANK FOR AFRICA"]),
        new(MailBank.Access, "access", "Access Bank", "accessbankplc.com", "no_reply@accessbankplc.com", "", "noreply@accessbankplc.com",
            "subject:statement has:attachment", "Access uses your first (default) account number.", ["ACCESS"]),
        new(MailBank.Opay, "opay", "OPay", "opay-nigeria.com", "no-reply@opay-nigeria.com", "subject:\"Transfer Successful\"", null, "", "", ["OPAY"]),
    ];

    public static BankMail Of(MailBank bank) => All.First(b => b.Bank == bank);
    public static BankMail? Find(string key) => All.FirstOrDefault(b => b.Key == key);

    /// <summary>The one bank account or wallet that carries this bank's name, or null when there are none or several.</summary>
    public Account? Pick(IEnumerable<Account> accounts)
    {
        var mine = accounts.Where(a => a.Kind is AccountKind.Bank or AccountKind.Wallet && Words.Any(w => Named(a, w))).Take(2).ToList();
        return mine.Count == 1 ? mine[0] : null;
    }

    private static bool Named(Account a, string word) =>
        $" {Categoriser.Key(a.Institution)} {Categoriser.Key(a.Name)} ".Contains($" {word} ", StringComparison.Ordinal);
}
