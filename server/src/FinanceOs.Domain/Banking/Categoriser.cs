using System.Text;
using System.Text.RegularExpressions;

namespace FinanceOs.Domain.Banking;

/// <summary>
/// Decides what a bank movement was for, from the narration the bank printed. Order matters: the owner's
/// remembered corrections win, then moves between their own accounts, then fees (which banks word like
/// transfers), then the keyword families. Everything unmatched is a plain transfer or "Other".
/// </summary>
public static partial class Categoriser
{
    // A safety net, not a budget: inputs are capped at 600 characters and these patterns are plain
    // alternations, so real matches take microseconds. 50 ms proved too tight under GC pauses and
    // cold starts (a timeout would mis-file a payment), 1 s still stops a pathological input.
    private const int TimeoutMs = 1000;

    public static (SpendCategory Category, CategorySource Source) Classify(
        string narration, string counterparty, decimal amount, IReadOnlyCollection<string> holderNames, IReadOnlyList<CategoryRule> rules,
        AccountKind kind = AccountKind.Bank)
    {
        ArgumentNullException.ThrowIfNull(holderNames);
        ArgumentNullException.ThrowIfNull(rules);
        var key = Key(counterparty);
        foreach (var rule in rules)
        {
            if (rule.Applies(key)) return (rule.Category, CategorySource.Learned);
        }

        var text = $"{narration} {counterparty}";
        if (kind == AccountKind.Broker) return (ClassifyBroker(text), CategorySource.Rule);
        if (IsOwnName(text, holderNames)) return (SpendCategory.Self, CategorySource.Rule);
        return (amount > 0 ? ClassifyCredit(text) : ClassifyDebit(text), CategorySource.Rule);
    }

    /// <summary>Cash at a broker only arrives from, and returns to, the owner's own accounts; the rest is trading.</summary>
    private static SpendCategory ClassifyBroker(string text)
    {
        if (BrokerFee().IsMatch(text) || Fees().IsMatch(text)) return SpendCategory.Fees;
        if (Dividends().IsMatch(text)) return SpendCategory.Dividends;
        if (Refund().IsMatch(text)) return SpendCategory.Refund;
        return Trade().IsMatch(text) ? SpendCategory.Investing : SpendCategory.Self;
    }

    private static SpendCategory ClassifyCredit(string text)
    {
        if (Dividends().IsMatch(text)) return SpendCategory.Dividends;
        if (Refund().IsMatch(text)) return SpendCategory.Refund;
        if (Income().IsMatch(text)) return SpendCategory.Income;
        return SpendCategory.Transfer;
    }

    private static SpendCategory ClassifyDebit(string text)
    {
        if (Fees().IsMatch(text)) return SpendCategory.Fees;
        if (Cash().IsMatch(text)) return SpendCategory.Cash;
        if (Investing().IsMatch(text)) return SpendCategory.Investing;
        if (Airtime().IsMatch(text)) return SpendCategory.Airtime;
        if (Bills().IsMatch(text)) return SpendCategory.Bills;
        if (Giving().IsMatch(text)) return SpendCategory.Giving;
        if (Food().IsMatch(text)) return SpendCategory.Food;
        if (School().IsMatch(text)) return SpendCategory.School;
        if (Transport().IsMatch(text)) return SpendCategory.Transport;
        if (Shopping().IsMatch(text)) return SpendCategory.Shopping;
        if (TransferWords().IsMatch(text)) return SpendCategory.Transfer;
        return SpendCategory.Other;
    }

    /// <summary>
    /// A move between the owner's own accounts names them: at least two of the holder's names must appear,
    /// so a parent who shares the surname is not mistaken for the owner.
    /// </summary>
    public static bool IsOwnName(string text, IReadOnlyCollection<string> holderNames)
    {
        ArgumentNullException.ThrowIfNull(holderNames);
        var words = Key(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        foreach (var holder in holderNames)
        {
            var parts = Key(holder).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length >= 3).Distinct().ToList();
            if (parts.Count < 2) continue;
            if (parts.Count(words.Contains) >= 2) return true;
        }

        return false;
    }

