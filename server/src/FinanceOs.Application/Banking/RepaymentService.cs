using FinanceOs.Application.Common;
using FinanceOs.Domain;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Banking;

/// <param name="TransactionId">The payment to be paid back; leave out to write one in by hand.</param>
/// <param name="Amount">Leave out for the whole payment.</param>
public sealed record RepaymentRequest(
    long? TransactionId, string? Person, decimal? Amount, string? What, string? Note, string? Currency, DateOnly? On);

public sealed record RepaymentPaidRequest(bool Paid);

public sealed record RepaymentDto(
    Guid Id, long? TransactionId, string Person, decimal Amount, string Currency, string What, string Note, DateOnly On, DateOnly? PaidOn);

/// <summary>Who owes the owner money. A list to remember by: marking one paid never touches a balance.</summary>
public sealed class RepaymentService(
    IPortfolioStore portfolios, IBankingStore store, PortfolioService portfolioService, IChangeNotifier notifier, TimeProvider clock)
{
    public const int Max = 1_000;

    public async Task<IReadOnlyList<RepaymentDto>> ListAsync(string ownerId, CancellationToken ct)
    {
        await portfolioService.EnsurePortfolioAsync(ownerId, ct);
        var pid = (await portfolios.GetIdAsync(ownerId, ct))!.Value;
        return (await store.GetRepaymentsAsync(pid, ct)).OrderBy(r => r.PaidOn is not null).ThenByDescending(r => r.PaidOn ?? r.On).Select(ToDto).ToList();
    }

    public async Task<Result<RepaymentDto>> AddAsync(Actor actor, RepaymentRequest r, CancellationToken ct)
    {
        await portfolioService.EnsurePortfolioAsync(actor.OwnerId, ct);
        var pid = (await portfolios.GetIdAsync(actor.OwnerId, ct))!.Value;
        var all = await store.GetRepaymentsAsync(pid, ct);
        if (all.Count >= Max) return Result<RepaymentDto>.Invalid("person", "That list is full. Delete some that were paid back.");
        Repayment made;
        try
        {
            if (r.TransactionId is { } id)
            {
                var tx = await store.GetTransactionAsync(pid, id, ct);
                if (tx is null) return Result<RepaymentDto>.NotFound();
                if (all.Any(x => x.TransactionId == id)) return Result<RepaymentDto>.Conflict("This payment is already on your list.");
                var account = await store.GetAccountAsync(pid, tx.AccountId, ct);
                made = Repayment.ForPayment(tx, account?.Currency ?? Currency.NGN, r.Person, r.Amount, r.Note);
            }
            else
            {
                if (!Wire.TryCurrency(r.Currency, out var currency)) return Result<RepaymentDto>.Invalid("currency", "Currency must be NGN or USD.");
                made = Repayment.ByHand(pid, currency, r.Person, r.Amount, r.What, r.Note, r.On ?? Today());
            }
        }
        catch (DomainException ex)
        {
            return Result<RepaymentDto>.Invalid(ex.Field, ex.Message);
        }

        store.Add(made);
        return await SaveAsync(actor, pid, ToDto(made), $"{made.Person} will pay back {Money(made)} for {made.What}", ct);
    }

    public async Task<Result<RepaymentDto>> UpdateAsync(Actor actor, Guid id, RepaymentRequest r, CancellationToken ct)
    {
        var (pid, item) = await FindAsync(actor.OwnerId, id, ct);
        if (item is null) return Result<RepaymentDto>.NotFound();
        try
        {
            item.Set(r.Person, r.Amount ?? item.Amount, r.Note);
        }
        catch (DomainException ex)
        {
            return Result<RepaymentDto>.Invalid(ex.Field, ex.Message);
        }

        return await SaveAsync(actor, pid, ToDto(item), $"Changed what {item.Person} owes to {Money(item)}", ct);
    }

    public async Task<Result<RepaymentDto>> MarkAsync(Actor actor, Guid id, bool paid, CancellationToken ct)
    {
        var (pid, item) = await FindAsync(actor.OwnerId, id, ct);
        if (item is null) return Result<RepaymentDto>.NotFound();
        item.MarkPaid(paid ? Today() : null);
        return await SaveAsync(actor, pid, ToDto(item),
            paid ? $"{item.Person} paid back {Money(item)} for {item.What}" : $"{item.Person} still owes {Money(item)} for {item.What}", ct);
    }

    public async Task<Result<bool>> RemoveAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var (pid, item) = await FindAsync(actor.OwnerId, id, ct);
        if (item is null) return Result<bool>.NotFound();
        store.Remove(item);
        return await SaveAsync(actor, pid, true, $"Took {item.What} off what {item.Person} owes", ct);
    }

    private async Task<(Guid Pid, Repayment? Item)> FindAsync(string ownerId, Guid id, CancellationToken ct) =>
        await portfolios.GetIdAsync(ownerId, ct) is { } pid
            ? (pid, (await store.GetRepaymentsAsync(pid, ct)).FirstOrDefault(r => r.Id == id))
            : (Guid.Empty, null);

    private async Task<Result<T>> SaveAsync<T>(Actor actor, Guid pid, T value, string said, CancellationToken ct)
    {
        portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, said));
        await store.SaveChangesAsync(ct);
        notifier.PublishBanking(actor.OwnerId);
        return Result<T>.Ok(value);
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private static string Money(Repayment r) => FormattableString.Invariant($"{(r.Currency == Currency.USD ? "$" : "₦")}{r.Amount:N2}");

    private static RepaymentDto ToDto(Repayment r) => new(
        r.Id, r.TransactionId, r.Person, r.Amount, r.Currency.ToString(), r.What, r.Note, r.On, r.PaidOn);
}
