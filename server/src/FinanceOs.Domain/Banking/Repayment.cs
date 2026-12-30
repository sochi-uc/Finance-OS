using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Domain.Banking;

/// <summary>
/// Money someone should pay back: usually a payment made for them, or a loan written in by hand. It keeps its own
/// copy of what it was for, so it outlives the payment it came from. It never changes a balance or a transaction.
/// </summary>
public sealed class Repayment
{
    public const int PersonMax = 60;
    public const int TextMax = 160;

    private Repayment() { }

    public Guid Id { get; private set; }
    public Guid PortfolioId { get; private set; }

    /// <summary>The payment it came from. Null when written in by hand, or when that payment is gone.</summary>
    public long? TransactionId { get; private set; }
    public BankTransaction? Transaction { get; private set; }

    public string Person { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public Currency Currency { get; private set; }

    /// <summary>What it was for.</summary>
    public string What { get; private set; } = string.Empty;
    public string Note { get; private set; } = string.Empty;

    /// <summary>The day the money went out.</summary>
    public DateOnly On { get; private set; }

    /// <summary>The day it came back; null while it is still owed.</summary>
    public DateOnly? PaidOn { get; private set; }

    public static Repayment ForPayment(BankTransaction payment, Currency currency, string? person, decimal? amount, string? note)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (payment.Amount >= 0) throw new DomainException("transactionId", "Only money that went out can be paid back.");
        var r = new Repayment
        {
            Id = Guid.CreateVersion7(), PortfolioId = payment.PortfolioId, TransactionId = payment.Id, Transaction = payment,
            Currency = currency, On = payment.PostedOn, What = Text(payment.Counterparty, TextMax),
        };
        if (amount > -payment.Amount) throw new DomainException("amount", "That is more than the payment was.");
        r.Set(person, amount ?? -payment.Amount, note);
        return r;
    }

    public static Repayment ByHand(Guid portfolioId, Currency currency, string? person, decimal? amount, string? what, string? note, DateOnly on)
    {
        var r = new Repayment { Id = Guid.CreateVersion7(), PortfolioId = portfolioId, Currency = currency, On = on, What = Text(what, TextMax) };
        if (r.What.Length == 0) throw new DomainException("what", "Say what it was for.");
        r.Set(person, amount ?? 0, note);
        return r;
    }

    public void Set(string? person, decimal amount, string? note)
    {
        var name = Text(person, PersonMax);
        if (name.Length == 0) throw new DomainException("person", "Who is paying you back?");
        if (amount <= 0) throw new DomainException("amount", "Enter how much is owed.");
        if (amount > Rules.AmountMax) throw new DomainException("amount", "Value is too large.");
        Person = name;
        Amount = Rules.Money(amount);
        Note = Text(note, TextMax);
    }

    public void MarkPaid(DateOnly? on) => PaidOn = on;

    /// <summary>A statement replaced the emailed line this came from; follow the new one.</summary>
    public void MoveTo(BankTransaction payment)
    {
        TransactionId = null;
        Transaction = payment;
    }

    private static string Text(string? raw, int max)
    {
        var t = string.Join(' ', (raw ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= max ? t : t[..max];
    }
}
