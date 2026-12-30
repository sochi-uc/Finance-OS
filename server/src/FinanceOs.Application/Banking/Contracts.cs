namespace FinanceOs.Application.Banking;

// ---------------------------------------------------------------- requests

/// <param name="Number">The whole account number: null keeps the saved one, empty forgets it.</param>
public sealed record AccountRequest(
    string? Name, string? Institution, string? Kind, string? Currency, string? Mask, decimal? Balance, DateOnly? BalanceAsOf,
    string? Number = null, string? Chn = null, string? DepositNumber = null, string? DepositBank = null);

/// <summary>The whole numbers, for the owner to read and copy. Only ever sent to a signed-in browser.</summary>
public sealed record AccountNumberDto(string Number, string Chn, string DepositNumber, string DepositBank);

public sealed record CategoryRequest(string? Category, bool? Remember);

public sealed record TransactionQuery(
    Guid? Account, DateOnly? From, DateOnly? To, string? Category, string? Direction, string? Q, int? Offset, int? Limit);

// ---------------------------------------------------------------- read models

public sealed record AccountDto(
    Guid Id, string Name, string Institution, string Kind, string Currency, string Mask, decimal Balance, DateOnly? BalanceAsOf,
    int Transactions, DateOnly? FirstOn, DateOnly? LastOn, bool HasHolder, bool HasNumber);

public sealed record ImportResultDto(
    Guid ImportId, Guid AccountId, string AccountName, string Source, DateOnly From, DateOnly To, decimal Opening, decimal Closing,
    decimal TotalIn, decimal TotalOut, int Lines, int Added, int Skipped, int Confirmed, bool Verified, IReadOnlyList<string> Issues);

public sealed record TransactionDto(
    long Id, Guid AccountId, string AccountName, DateOnly PostedOn, string Narration, string Counterparty, decimal Amount,
    decimal? Balance, string Category, string CategorySource, bool FromAlert);

public sealed record TransactionPageDto(IReadOnlyList<TransactionDto> Items, int Total, int Offset, int Limit, decimal SumIn, decimal SumOut);

public sealed record RecategoriseResultDto(TransactionDto Transaction, int AlsoUpdated, bool Remembered);

public sealed record ReclassifyResultDto(int Checked, int Changed);

public sealed record CashflowDto(
    string Currency,
    Guid? AccountId,
    DateOnly? From,
    DateOnly? To,
    DateOnly? DataFrom,
    DateOnly? DataTo,
    CashflowTotalsDto Totals,
    IReadOnlyList<MonthFlowDto> Months,
    IReadOnlyList<CategoryFlowDto> Categories,
    IReadOnlyList<RecurringDto> Recurring,
    IReadOnlyList<CounterpartyDto> TopPayees,
    IReadOnlyList<CounterpartyDto> TopPayers,
    FeesDto Fees,
    IReadOnlyList<TransactionDto> Largest,
    IReadOnlyList<BalancePointDto> Balance,
    IReadOnlyList<decimal> WeekdaySpend,
    IReadOnlyList<InsightDto> Insights);

/// <summary>
/// In and Out exclude moves between the owner's own accounts (<see cref="MovedBetweenAccounts"/>).
/// Spending is Out minus money sent to investments.
/// </summary>
public sealed record CashflowTotalsDto(
    decimal In, decimal Out, decimal Net, decimal Spending, decimal Invested, decimal Fees, decimal MovedBetweenAccounts,
    decimal SavingsRatePct, decimal AvgMonthlySpending, int Transactions, int Months);

/// <summary><see cref="HasData"/> is false for a month with no transactions (usually a missing statement); it is left out of averages.</summary>
public sealed record MonthFlowDto(string Month, decimal In, decimal Out, decimal Spending, decimal Net, decimal? Closing, bool HasData);

public sealed record CategoryFlowDto(string Key, string Direction, decimal Amount, int Count, decimal SharePct, decimal LastMonth, decimal PriorAvg);

public sealed record RecurringDto(
    string Counterparty, string Category, decimal Amount, string Cadence, decimal MonthlyCost, int Count, DateOnly LastOn, DateOnly NextOn, bool Active);

public sealed record CounterpartyDto(string Name, string Category, decimal Amount, int Count);

public sealed record FeesDto(decimal Total, int Count, IReadOnlyList<FeeLineDto> Breakdown);

public sealed record FeeLineDto(string Label, decimal Amount, int Count);

public sealed record BalancePointDto(DateOnly On, decimal Value);

/// <summary>A plain-language finding. Tone is good, warn or info.</summary>
public sealed record InsightDto(string Tone, string Title, string Body);

public sealed record ReconcileDto(
    IReadOnlyList<AccountHealthDto> Accounts,
    CashCheckDto Ngn,
    CashCheckDto Usd,
    IReadOnlyList<CheckDto> Checks,
    IReadOnlyList<ImportDto> Imports);

public sealed record AccountHealthDto(
    Guid Id, string Name, string Institution, string Currency, decimal Balance, DateOnly? BalanceAsOf, int Imports, int Unverified,
    DateOnly? CoverageFrom, DateOnly? CoverageTo, IReadOnlyList<string> MissingMonths, IReadOnlyList<ChainBreakDto> ChainBreaks);

public sealed record ChainBreakDto(DateOnly On, decimal Expected, decimal Actual);

public sealed record CashCheckDto(decimal InFinanceOs, decimal InAccounts, decimal Difference, int Accounts);

public sealed record CheckDto(string Status, string Title, string Detail);

public sealed record ImportDto(
    Guid Id, Guid AccountId, string AccountName, DateTimeOffset At, string Source, DateOnly From, DateOnly To, int Added, int Skipped,
    bool Verified, string Issues);
