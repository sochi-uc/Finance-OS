namespace FinanceOs.Domain.Banking;

/// <summary>Where money sits outside the investment portfolio.</summary>
public enum AccountKind
{
    Bank = 0,
    Wallet = 1,
    Broker = 2,
    Card = 3,
}

/// <summary>
/// What a bank movement was for. Direction comes from the amount's sign, so <see cref="Transfer"/> reads as
/// "sent to someone" on a debit and "received from someone" on a credit. <see cref="Self"/> is money moved
/// between the owner's own accounts and never counts as spending or income.
/// </summary>
public enum SpendCategory
{
    Other = 0,
    Food = 1,
    Transport = 2,
    Airtime = 3,
    Bills = 4,
    Shopping = 5,
    School = 6,
    Giving = 7,
    Investing = 8,
    Fees = 9,
    Cash = 10,
    Transfer = 11,
    Self = 12,
    Income = 13,
    Dividends = 14,
    Refund = 15,
}

/// <summary>How a category was decided. A manual choice is never overwritten by a rule.</summary>
public enum CategorySource
{
    Rule = 0,
    Learned = 1,
    Manual = 2,
}
