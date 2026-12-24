using System.Security.Cryptography;
using System.Text;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Domain.Banking;

/// <summary>
/// One movement on an account, as the bank reported it. Append-only: amount, dates and narration never
/// change after import; only the category can be corrected. <see cref="Amount"/> is signed: credits are
/// positive, debits negative.
/// </summary>
public sealed class BankTransaction
{
    public const int NarrationMax = 300;
    public const int CounterpartyMax = 120;

    private BankTransaction() { }

    public long Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid PortfolioId { get; private set; }
    public DateOnly PostedOn { get; private set; }
    public DateOnly ValueOn { get; private set; }
    public string Narration { get; private set; } = string.Empty;
    public string Counterparty { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }

    /// <summary>Running balance printed on the statement, when the source has one.</summary>
    public decimal? Balance { get; private set; }

    public SpendCategory Category { get; private set; }
    public CategorySource CategorySource { get; private set; }

    /// <summary>Stable hash of what the bank printed; makes re-importing an overlapping statement a no-op.</summary>
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>The statement it came from. Null for a line read from an alert email, until a statement confirms it.</summary>
    public Guid? ImportId { get; private set; }
    public bool FromAlert => ImportId is null;

    /// <summary>Stored so the database can filter by direction (SQLite cannot compare decimals).</summary>
    public bool IsCredit { get; private set; }

    public static BankTransaction Create(Account account, DateOnly postedOn, DateOnly valueOn, string? narration, string? counterparty,
        decimal amount, decimal? balance, SpendCategory category, CategorySource source, Guid? importId, int occurrence = 0,
        string? reference = null)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (amount == 0) throw new DomainException("amount", "A transaction must move money.");
        if (Math.Abs(amount) > Rules.AmountMax) throw new DomainException("amount", "Value is too large.");
        var text = Clip(narration, NarrationMax);
        var t = new BankTransaction
        {
            AccountId = account.Id,
            PortfolioId = account.PortfolioId,
            PostedOn = postedOn,
            ValueOn = valueOn,
            Narration = text,
            Counterparty = Clip(counterparty, CounterpartyMax),
            Amount = Rules.Money(amount),
            IsCredit = amount > 0,
            Balance = balance is { } b ? Rules.Money(b) : null,
            Category = category,
            CategorySource = source,
            ImportId = importId,
        };
        t.Fingerprint = FingerprintOf(postedOn, t.Amount, t.Balance, reference is null ? text : $"{text} {reference}", occurrence);
        return t;
    }

    /// <summary>Applies a new category. Rules and learned patterns never replace a choice made by hand.</summary>
    public bool Recategorise(SpendCategory category, CategorySource source)
    {
        if (!Enum.IsDefined(category)) throw new DomainException("category", "Unknown category.");
        if (CategorySource == CategorySource.Manual && source != CategorySource.Manual) return false;
        if (Category == category && CategorySource == source) return false;
        Category = category;
        CategorySource = source;
        return true;
    }

    /// <summary>
    /// Date, amount, balance and the normalised narration identify a statement line. <paramref name="occurrence"/>
    /// separates genuinely identical lines (same day, amount and text, no running balance).
    /// </summary>
    public static string FingerprintOf(DateOnly postedOn, decimal amount, decimal? balance, string narration, int occurrence)
    {
        var norm = new string(narration.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        var key = FormattableString.Invariant($"{postedOn:yyyy-MM-dd}|{amount:0.00}|{balance:0.00}|{norm}|{occurrence}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
    }

    private static string Clip(string? raw, int max)
    {
        var t = string.Join(' ', (raw ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= max ? t : t[..max];
    }
}
