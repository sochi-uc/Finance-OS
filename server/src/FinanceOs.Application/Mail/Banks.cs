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
    /// <summary>The bank's own rule for turning an account number into its statement password, where it has one.</summary>
    public Func<string, string?>? Password { get; init; }
    public bool Broker { get; init; }

    public static readonly IReadOnlyList<BankMail> All =
    [
        new(MailBank.Uba, "uba", "UBA", "ubagroup.com", "uba.alert@ubagroup.com", "", "uba.estatement@ubagroup.com", "has:attachment",
            "UBA uses the five hidden digits in the middle of your account number.", ["UBA", "UNITED BANK FOR AFRICA"])
            { Password = n => n.Length == 10 ? n[3..8] : null },
        new(MailBank.Access, "access", "Access Bank", "accessbankplc.com", "no_reply@accessbankplc.com", "", "noreply@accessbankplc.com",
            "subject:statement has:attachment", "Access uses your first (default) account number.", ["ACCESS"]) { Password = n => n },
        new(MailBank.Opay, "opay", "OPay", "opay-nigeria.com", "no-reply@opay-nigeria.com", "subject:\"Transfer Successful\"", null, "", "", ["OPAY"]),
        new(MailBank.Bamboo, "bamboo", "Bamboo", "mg.investbamboo.com", "notifications@mg.investbamboo.com", "subject:\"Wallet Deposit Completed\"", null, "", "", ["BAMBOO"])
            { Broker = true },
    ];

    public static BankMail Of(MailBank bank) => All.First(b => b.Bank == bank);
    public static BankMail? Find(string key) => All.FirstOrDefault(b => b.Key == key);

    /// <summary>The one account that carries this bank's name, or null when there are none or several.</summary>
    public Account? Pick(IEnumerable<Account> accounts)
    {
        var mine = accounts.Where(a => (Broker ? a.Kind == AccountKind.Broker : a.Kind is AccountKind.Bank or AccountKind.Wallet) && Words.Any(w => Named(a, w))).Take(2).ToList();
        return mine.Count == 1 ? mine[0] : null;
    }

    /// <summary>The statement password for this account, worked out from its number; null when the bank has no such rule.</summary>
    public static string? PasswordFor(Account account, string number) =>
        All.FirstOrDefault(b => b.Password is not null && b.Pick([account]) is not null)?.Password!(number);

    private static bool Named(Account a, string word) =>
        $" {Categoriser.Key(a.Institution)} {Categoriser.Key(a.Name)} ".Contains($" {word} ", StringComparison.Ordinal);
}
