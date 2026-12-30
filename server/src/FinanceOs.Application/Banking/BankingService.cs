using FinanceOs.Application.Common;
using FinanceOs.Application.Mail;
using FinanceOs.Domain;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Banking;

/// <summary>
/// Use cases for accounts, statement imports and the Card view. Imports run one pipeline:
/// pick a reader → translate the file → verify it against itself → check it belongs to this account →
/// categorise → skip lines already stored → save lines, import record, balance and activity atomically →
/// notify open sessions.
/// </summary>
public sealed class BankingService(
    IPortfolioStore portfolios,
    IBankingStore store,
    IEnumerable<IStatementReader> readers,
    IChangeNotifier notifier,
    PortfolioService portfolioService,
    ISecretBox box,
    IMailStore mail,
    IMailChecker checker,
    TimeProvider clock)
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxAccounts = 50;
    private const int MaxLinesPerStatement = 5_000;
    private const int MaxAnalysisRows = 50_000;
    private const int AlertDays = StatementMatcher.Days;
    private static readonly TimeSpan ParseTimeout = TimeSpan.FromSeconds(20);

    // Bulkhead: statement parsing is CPU-heavy; at most two run at once, the rest are told to retry.
    private static readonly SemaphoreSlim ImportGate = new(2, 2);

    // ------------------------------------------------------------------ accounts

    public async Task<IReadOnlyList<AccountDto>> ListAccountsAsync(string ownerId, CancellationToken ct)
    {
        var pid = await PortfolioIdAsync(ownerId, ct);
        var accounts = await store.GetAccountsAsync(pid, ct);
        var stats = await store.GetAccountStatsAsync(pid, ct);
        return accounts.Select(a => ToDto(a, stats.GetValueOrDefault(a.Id))).ToList();
    }

    public async Task<Result<AccountDto>> CreateAccountAsync(Actor actor, AccountRequest r, CancellationToken ct)
    {
        if (!Wire.TryKind(r.Kind ?? "bank", out var kind)) return Result<AccountDto>.Invalid("kind", "Type must be bank, wallet, broker or card.");
        if (!Wire.TryCurrency(r.Currency, out var currency)) return Result<AccountDto>.Invalid("currency", "Currency must be NGN or USD.");
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        if ((await store.GetAccountsAsync(pid, ct)).Count >= MaxAccounts) return Result<AccountDto>.Invalid("name", "Account limit reached.");

        Account account;
        try
        {
            account = Account.Create(pid, r.Name, r.Institution, kind, currency, r.Mask, clock.GetUtcNow());
            SaveNumbers(actor.OwnerId, account, r);
            if (r.Balance is { } b) account.SetBalance(b, r.BalanceAsOf ?? Today());
        }
        catch (DomainException ex)
        {
            return Result<AccountDto>.Invalid(ex.Field, ex.Message);
        }

        store.Add(account);
        portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, $"Added account {account.Name}"));
        return await CommitAsync(actor, ToDto(account, null), ct);
    }

    public async Task<Result<AccountDto>> UpdateAccountAsync(Actor actor, Guid id, AccountRequest r, CancellationToken ct)
    {
        if (!Wire.TryKind(r.Kind ?? "bank", out var kind)) return Result<AccountDto>.Invalid("kind", "Type must be bank, wallet, broker or card.");
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        var account = await store.GetAccountAsync(pid, id, ct);
        if (account is null) return Result<AccountDto>.NotFound();
        try
        {
            account.Update(r.Name, r.Institution, kind, r.Mask);
            SaveNumbers(actor.OwnerId, account, r);
            if (r.Balance is { } b) account.SetBalance(b, r.BalanceAsOf ?? Today());
        }
        catch (DomainException ex)
        {
            return Result<AccountDto>.Invalid(ex.Field, ex.Message);
        }

        portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, $"Updated account {account.Name}"));
        var stats = await store.GetAccountStatsAsync(pid, ct);
        var opens = r.Number is { Length: > 0 } && await RetryStatementsAsync(pid, account, ct);
        var saved = await CommitAsync(actor, ToDto(account, stats.GetValueOrDefault(account.Id)), ct);
        if (saved.IsSuccess && opens) checker.RequestCheck(actor.OwnerId, always: true);
        return saved;
    }

    /// <summary>The whole account number, for the owner's own screen.</summary>
    public async Task<Result<AccountNumberDto>> GetNumberAsync(string ownerId, Guid id, CancellationToken ct)
    {
        var account = await store.GetAccountAsync(await PortfolioIdAsync(ownerId, ct), id, ct);
        return account is null ? Result<AccountNumberDto>.NotFound() : Result<AccountNumberDto>.Ok(new AccountNumberDto(
            box.Open(ownerId, NumberUse(account, "number"), account.SealedNumber) ?? string.Empty,
            box.Open(ownerId, NumberUse(account, "chn"), account.SealedChn) ?? string.Empty,
            box.Open(ownerId, NumberUse(account, "deposit"), account.SealedDeposit) ?? string.Empty,
            account.DepositBank));
    }

    private void SaveNumbers(string ownerId, Account account, AccountRequest r)
    {
        if (r.Number is { } raw)
        {
            var number = Account.CleanNumber(raw);
            account.SetNumber(number, number.Length == 0 ? string.Empty : box.Seal(ownerId, NumberUse(account, "number"), number));
        }

        if (r.Chn is { } rawChn)
        {
            var chn = Account.CleanChn(rawChn);
            account.SetChn(chn.Length == 0 ? string.Empty : box.Seal(ownerId, NumberUse(account, "chn"), chn));
        }

        if (r.DepositNumber is { } rawDeposit)
        {
            var deposit = Account.CleanNumber(rawDeposit);
            account.SetDeposit(deposit.Length == 0 ? string.Empty : box.Seal(ownerId, NumberUse(account, "deposit"), deposit));
        }

        if (r.DepositBank is { } bank) account.SetDepositBank(bank);
    }

    private static string NumberUse(Account a, string what) => $"account-{what}-{a.Id:N}";

    /// <summary>Statements that were waiting for a password may open now that the number is known.</summary>
    private async Task<bool> RetryStatementsAsync(Guid pid, Account account, CancellationToken ct)
    {
        if (await mail.GetAsync(pid, ct) is not { Status: MailLinkStatus.Connected } link) return false;
        var accounts = await store.GetAccountsAsync(pid, ct);
        var any = false;
        foreach (var bank in BankMail.All.Where(b => b.Password is not null && MailSync.Target(link.For(b.Bank), b, accounts)?.Id == account.Id))
        {
            await mail.RetryAsync(pid, bank.Bank, ct);
            any = true;
        }

        return any;
    }

    public async Task<Result<bool>> DeleteAccountAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        var account = await store.GetAccountAsync(pid, id, ct);
        if (account is null) return Result<bool>.NotFound();
        store.Remove(account);
        portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, $"Deleted account {account.Name} and its transactions"));
        return await CommitAsync(actor, true, ct);
    }

    // ------------------------------------------------------------------ statements

    public async Task<Result<ImportResultDto>> ImportStatementAsync(Actor actor, Guid accountId, string fileName, ReadOnlyMemory<byte> content,
        string? password, CancellationToken ct, bool unattended = false)
    {
        if (content.Length == 0) return Result<ImportResultDto>.Invalid("file", "The file is empty.");
        if (content.Length > MaxFileBytes) return Result<ImportResultDto>.Invalid("file", "Statements must be under 10 MB.");
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        var account = await store.GetAccountAsync(pid, accountId, ct);
        if (account is null) return Result<ImportResultDto>.NotFound();

        IStatementReader? reader = null;
        foreach (var candidate in readers)
        {
            if (candidate.CanRead(fileName, content.Span[..Math.Min(content.Length, 1024)]))
            {
                reader = candidate;
                break;
            }
        }

        if (reader is null) return Result<ImportResultDto>.Invalid("file", "Upload a bank statement PDF or a CSV export.");

        if (!await ImportGate.WaitAsync(TimeSpan.Zero, ct))
            return Result<ImportResultDto>.Conflict("Another statement is being imported. Try again in a moment.");
        ParsedStatement parsed;
        try
        {
            var number = box.Open(actor.OwnerId, NumberUse(account, "number"), account.SealedNumber);
            var derived = number is null ? null : BankMail.PasswordFor(account, number);
            parsed = await Task.Run(() => Open(reader, content, password, derived, ct), ct).WaitAsync(ParseTimeout, ct);
        }
        catch (StatementPasswordException ex)
        {
            return Result<ImportResultDto>.Invalid("password", ex.Message);
        }
        catch (StatementFormatException ex)
        {
            return Result<ImportResultDto>.Invalid("file", ex.Message);
        }
        catch (TimeoutException)
        {
            return Result<ImportResultDto>.Invalid("file", "The file took too long to read. Is it a bank statement?");
        }
        finally
        {
            ImportGate.Release();
        }

        if (parsed.Lines.Count > MaxLinesPerStatement) return Result<ImportResultDto>.Invalid("file", "The statement has too many lines to import at once.");
        if (!account.Matches(parsed.AccountMask))
            return Result<ImportResultDto>.Invalid("file", $"This statement is for account {parsed.AccountMask}, not the one ending {account.Mask}.");
        if (parsed.Currency.Length > 0 && !string.Equals(parsed.Currency, account.Currency.ToString(), StringComparison.OrdinalIgnoreCase))
            return Result<ImportResultDto>.Invalid("file", $"This is a {parsed.Currency} statement but {account.Name} is a {account.Currency} account.");

        var issues = StatementVerifier.Verify(parsed);
        if (unattended)
        {
            // Nobody is there to read a warning, so only a statement that adds up is filed without being asked.
            if (issues.Count > 0) return Result<ImportResultDto>.Invalid("file", "It didn't add up, so nothing was saved. Import it by hand to see which lines are off.");

            // Banks send the same statement more than once: one that is already filed isn't filed again.
            var filed = (await store.GetImportsAsync(pid, ct)).FirstOrDefault(i =>
                i.AccountId == account.Id && i.Verified && i.PeriodFrom == parsed.From && i.PeriodTo == parsed.To && i.Closing == parsed.Closing);
            if (filed is not null)
            {
                return Result<ImportResultDto>.Ok(new ImportResultDto(filed.Id, account.Id, account.Name, parsed.Source, parsed.From, parsed.To,
                    parsed.Opening, parsed.Closing, filed.TotalIn, filed.TotalOut, parsed.Lines.Count, 0, parsed.Lines.Count, 0, true, []));
            }
        }

        var now = clock.GetUtcNow();
        StatementImport record;
        try
        {
            account.LearnHolder(parsed.HolderName);
            account.LearnMask(parsed.AccountMask);
            record = StatementImport.Create(account, now, parsed.Source, parsed.From, parsed.To, parsed.Opening, parsed.Closing,
                parsed.Lines.Sum(l => l.Credit), parsed.Lines.Sum(l => l.Debit), parsed.Lines.Count, issues);
        }
        catch (DomainException ex)
        {
            return Result<ImportResultDto>.Invalid("file", ex.Message);
        }

        var rules = await store.GetRulesAsync(pid, ct);
        var holders = (await store.GetAccountsAsync(pid, ct)).Select(a => a.HolderName).Append(account.HolderName)
            .Where(h => h.Length > 0).Distinct().ToList();
        var near = await store.GetRowsAsync(account.Id, parsed.From.AddDays(-AlertDays), parsed.To.AddDays(AlertDays), ct);
        var existing = near.Select(t => t.Fingerprint).ToHashSet(StringComparer.Ordinal);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var added = new List<BankTransaction>();
        var matched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in parsed.Lines)
        {
            if (line.Signed == 0) continue;
            var (category, source) = Categoriser.Classify(line.Narration, line.Counterparty, line.Signed, holders, rules, account.Kind);
            var baseKey = BankTransaction.FingerprintOf(line.PostedOn, line.Signed, line.Balance, line.Narration, 0);
            var occurrence = seen.TryGetValue(baseKey, out var n) ? n + 1 : 0;
            seen[baseKey] = occurrence;
            var tx = BankTransaction.Create(account, line.PostedOn, line.ValueOn, line.Narration, line.Counterparty, line.Signed, line.Balance,
                category, source, record.Id, occurrence);
            if (existing.Add(tx.Fingerprint)) added.Add(tx);
            else matched.Add(tx.Fingerprint);
        }

        var (repeats, confirmed, replaced) = StatementMatcher.Match(added, near.Where(t => !matched.Contains(t.Fingerprint)));
        added.RemoveAll(repeats.Contains);
        // Anyone who was to pay one of these back still is: their entry moves to the statement's own line.
        if (confirmed.Count > 0)
        {
            var owed = (await store.GetRepaymentsAsync(pid, ct)).Where(r => r.TransactionId is not null).ToList();
            foreach (var (alert, line) in replaced)
                owed.FirstOrDefault(r => r.TransactionId == alert.Id)?.MoveTo(line);
        }

        store.RemoveRange(confirmed);

        record.Record(added.Count - confirmed.Count, parsed.Lines.Count - added.Count);
        store.AddRange(added);
        store.Add(record);
        if (account.Kind == AccountKind.Broker && record.Verified)
        {
            var imports = (await store.GetImportsAsync(pid, ct)).Where(i => i.AccountId == account.Id).Append(record);
            var stored = await store.GetRowsAsync(account.Id, DateOnly.MinValue, DateOnly.MaxValue, ct);
            BrokerBalance.Settle(account, imports, stored.Except(confirmed).ToList(), []);
        }
        else
        {
            account.Observe(parsed.Closing, parsed.To);
        }

        portfolios.Append(ActivityEvent.Create(pid, now, actor.Name,
            $"Imported {account.Name} statement {parsed.From:dd MMM} to {parsed.To:dd MMM yyyy}: {record.Added} new, {record.Skipped + confirmed.Count} already there" +
            (issues.Count == 0 ? ", totals verified" : $", {issues.Count} mismatch{(issues.Count == 1 ? "" : "es")}")));

        var dto = new ImportResultDto(record.Id, account.Id, account.Name, parsed.Source, parsed.From, parsed.To, parsed.Opening, parsed.Closing,
            record.TotalIn, record.TotalOut, parsed.Lines.Count, record.Added, record.Skipped, confirmed.Count, record.Verified, issues);
        return await CommitAsync(actor, dto, ct);
    }

    /// <summary>Tries what was typed or saved first, then the password the bank makes out of the account number.</summary>
    private static ParsedStatement Open(IStatementReader reader, ReadOnlyMemory<byte> content, string? password, string? derived, CancellationToken ct)
    {
        try
        {
            return reader.Read(content, password ?? derived, ct);
        }
        catch (StatementPasswordException) when (password is not null && derived is not null && derived != password)
        {
            return reader.Read(content, derived, ct);
        }
    }

    // ------------------------------------------------------------------ transactions

    public async Task<Result<TransactionPageDto>> QueryAsync(string ownerId, TransactionQuery q, CancellationToken ct)
    {
        SpendCategory? category = null;
        if (!string.IsNullOrEmpty(q.Category))
        {
            if (!Wire.TryCategory(q.Category, out var c)) return Result<TransactionPageDto>.Invalid("category", "Unknown category.");
            category = c;
        }

        bool? credits = q.Direction switch
        {
            null or "" or "all" => null,
            "in" => true,
            "out" => false,
            _ => null,
        };
        if (q.Direction is not (null or "" or "all" or "in" or "out")) return Result<TransactionPageDto>.Invalid("direction", "Direction must be in, out or all.");
        var text = q.Q?.Trim();
        if (text is { Length: > 60 }) return Result<TransactionPageDto>.Invalid("q", "Search is limited to 60 characters.");

        var offset = Math.Clamp(q.Offset ?? 0, 0, 1_000_000);
        var limit = Math.Clamp(q.Limit ?? 50, 1, 200);
        var pid = await PortfolioIdAsync(ownerId, ct);
        var names = (await store.GetAccountsAsync(pid, ct)).ToDictionary(a => a.Id, a => a.Name);
        var (items, total, sumIn, sumOut) = await store.QueryAsync(pid,
            new TransactionFilter(q.Account, q.From, q.To, category, credits, string.IsNullOrEmpty(text) ? null : text), offset, limit, ct);
        return Result<TransactionPageDto>.Ok(new TransactionPageDto(
            items.Select(t => Wire.ToDto(t, names.GetValueOrDefault(t.AccountId, ""))).ToList(), total, offset, limit, sumIn, sumOut));
    }

    public async Task<Result<RecategoriseResultDto>> RecategoriseAsync(Actor actor, long id, CategoryRequest r, CancellationToken ct)
    {
        if (!Wire.TryCategory(r.Category, out var category)) return Result<RecategoriseResultDto>.Invalid("category", "Unknown category.");
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        var tx = await store.GetTransactionAsync(pid, id, ct);
        if (tx is null) return Result<RecategoriseResultDto>.NotFound();
        tx.Recategorise(category, CategorySource.Manual);

        var also = 0;
        var remembered = false;
        if (r.Remember == true)
        {
            var key = Categoriser.Key(tx.Counterparty);
            var rules = await store.GetRulesAsync(pid, ct);
            var rule = rules.FirstOrDefault(x => x.Applies(key));
            try
            {
                if (rule is null) store.Add(CategoryRule.Create(pid, tx.Counterparty, category));
                else rule.Retarget(category);
            }
            catch (DomainException ex)
            {
                return Result<RecategoriseResultDto>.Invalid(ex.Field, ex.Message);
            }

            remembered = true;
            foreach (var other in await store.GetByCounterpartyAsync(pid, tx.Counterparty, ct))
            {
                if (other.Id != tx.Id && other.Recategorise(category, CategorySource.Learned)) also++;
            }

            portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name,
                $"Filed {tx.Counterparty} under {CashflowAnalyzer.Label(Wire.Key(category))}" + (also > 0 ? $" ({also + 1} transactions)" : "")));
        }

        var name = (await store.GetAccountAsync(pid, tx.AccountId, ct))?.Name ?? string.Empty;
        return await CommitAsync(actor, new RecategoriseResultDto(Wire.ToDto(tx, name), also, remembered), ct);
    }

    /// <summary>
    /// Re-runs categorisation over stored transactions with the current rules (built-in and remembered),
    /// for example after an update improves the rules. Manual choices are left alone.
    /// </summary>
    public async Task<Result<ReclassifyResultDto>> ReclassifyAsync(Actor actor, CancellationToken ct)
    {
        var pid = await PortfolioIdAsync(actor.OwnerId, ct);
        var accounts = await store.GetAccountsAsync(pid, ct);
        var holders = accounts.Select(a => a.HolderName).Where(h => h.Length > 0).Distinct().ToList();
        var rules = await store.GetRulesAsync(pid, ct);
        var kinds = accounts.ToDictionary(a => a.Id, a => a.Kind);
        var rows = await store.GetForUpdateAsync(pid, MaxAnalysisRows, ct);
        var changed = 0;
        foreach (var t in rows)
        {
            var (category, source) = Categoriser.Classify(t.Narration, t.Counterparty, t.Amount, holders, rules, kinds.GetValueOrDefault(t.AccountId));
            if (t.Recategorise(category, source)) changed++;
        }

        if (changed > 0)
            portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, $"Re-categorised {changed} of {rows.Count} transactions"));
        return await CommitAsync(actor, new ReclassifyResultDto(rows.Count, changed), ct);
    }

    // ------------------------------------------------------------------ read models

    public async Task<Result<CashflowDto>> GetCashflowAsync(string ownerId, Guid? accountId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (from is { } f && to is { } t && t < f) return Result<CashflowDto>.Invalid("to", "The end date is before the start date.");
        var pid = await PortfolioIdAsync(ownerId, ct);
        var accounts = await store.GetAccountsAsync(pid, ct);
        List<Account> scope;
        if (accountId is { } id)
        {
            var account = accounts.FirstOrDefault(a => a.Id == id);
            if (account is null) return Result<CashflowDto>.NotFound();
            scope = [account];
        }
        else
        {
            // Naira accounts only when combining, so amounts in different currencies are never added together.
            // Broker cash is left out: money going there was already counted as invested when it left the bank.
            scope = accounts.Where(a => a.Currency == Currency.NGN && a.Kind != AccountKind.Broker).ToList();
        }

        var rows = scope.Count == 0 ? [] : await store.GetFlowsAsync(pid, scope.Select(a => a.Id).ToList(), from, to, MaxAnalysisRows, ct);
        var currency = scope.Count == 1 ? scope[0].Currency.ToString() : "NGN";
        return Result<CashflowDto>.Ok(CashflowAnalyzer.Analyze(rows, accounts, accountId, from, to, currency));
    }

    public async Task<ReconcileDto> GetReconcileAsync(string ownerId, CancellationToken ct)
    {
        await portfolioService.EnsurePortfolioAsync(ownerId, ct);
        var portfolio = (await portfolios.GetAsync(ownerId, ct))!;
        var accounts = await store.GetAccountsAsync(portfolio.Id, ct);
        var imports = await store.GetImportsAsync(portfolio.Id, ct);
        var rows = accounts.Count == 0 ? [] : await store.GetFlowsAsync(portfolio.Id, accounts.Select(a => a.Id).ToList(), null, null, MaxAnalysisRows, ct);
        return Reconciler.Build(portfolio, accounts, imports, rows);
    }

    // ------------------------------------------------------------------ plumbing

    private async Task<Guid> PortfolioIdAsync(string ownerId, CancellationToken ct)
    {
        if (await portfolios.GetIdAsync(ownerId, ct) is { } id) return id;
        await portfolioService.EnsurePortfolioAsync(ownerId, ct);
        return (await portfolios.GetIdAsync(ownerId, ct))!.Value;
    }

    private async Task<Result<T>> CommitAsync<T>(Actor actor, T value, CancellationToken ct)
    {
        try
        {
            await store.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<T>.Conflict("This account changed in another window. Refresh and try again.");
        }

        notifier.PublishBanking(actor.OwnerId);
        return Result<T>.Ok(value);
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private static AccountDto ToDto(Account a, AccountStats? s) => new(
        a.Id, a.Name, a.Institution, Wire.Key(a.Kind), a.Currency.ToString(), a.Mask, a.Balance, a.BalanceAsOf,
        s?.Count ?? 0, s?.FirstOn, s?.LastOn, a.HolderName.Length > 0, a.SealedNumber.Length > 0 || a.SealedDeposit.Length > 0);
}
