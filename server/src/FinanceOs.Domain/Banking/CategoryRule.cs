namespace FinanceOs.Domain.Banking;

/// <summary>
/// A correction the owner asked to remember: "anything from this counterparty is Food". Checked before
/// the built-in keyword rules, so the system learns the owner's own merchants and people.
/// </summary>
public sealed class CategoryRule
{
    public const int PatternMax = 120;

    private CategoryRule() { }

    public Guid Id { get; private set; }
    public Guid PortfolioId { get; private set; }
    public string Pattern { get; private set; } = string.Empty;
    public SpendCategory Category { get; private set; }

    public static CategoryRule Create(Guid portfolioId, string counterparty, SpendCategory category)
    {
        var pattern = Categoriser.Key(counterparty);
        if (pattern.Length < 3) throw new DomainException("remember", "This transaction has no counterparty name to remember.");
        if (!Enum.IsDefined(category)) throw new DomainException("category", "Unknown category.");
        return new CategoryRule
        {
            Id = Guid.NewGuid(),
            PortfolioId = portfolioId,
            Pattern = pattern.Length > PatternMax ? pattern[..PatternMax] : pattern,
            Category = category,
        };
    }

    public void Retarget(SpendCategory category)
    {
        if (!Enum.IsDefined(category)) throw new DomainException("category", "Unknown category.");
        Category = category;
    }

    public bool Applies(string counterpartyKey) => counterpartyKey.Length > 0 && counterpartyKey == Pattern;
}
