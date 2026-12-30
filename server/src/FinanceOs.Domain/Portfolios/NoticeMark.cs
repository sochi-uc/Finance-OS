namespace FinanceOs.Domain.Portfolios;

/// <summary>
/// Remembers that the owner has seen, or put away, one notice. The notices themselves are worked out afresh every
/// time; a key names the thing and its date, so next month's is a new one.
/// </summary>
public sealed class NoticeMark
{
    public const int KeyMax = 120;

    private NoticeMark() { }

    public long Id { get; private set; }
    public Guid PortfolioId { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public DateOnly On { get; private set; }
    public bool Dismissed { get; private set; }

    public static NoticeMark Create(Guid portfolioId, string key, DateOnly on) => new() { PortfolioId = portfolioId, Key = key, On = on };

    public void Dismiss() => Dismissed = true;
}