    /// <summary>Upper-case letters only, single-spaced: the form counterparties are compared in.</summary>
    public static string Key(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var sb = new StringBuilder(raw.Length);
        var space = false;
        foreach (var ch in raw.ToUpperInvariant())
        {
            if (char.IsAsciiLetterUpper(ch))
            {
                sb.Append(ch);
                space = false;
            }
            else if (!space && sb.Length > 0)
            {
                sb.Append(' ');
                space = true;
            }
        }

        return sb.ToString().TrimEnd();
    }

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"\b(?:STAMP\s*DUTY|SMS\s*CHARGE|SMS/SMS|VAT\b|COMMISSION|MAINT(?:ENANCE)?\s*(?:FEE|CHARGE)|ACCOUNT\s*MAINT|CARD\s*(?:MAINT|ISSUANCE|FEE)|TRANSFER\s*FEE|NIP\s*CHARGE|E-?LEVY|EMTL|COT\b|CHARGES?\b|WHT\b|WITHHOLDING)", Opts, TimeoutMs)]
    private static partial Regex Fees();

    [GeneratedRegex(@"\bFEES?\b", Opts, TimeoutMs)]
    private static partial Regex BrokerFee();

    [GeneratedRegex(@"\b(?:TRADE|BUY|SELL|BOUGHT|SOLD|ORDER|SHARES?)\b", Opts, TimeoutMs)]
    private static partial Regex Trade();

    [GeneratedRegex(@"\b(?:ATM|CASH\s*W(?:ITH)?D(?:RAWA)?L|CWDL|WITHDRAWAL|POS\s*TRF|POS\s*TRANSFER)", Opts, TimeoutMs)]
    private static partial Regex Cash();

    [GeneratedRegex(@"\b(?:BAMBOO|RISEVEST|CHAKA|TROVE|COWRYWISE|PIGGYVEST|CARDINALSTONE|MERISTEM|T-?BILL|TREASURY\s*BILL|STOCKBROK|INVEST)", Opts, TimeoutMs)]
    private static partial Regex Investing();

    [GeneratedRegex(@"\b(?:AIRTIME|DATA\b|DATA\s*BUNDLE|MTN|AIRTEL|GLO\b|9MOBILE|VTU|RECHARGE|TOP\s*-?UP)", Opts, TimeoutMs)]
    private static partial Regex Airtime();

    [GeneratedRegex(@"\b(?:DSTV|GOTV|STARTIMES|SPOTIFY|NETFLIX|APPLE\.?COM|ICLOUD|GOOGLE|YOUTUBE|OPENAI|CHATGPT|ANTHROPIC|CLAUDE|MICROSOFT|ADOBE|CANVA|GITHUB|SUBSCRIPTION|ELECTRIC|IKEDC|EKEDC|PHCN|PREPAID\s*METER|DISCO\b|INTERNET|SPECTRANET|STARLINK)|SPOTIF", Opts, TimeoutMs)]
    private static partial Regex Bills();

    [GeneratedRegex(@"\b(?:TITHE|OFFERING|CHURCH|CHAPEL|DONATION|MINISTR|PARTNERSHIP|FIRST\s*FRUIT|SEED\b|WINNERS|LIVING\s*FAITH)", Opts, TimeoutMs)]
    private static partial Regex Giving();

    [GeneratedRegex(@"\b(?:CAFE|CAFETERIA|RESTAURANT|EATERY|FOOD|KITCHEN|SMOOTHIE|CHICKEN|KFC|DOMINO|PIZZA|SHAWARMA|BUKKA|BUKA\b|SUYA|CHOPS|BAKERY|BREAD|ICE\s*CREAM|COLDSTONE|DRINKS|JUICE|YOGHURT|PARFAIT|BURGER|GRILL|LUNCH|DINNER|BREAKFAST|SNACK|CHOW|RICE\b|MEAL|BUTTERY|FRUIT|DELISH|EATS\b|BITES|TREATS|SWEETS|BAKES|PASTR|PROVISION)", Opts, TimeoutMs)]
    private static partial Regex Food();

    [GeneratedRegex(@"\b(?:SCHOOL\s*FEE|TUITION|HOSTEL|UNIVERSITY|EXAM|TEXTBOOK|HANDOUT|PROJECT\s*FEE|SIWES)", Opts, TimeoutMs)]
    private static partial Regex School();

    [GeneratedRegex(@"\b(?:UBER|BOLT|INDRIVE|SHUTTLE|TAXI|CAB\b|BUS\b|RIDE|FUEL|PETROL|FILLING\s*STATION|KEKE|OKADA|TRANSPORT|FLIGHT|AIRLINE|AIR\s*PEACE|IBOM\s*AIR)", Opts, TimeoutMs)]
    private static partial Regex Transport();

    [GeneratedRegex(@"\b(?:SHOPRITE|SPAR\b|JUMIA|KONGA|SUPERMARKET|MART\b|STORE|MARKET|AMAZON|ALIEXPRESS|TEMU|MALL|BOUTIQUE|PHARMACY|POS\s*PUR|POS\b|WEB\s*PUR)", Opts, TimeoutMs)]
    private static partial Regex Shopping();

    [GeneratedRegex(@"\b(?:TNF|TRF|NIP|TRANSFER|MOB/UTO|MOB\b|UTO\b|FIP)", Opts, TimeoutMs)]
    private static partial Regex TransferWords();

    [GeneratedRegex(@"\b(?:DIV\b|DIVIDEND|INTEREST|INT\.?\s*PAID|COUPON)", Opts, TimeoutMs)]
    private static partial Regex Dividends();

    [GeneratedRegex(@"^REV/|\b(?:REVERSAL|RVSL|REFUND|REVERSED)", Opts, TimeoutMs)]
    private static partial Regex Refund();

    [GeneratedRegex(@"\b(?:SALARY|PAYROLL|STIPEND|WAGES|ALLOWANCE|BONUS|HONORARIUM)", Opts, TimeoutMs)]
    private static partial Regex Income();
}
