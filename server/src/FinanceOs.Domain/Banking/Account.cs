using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Domain.Banking;

/// <summary>
/// A bank account, wallet, broker cash balance or card. Its own small aggregate, referenced from the
/// portfolio by id, so importing hundreds of transactions never loads or locks the portfolio.
/// Only the last few digits of the account number are readable here (<see cref="Mask"/>). When the owner saves the
/// whole number it arrives already sealed by the application layer.
/// </summary>
public sealed class Account
{
    public const int NameMax = 60;
    public const int MaskDigits = 4;
    public const int SealedMax = 1_000;

    private Account() { }

    public Guid Id { get; private set; }
    public Guid PortfolioId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Institution { get; private set; } = string.Empty;
    public AccountKind Kind { get; private set; }
    public Currency Currency { get; private set; }

    /// <summary>Trailing digits of the account number, e.g. "36". Used to refuse a statement for another account.</summary>
    public string Mask { get; private set; } = string.Empty;

    /// <summary>The whole account number, encrypted; empty when the owner hasn't saved it. For a broker, the CSCS number.</summary>
    public string SealedNumber { get; private set; } = string.Empty;

    /// <summary>A broker's clearing house number (CHN), encrypted; empty when there is none.</summary>
    public string SealedChn { get; private set; } = string.Empty;

    /// <summary>The account to pay into to fund this one (a broker's virtual account), encrypted; empty when there is none.</summary>
    public string SealedDeposit { get; private set; } = string.Empty;

    /// <summary>The bank that paying-in account is with.</summary>
    public string DepositBank { get; private set; } = string.Empty;

    /// <summary>Name printed on statements; transfers to or from it are moves between the owner's own accounts.</summary>
    public string HolderName { get; private set; } = string.Empty;

    public decimal Balance { get; private set; }
    public DateOnly? BalanceAsOf { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public int Version { get; private set; }

    public static Account Create(Guid portfolioId, string? name, string? institution, AccountKind kind, Currency currency,
        string? mask, DateTimeOffset now)
    {
        if (!Enum.IsDefined(currency)) throw new DomainException("currency", "Currency must be NGN or USD.");
        var a = new Account { Id = Guid.NewGuid(), PortfolioId = portfolioId, Currency = currency, CreatedAt = now };
        a.Update(name, institution, kind, mask);
        return a;
    }

    public void Update(string? name, string? institution, AccountKind kind, string? mask)
    {
        if (!Enum.IsDefined(kind)) throw new DomainException("kind", "Unknown account type.");
        Name = Rules.Text(name, NameMax, "name", required: true);
        Institution = Rules.Text(institution, NameMax, "institution");
        Kind = kind;
        Mask = NormaliseMask(mask);
        Version++;
    }

    /// <summary>Keeps the whole number, sealed, and shows its last digits. An empty number forgets it.</summary>
    public void SetNumber(string number, string sealedNumber)
    {
        SealedNumber = number.Length == 0 ? string.Empty : sealedNumber;
        if (number.Length > 0) Mask = NormaliseMask(number);
        Version++;
    }

    public void SetChn(string sealedChn)
    {
        SealedChn = sealedChn;
        Version++;
    }

    public void SetDeposit(string sealedDeposit)
    {
        SealedDeposit = sealedDeposit;
        Version++;
    }

    public void SetDepositBank(string? bank)
    {
        DepositBank = Rules.Text(bank, NameMax, "depositBank");
        Version++;
    }

    /// <summary>An account number as typed or pasted: spaces and dashes go, anything else that isn't a digit is refused.</summary>
    public static string CleanNumber(string raw)
    {
        var s = new string(raw.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (s.Length > 0 && (s.Length is < 6 or > 20 || !s.All(char.IsAsciiDigit)))
            throw new DomainException("number", "An account number is 6 to 20 digits.");
        return s;
    }

    /// <summary>A clearing house number, which mixes letters and digits.</summary>
    public static string CleanChn(string raw)
    {
        var s = new string(raw.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        if (s.Length > 0 && (s.Length is < 6 or > 20 || !s.All(char.IsAsciiLetterOrDigit) || !s.Any(char.IsAsciiDigit)))
            throw new DomainException("chn", "A CHN is 6 to 20 letters and digits.");
        return s;
    }

    /// <summary>Sets the balance by hand, e.g. for a wallet with no statements.</summary>
    public void SetBalance(decimal balance, DateOnly asOf)
    {
        Balance = Rules.Money(Bounded(balance));
        BalanceAsOf = asOf;
        Version++;
    }

    /// <summary>A balance read from a statement. Older statements never overwrite a newer balance.</summary>
    public void Observe(decimal balance, DateOnly asOf)
    {
        if (BalanceAsOf is { } current && asOf < current) return;
        SetBalance(balance, asOf);
    }

    public void LearnHolder(string? holderName)
    {
        if (HolderName.Length > 0 || string.IsNullOrWhiteSpace(holderName)) return;
        HolderName = Rules.Text(holderName, NameMax, "holderName");
    }

    /// <summary>True when a masked number such as "228xxxxx36" could belong to this account.</summary>
    public bool Matches(string? statementMask)
    {
        if (Mask.Length == 0 || string.IsNullOrWhiteSpace(statementMask)) return true;
        // Lined up from the right; anything the bank hid (x, *, .) could be any digit.
        for (var i = 1; i <= Math.Min(Mask.Length, statementMask.Length); i++)
        {
            if (char.IsAsciiDigit(statementMask[^i]) && statementMask[^i] != Mask[^i]) return false;
        }

        return true;
    }

    /// <summary>Takes the visible last digits from the bank's own mask when none were typed.</summary>
    public void LearnMask(string? bankMask)
    {
        if (Mask.Length > 0) return;
        var tail = Tail(bankMask);
        if (tail.Length < 3) return; // two digits would match one account in a hundred
        Mask = NormaliseMask(tail);
        Version++;
    }

    /// <summary>The digits a bank left visible at the end: "169******668" gives "668".</summary>
    public static string Tail(string? bankMask) =>
        new((bankMask ?? string.Empty).Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());

    /// <summary>Keeps at most the last four digits, so the readable part never holds a full account number.</summary>
    public static string NormaliseMask(string? raw)
    {
        var digits = new string((raw ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.Length <= MaskDigits ? digits : digits[^MaskDigits..];
    }

    private static decimal Bounded(decimal v)
    {
        if (Math.Abs(v) > Rules.AmountMax) throw new DomainException("balance", "Value is too large.");
        return v;
    }
}
