using FinanceOs.Application.Banking;
using FinanceOs.Application.Common;
using FinanceOs.Domain;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Mail;

/// <summary>
/// One pass over an owner's bank emails. Statements go first because they are the bank's final word; alerts then
/// fill in the days no statement covers yet. Work is saved in small batches, so a restart halfway loses nothing and
/// no message is filed twice.
/// </summary>
public sealed class MailSync(
    IPortfolioStore portfolios, IMailStore mail, IBankingStore banking, BankingService statements, PortfolioService portfolioService,
    IMailbox mailbox, IBankMailReader reader, ISecretBox box, IChangeNotifier notifier, TimeProvider clock)
{
    public const string ActorName = "Gmail";
    private const int LookBackDays = 400;
    private const int OverlapDays = 3; // a late email is still inside the next search
    private const int Batch = 20;
    private const int AtOnce = 8;

    /// <returns>False when there is nothing to do for this owner.</returns>
    public async Task<bool> RunAsync(string ownerId, Action<MailProgress>? progress, CancellationToken ct)
    {
        if (await portfolios.GetIdAsync(ownerId, ct) is not { } pid) return false;
        var link = await mail.GetAsync(pid, ct);
        if (link is null || link.Status != MailLinkStatus.Connected) return false;

        var changed = false;
        try
        {
            var secret = box.Open(ownerId, SecretUse.Client, link.ClientSecret);
            var refresh = box.Open(ownerId, SecretUse.Token, link.RefreshToken);
            if (secret is null || refresh is null) throw new MailAccessException("The saved Google details can't be opened on this server any more. Enter them again.", reconnect: true);

            var token = await mailbox.OpenAsync(new MailApp(link.ClientId, secret), refresh, ct);
            foreach (var bank in BankMail.All)
                changed |= await RunBankAsync(new Pass(ownerId, pid, link, link.For(bank.Bank), bank, token, progress), ct);

            link.Checked(clock.GetUtcNow());
            await banking.SaveChangesAsync(ct);
        }
        catch (MailAccessException ex)
        {
            link.Failed(ex.Message, ex.Reconnect);
            await banking.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            link.Failed("Google didn't answer. The next try is in a few minutes.", needsReconnect: false);
            await banking.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return true; // the owner saved something at the same moment: theirs wins, the next pass carries on from the last batch
        }

        // Every pass, not only when an email moved something: a balance also changes when a statement or an edit does.
        if (link.FollowCash) await FollowCashAsync(ownerId, pid, ct);
        if (changed) notifier.PublishBanking(ownerId);
        return true;
    }

    private sealed record Pass(
        string OwnerId, Guid PortfolioId, MailLink Link, MailBankSetting Setting, BankMail Bank, string Token, Action<MailProgress>? Progress)
    {
        public void Report(int done, int total) => Progress?.Invoke(new MailProgress(Bank.Name, done, total));
    }

    private async Task<bool> RunBankAsync(Pass p, CancellationToken ct)
    {
        if (!p.Setting.Alerts && !p.Setting.Statements) return false;
        var accounts = await banking.GetAccountsAsync(p.PortfolioId, ct);
        var account = Target(p.Setting, p.Bank, accounts);
        if (account is null) return false; // nowhere to file it, so nothing is opened

        var started = clock.GetUtcNow();
        var seen = await mail.SeenAsync(p.PortfolioId, p.Bank.Bank, ct);
        var waiting = await mail.PendingAsync(p.PortfolioId, p.Bank.Bank, ct);
        var changed = false;
        var complete = true;

        if (p.Setting.Statements && p.Bank.StatementFrom is { } statementFrom)
        {
            var since = p.Setting.SyncedTo?.AddDays(-OverlapDays) ?? started.AddDays(-LookBackDays);
            var ids = await mailbox.SearchAsync(p.Token, $"from:{statementFrom} {p.Bank.StatementSearch} after:{since.ToUnixTimeSeconds()}", ct);
            var queue = Queue(waiting, MailKind.Statement, ids, seen);
            var locked = false;
            for (var i = 0; i < queue.Count; i++)
            {
                p.Report(i, queue.Count);
                var (added, done) = await StatementAsync(p, account, queue[i], statementFrom, locked, ct);
                changed |= added;
                complete &= done;
                locked |= done && queue[i].Entry?.Outcome == MailOutcome.Locked;
            }
        }

        if (p.Setting.Alerts)
        {
            var ids = new List<string>();
            foreach (var (from, to) in await WindowsAsync(p, account.Id, started, ct))
            {
                var query = $"from:{p.Bank.AlertFrom} {p.Bank.AlertSearch} after:{from.ToUnixTimeSeconds()}" + (to is { } t ? $" before:{t.ToUnixTimeSeconds()}" : "");
                ids.AddRange(await mailbox.SearchAsync(p.Token, query, ct));
            }

            var queue = Queue(waiting, MailKind.Alert, ids.Distinct(), seen);
            var count = 0;
            for (var i = 0; i < queue.Count; i += Batch)
            {
                p.Report(i, queue.Count);
                count += await AlertsAsync(p, account, queue.Skip(i).Take(Batch).ToList(), ct);
            }

            if (count > 0)
            {
                changed = true;
                portfolios.Append(ActivityEvent.Create(p.PortfolioId, clock.GetUtcNow(), ActorName,
                    $"Added {count} {p.Bank.Name} transaction{(count == 1 ? "" : "s")} from alert emails"));
            }
        }

        if (complete) p.Setting.Reached(started);
        p.Link.Touch();
        await banking.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>The account the owner chose, or the only one at that bank.</summary>
    public static Account? Target(MailBankSetting setting, BankMail bank, IReadOnlyList<Account> accounts) =>
        setting.AccountId is { } id ? accounts.FirstOrDefault(a => a.Id == id) : bank.Pick(accounts);

    // ------------------------------------------------------------------ what to read

    private sealed class Work(string id, MailMessage? entry)
    {
        public string Id { get; } = id;
        public MailMessage? Entry { get; set; } = entry;
    }

    private static List<Work> Queue(IReadOnlyList<MailMessage> waiting, MailKind kind, IEnumerable<string> ids, HashSet<string> seen)
    {
        var queue = waiting.Where(m => m.Kind == kind).OrderBy(m => m.ReceivedAt).Select(m => new Work(m.MessageId, m)).ToList();
        queue.AddRange(ids.Where(id => !seen.Contains(id) && queue.All(w => w.Id != id)).ToList().Select(id => new Work(id, null)));
        return queue;
    }

    /// <summary>First time round, only the stretches no verified statement covers; after that, whatever arrived since.</summary>
    private async Task<IReadOnlyList<(DateTimeOffset From, DateTimeOffset? To)>> WindowsAsync(Pass p, Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        if (p.Setting.SyncedTo is { } at) return [(at.AddDays(-OverlapDays), null)];
        var start = DateOnly.FromDateTime(now.UtcDateTime).AddDays(-LookBackDays);
        var windows = new List<(DateTimeOffset, DateTimeOffset?)>();
        foreach (var i in (await banking.GetImportsAsync(p.PortfolioId, ct)).Where(i => i.AccountId == accountId && i.Verified && i.PeriodTo >= start)
                     .OrderBy(i => i.PeriodFrom))
        {
            if (i.PeriodFrom > start) windows.Add((Utc(start.AddDays(-1)), Utc(i.PeriodFrom.AddDays(2))));
            if (i.PeriodTo > start) start = i.PeriodTo; // the last day itself may have been printed before it ended
        }

        windows.Add((Utc(start.AddDays(-1)), null));
        return windows;
    }

    private static DateTimeOffset Utc(DateOnly d) => new(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private MailMessage Log(Pass p, Work w, MailKind kind, MailItem item)
    {
        if (w.Entry is null) mail.Add(w.Entry = MailMessage.Create(p.PortfolioId, w.Id, p.Bank.Bank, kind, item.ReceivedAt));
        return w.Entry;
    }

    // ------------------------------------------------------------------ statements

    private async Task<(bool Changed, bool Done)> StatementAsync(Pass p, Account account, Work w, string from, bool locked, CancellationToken ct)
    {
        var item = await mailbox.GetAsync(p.Token, w.Id, ct);
        if (item is null) return (false, true);
        var entry = Log(p, w, MailKind.Statement, item);
        var changed = false;
        if (!reader.IsGenuine(item, p.Bank, from))
        {
            entry.Set(MailOutcome.NotTrusted, 0, "Google couldn't confirm the bank sent this, so it was left alone.");
        }
        else if (item.Attachments.FirstOrDefault(a => a.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) is not { } pdf)
        {
            entry.Set(MailOutcome.Unreadable, 0, "There was no PDF attached.");
        }
        else if (pdf.Size > BankingService.MaxFileBytes)
        {
            entry.Set(MailOutcome.Unreadable, 0, "The PDF is over 10 MB.");
        }
        else if (locked)
        {
            entry.Set(MailOutcome.Locked, 0, "Needs the statement password.");
        }
        else
        {
            var password = p.Setting.StatementPassword.Length == 0 ? null : box.Open(p.OwnerId, SecretUse.Statement(p.Bank.Bank), p.Setting.StatementPassword);
            var bytes = await mailbox.DownloadAsync(p.Token, item.Id, pdf, ct);
            var r = await statements.ImportStatementAsync(new Actor(p.OwnerId, ActorName), account.Id, "statement.pdf", bytes, password, ct, unattended: true);
            if (r.Error == ErrorKind.Conflict) return (false, false); // busy: left out of the log so the next pass takes it
            if (r.Value is { } done)
            {
                changed = done.Added + done.Confirmed > 0;
                entry.Set(changed ? MailOutcome.Imported : MailOutcome.Known, done.Added + done.Confirmed,
                    FormattableString.Invariant($"{done.From:d MMM yyyy} to {done.To:d MMM yyyy}"));
            }
            else if (r.Errors is not null && r.Errors.ContainsKey("password"))
            {
                entry.Set(MailOutcome.Locked, 0, password is null && account.SealedNumber.Length == 0 ? "Needs the statement password." : "Neither the saved password nor the account number opened it.");
            }
            else
            {
                var why = r.Errors?.Values.FirstOrDefault()?.FirstOrDefault() ?? "This statement couldn't be read.";
                entry.Set(why.StartsWith("This statement is for account", StringComparison.Ordinal) ? MailOutcome.OtherAccount : MailOutcome.Unreadable, 0, why);
            }
        }

        p.Link.Touch();
        await banking.SaveChangesAsync(ct);
        return (changed, true);
    }

    // ------------------------------------------------------------------ alerts

    private async Task<int> AlertsAsync(Pass p, Account account, IReadOnlyList<Work> batch, CancellationToken ct)
    {
        var items = new MailItem?[batch.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, batch.Count), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct },
            async (i, token) => items[i] = await mailbox.GetAsync(p.Token, batch[i].Id, token));

        var ready = new List<(MailMessage Entry, ParsedAlert Alert, DateTimeOffset At)>();
        for (var i = 0; i < batch.Count; i++)
        {
            if (items[i] is not { } item) continue;
            var entry = Log(p, batch[i], MailKind.Alert, item);
            if (!reader.IsGenuine(item, p.Bank, p.Bank.AlertFrom)) entry.Set(MailOutcome.NotTrusted, 0, "Google couldn't confirm the bank sent this, so it was left alone.");
            else if (reader.ReadAlert(item, p.Bank.Bank) is not { } alert) entry.Set(MailOutcome.Unreadable, 0, "The bank's layout has changed, or this isn't a transaction.");
            else ready.Add((entry, alert, item.ReceivedAt));
        }

        var added = ready.Count == 0 ? 0 : await FileAsync(p, account, ready.OrderBy(r => r.At).ToList(), ct);
        p.Link.Touch();
        await banking.SaveChangesAsync(ct);
        return added;
    }

    private async Task<int> FileAsync(Pass p, Account account, List<(MailMessage Entry, ParsedAlert Alert, DateTimeOffset At)> ready, CancellationToken ct)
    {
        if (account.Mask.Length == 0)
        {
            var tails = ready.Select(r => Account.Tail(r.Alert.AccountMask)).Where(t => t.Length >= 3).Distinct().ToList();
            if (tails.Count > 1)
            {
                foreach (var r in ready) r.Entry.Set(MailOutcome.NoAccount, 0, $"You have more than one {p.Bank.Name} account. Add the last digits to {account.Name}.");
                return 0;
            }

            if (tails.Count == 1) account.LearnMask(tails[0]);
        }

        var min = ready.Min(r => r.Alert.PostedOn).AddDays(-StatementMatcher.Days);
        var max = ready.Max(r => r.Alert.PostedOn).AddDays(StatementMatcher.Days);
        var rows = await banking.GetRowsAsync(account.Id, min, max, ct);
        var known = rows.Select(r => r.Fingerprint).ToHashSet(StringComparer.Ordinal);
        var filed = rows.Where(r => !r.FromAlert).ToList();
        var covered = (await banking.GetImportsAsync(p.PortfolioId, ct)).Where(i => i.AccountId == account.Id && i.Verified).ToList();
        var rules = await banking.GetRulesAsync(p.PortfolioId, ct);
        var holders = (await banking.GetAccountsAsync(p.PortfolioId, ct)).Select(a => a.HolderName)
            .Concat(ready.Select(r => r.Alert.HolderName)).Where(h => h.Length > 0).Distinct().ToList();

        var fresh = new List<BankTransaction>();
        foreach (var (entry, a, _) in ready)
        {
            if (!account.Matches(a.AccountMask) || (a.Currency.Length > 0 && a.Currency != account.Currency.ToString()))
            {
                entry.Set(MailOutcome.OtherAccount, 0, $"For another account, not {account.Name}.");
                continue;
            }

            BankTransaction tx;
            try
            {
                var (category, source) = Categoriser.Classify(a.Narration, a.Counterparty, a.Amount, holders, rules, account.Kind);
                tx = BankTransaction.Create(account, a.PostedOn, a.ValueOn, a.Narration, a.Counterparty, a.Amount, a.Balance, category, source, null, 0, a.Reference);
                account.LearnHolder(a.HolderName);
            }
            catch (DomainException)
            {
                entry.Set(MailOutcome.Unreadable, 0, "The amount couldn't be read.");
                continue;
            }

            var twin = filed.Where(r => r.Amount == tx.Amount && StatementMatcher.Gap(r, tx) <= StatementMatcher.Days
                    && (r.Balance is { } b && tx.Balance is { } mine ? b == mine : r.PostedOn == tx.PostedOn))
                .MinBy(r => StatementMatcher.Gap(r, tx));
            if (twin is not null) filed.Remove(twin);
            if (twin is not null || !known.Add(tx.Fingerprint) || covered.Any(i => i.PeriodFrom <= tx.PostedOn && tx.PostedOn < i.PeriodTo))
            {
                entry.Set(MailOutcome.Known);
                continue;
            }

            fresh.Add(tx);
            entry.Set(MailOutcome.Imported, 1);
            if (tx.Balance is { } balance) account.Observe(balance, tx.PostedOn);
        }

        if (account.Kind == AccountKind.Broker && fresh.Count > 0)
        {
            var later = await banking.GetRowsAsync(account.Id, DateOnly.MinValue, DateOnly.MaxValue, ct);
            BrokerBalance.Settle(account, covered, later, fresh);
        }

        banking.AddRange(fresh);
        return fresh.Count;
    }

    // ------------------------------------------------------------------ cash

    private async Task FollowCashAsync(string ownerId, Guid pid, CancellationToken ct)
    {
        var accounts = await banking.GetAccountsAsync(pid, ct);
        await portfolioService.FollowAccountsAsync(ownerId, NairaIn(accounts), ct);
    }

    /// <summary>The same sum the Checks page compares against.</summary>
    public static decimal NairaIn(IEnumerable<Account> accounts) =>
        accounts.Where(a => a.Currency == Currency.NGN && a.Kind != AccountKind.Card).Sum(a => a.Balance);
}

/// <summary>What each sealed secret is for: one can't be opened in another's place.</summary>
public static class SecretUse
{
    public const string Client = "google-client";
    public const string Token = "google-token";
    public static string Statement(MailBank bank) => $"statement-{bank}";
}
