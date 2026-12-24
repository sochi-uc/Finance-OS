using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Banking;

/// <summary>Allow-list mapping between wire strings and banking enums.</summary>
public static class Wire
{
    private static readonly Dictionary<string, SpendCategory> Categories =
        Enum.GetValues<SpendCategory>().ToDictionary(c => Key(c), c => c, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, AccountKind> Kinds =
        Enum.GetValues<AccountKind>().ToDictionary(k => Key(k), k => k, StringComparer.OrdinalIgnoreCase);

    public static string Key(SpendCategory c) => c.ToString().ToLowerInvariant();
    public static string Key(AccountKind k) => k.ToString().ToLowerInvariant();
    public static string Key(CategorySource s) => s.ToString().ToLowerInvariant();

    public static bool TryCategory(string? s, out SpendCategory c) => Categories.TryGetValue(s ?? string.Empty, out c);
    public static bool TryKind(string? s, out AccountKind k) => Kinds.TryGetValue(s ?? string.Empty, out k);

    public static bool TryCurrency(string? s, out Currency c)
    {
        c = Currency.NGN;
        if (string.IsNullOrWhiteSpace(s) || s.Equals("NGN", StringComparison.OrdinalIgnoreCase)) return true;
        if (!s.Equals("USD", StringComparison.OrdinalIgnoreCase)) return false;
        c = Currency.USD;
        return true;
    }

    public static TransactionDto ToDto(BankTransaction t, string accountName) => new(
        t.Id, t.AccountId, accountName, t.PostedOn, t.Narration, t.Counterparty, t.Amount, t.Balance, Key(t.Category), Key(t.CategorySource),
        t.FromAlert);
}
