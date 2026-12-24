namespace FinanceOs.Domain.Banking;

/// <summary>
/// Audit record of one statement upload: the period it covered, the totals the bank printed, what was added,
/// and whether the lines added up to those totals. The file itself and any password are never stored.
/// </summary>
public sealed class StatementImport
{
    public const int IssuesMax = 2_000;

    private StatementImport() { }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid PortfolioId { get; private set; }
    public DateTimeOffset At { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public DateOnly PeriodFrom { get; private set; }
    public DateOnly PeriodTo { get; private set; }
    public decimal Opening { get; private set; }
    public decimal Closing { get; private set; }
    public decimal TotalIn { get; private set; }
    public decimal TotalOut { get; private set; }
    public int Lines { get; private set; }
    public int Added { get; private set; }
    public int Skipped { get; private set; }

    /// <summary>True when every line, the running balance and the printed totals agree.</summary>
    public bool Verified { get; private set; }

    public string Issues { get; private set; } = string.Empty;

    public static StatementImport Create(Account account, DateTimeOffset at, string source, DateOnly from, DateOnly to,
        decimal opening, decimal closing, decimal totalIn, decimal totalOut, int lines, IReadOnlyList<string> issues)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(issues);
        if (to < from) throw new DomainException("file", "The statement period ends before it starts.");
        var text = string.Join('\n', issues);
        return new StatementImport
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            PortfolioId = account.PortfolioId,
            At = at,
            Source = source.Length > 40 ? source[..40] : source,
            PeriodFrom = from,
            PeriodTo = to,
            Opening = opening,
            Closing = closing,
            TotalIn = totalIn,
            TotalOut = totalOut,
            Lines = lines,
            Verified = issues.Count == 0,
            Issues = text.Length > IssuesMax ? text[..IssuesMax] : text,
        };
    }

    public void Record(int added, int skipped)
    {
        Added = added;
        Skipped = skipped;
    }
}
