using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Common;
using FinanceOs.Domain;
using FinanceOs.Domain.Banking;
using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Mail;

public sealed record MailClientRequest(string? ClientId, string? ClientSecret);
public sealed record MailBankRequest(bool? Alerts, bool? Statements, Guid? AccountId, string? Password, bool? ForgetPassword);
public sealed record MailOptionsRequest(bool? FollowCash);

public sealed record MailDto(
    string Status, string ClientId, bool HasSecret, string Address, bool FollowCash, decimal CashInApp, decimal CashInAccounts,
    DateTimeOffset? CheckedAt, string Problem, MailProgress? Progress, IReadOnlyList<MailBankDto> Banks, IReadOnlyList<MailRecentDto> Recent);

/// <param name="AccountId">The owner's own choice; null while the app picks.</param>
/// <param name="FilesInto">The account emails actually go to; null when there is none to use.</param>
/// <param name="PasswordFromNumber">The account's saved number gives the password, so there is nothing to type.</param>
/// <param name="HasPassword">Whether a statement password is saved. The password itself is never sent back.</param>
public sealed record MailBankDto(
    string Key, string Name, string AlertFrom, string? StatementFrom, bool Alerts, bool Statements, Guid? AccountId, Guid? FilesInto,
    bool HasPassword, bool PasswordFromNumber, string PasswordHint, int Added, int Locked, int Unread);

public sealed record MailRecentDto(string Bank, string Kind, DateTimeOffset ReceivedAt, string Outcome, int Added, string Detail);

public sealed record MailSignIn(Uri Url, string BrowserKey);

/// <summary>Google sign-ins waiting for an answer. In memory, single use, gone after ten minutes.</summary>
public sealed class MailSignIns(TimeProvider clock)
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<string, Waiting> _waiting = new(StringComparer.Ordinal);

    public sealed record Waiting(string OwnerId, string BrowserKey, string Verifier, string RedirectUri, DateTimeOffset Until);

    public (string State, Waiting Entry) Begin(string ownerId, string redirectUri)
    {
        var now = clock.GetUtcNow();
        foreach (var (key, w) in _waiting)
        {
            if (w.Until < now || w.OwnerId == ownerId) _waiting.TryRemove(key, out _);
        }

        var state = Random();
        var entry = new Waiting(ownerId, Random(), Random(), redirectUri, now + Life);
        _waiting[state] = entry;
        return (state, entry);
    }

    /// <summary>The sign-in this answer belongs to, only for the browser that started it.</summary>
    public Waiting? Take(string? state, string? browserKey)
    {
        if (string.IsNullOrEmpty(state) || !_waiting.TryRemove(state, out var w)) return null;
        var same = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(w.BrowserKey), Encoding.UTF8.GetBytes(browserKey ?? string.Empty));
        return same && w.Until >= clock.GetUtcNow() ? w : null;
    }

    private static string Random() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
}

/// <summary>Everything the "Bank email" screen can do: connect Gmail, choose what to read, save statement passwords.</summary>
public sealed partial class MailService(
    IPortfolioStore portfolios, IMailStore mail, IBankingStore banking, PortfolioService portfolioService, IMailbox mailbox, ISecretBox box,
    MailSignIns signIns, IMailChecker checker, TimeProvider clock)
{
    private const int PasswordMax = 128;
    private const int RecentTake = 30;

    public async Task<MailDto> GetAsync(string ownerId, CancellationToken ct)
    {
        var (pid, link) = await LoadAsync(ownerId, ct);
        return await ToDtoAsync(ownerId, pid, link, ct);
    }

    public async Task<Result<MailDto>> SetClientAsync(Actor actor, MailClientRequest r, CancellationToken ct)
    {
        var id = (r.ClientId ?? string.Empty).Trim();
        var secret = r.ClientSecret?.Trim();
        if (!ClientId().IsMatch(id)) return Result<MailDto>.Invalid("clientId", "It should end in .apps.googleusercontent.com");
        if (secret is { Length: > 0 } && !ClientSecret().IsMatch(secret)) return Result<MailDto>.Invalid("clientSecret", "That doesn't look like a Google client secret.");
        var (pid, link) = await LoadAsync(actor.OwnerId, ct);
        try
        {
            link.SetClient(id, string.IsNullOrEmpty(secret) ? null : box.Seal(actor.OwnerId, SecretUse.Client, secret));
        }
        catch (DomainException ex)
        {
            return Result<MailDto>.Invalid(ex.Field, ex.Message);
        }

        return await SaveAsync(actor, pid, link, ct);
    }

    public async Task<Result<MailSignIn>> StartAsync(string ownerId, string redirectUri, CancellationToken ct)
    {
        var (_, link) = await LoadAsync(ownerId, ct);
        if (link.ClientId.Length == 0 || link.ClientSecret.Length == 0) return Result<MailSignIn>.Invalid("clientId", "Save the client ID and secret first.");
        var (state, entry) = signIns.Begin(ownerId, redirectUri);
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(entry.Verifier)));
        return Result<MailSignIn>.Ok(new MailSignIn(mailbox.SignInUrl(link.ClientId, redirectUri, state, challenge), entry.BrowserKey));
    }

    /// <summary>
    /// Google's answer. What went wrong is kept with the link and shown on the screen, never put in the address:
    /// text in an address could be written by anyone.
    /// </summary>
    public async Task<bool> FinishAsync(string? state, string? browserKey, string? code, CancellationToken ct)
    {
        if (signIns.Take(state, browserKey) is not { } w) return false;
        var (pid, link) = await LoadAsync(w.OwnerId, ct);
        if (string.IsNullOrEmpty(code) || code.Length > 2_000) return await FailAsync(link, "Google didn't give permission, so nothing was connected.", ct);
        if (box.Open(w.OwnerId, SecretUse.Client, link.ClientSecret) is not { } secret) return await FailAsync(link, "The saved client secret can't be opened. Enter it again.", ct);
        try
        {
            var grant = await mailbox.ExchangeAsync(new MailApp(link.ClientId, secret), code, w.RedirectUri, w.Verifier, ct);
            link.Connect(box.Seal(w.OwnerId, SecretUse.Token, grant.RefreshToken), grant.Address);
            portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), MailSync.ActorName, "Gmail connected, read-only"));
            await banking.SaveChangesAsync(ct);
        }
        catch (MailAccessException ex)
        {
            return await FailAsync(link, ex.Message, ct);
        }
        catch (ConcurrencyConflictException)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return await FailAsync(link, "Google didn't answer. Try again in a minute.", ct);
        }

        checker.RequestCheck(w.OwnerId, always: true);
        return true;
    }

    private async Task<bool> FailAsync(MailLink link, string problem, CancellationToken ct)
    {
        link.Failed(problem, needsReconnect: false);
        try
        {
            await banking.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            // Only the explanation is lost; the screen still says it didn't work.
        }

        return false;
    }

    public async Task<Result<MailDto>> DisconnectAsync(Actor actor, CancellationToken ct)
    {
        var (pid, link) = await LoadAsync(actor.OwnerId, ct);
        if (link.RefreshToken.Length > 0 && box.Open(actor.OwnerId, SecretUse.Token, link.RefreshToken) is { } token) await mailbox.RevokeAsync(token, ct);
        link.Disconnect();
        portfolios.Append(ActivityEvent.Create(pid, clock.GetUtcNow(), actor.Name, "Gmail disconnected"));
        return await SaveAsync(actor, pid, link, ct);
    }

    public async Task<Result<MailDto>> SetBankAsync(Actor actor, string key, MailBankRequest r, CancellationToken ct)
    {
        if (BankMail.Find(key) is not { } bank) return Result<MailDto>.NotFound();
        if (r.Password is { Length: > PasswordMax }) return Result<MailDto>.Invalid("password", "That's too long for a statement password.");
        var (pid, link) = await LoadAsync(actor.OwnerId, ct);
        if (r.AccountId is { } id && await banking.GetAccountAsync(pid, id, ct) is null) return Result<MailDto>.Invalid("accountId", "Choose one of your accounts.");
        var setting = link.For(bank.Bank);
        var password = r.ForgetPassword == true ? string.Empty
            : string.IsNullOrWhiteSpace(r.Password) ? null
            : box.Seal(actor.OwnerId, SecretUse.Statement(bank.Bank), r.Password.Trim());
        setting.Set(r.Alerts ?? setting.Alerts, r.Statements ?? setting.Statements, r.AccountId, password);
        link.Touch();
        await mail.RetryAsync(pid, bank.Bank, ct);
        var saved = await SaveAsync(actor, pid, link, ct);
        if (saved.IsSuccess && link.Status == MailLinkStatus.Connected) checker.RequestCheck(actor.OwnerId, always: true);
        return saved;
    }

    public async Task<Result<MailDto>> SetOptionsAsync(Actor actor, MailOptionsRequest r, CancellationToken ct)
    {
        var (pid, link) = await LoadAsync(actor.OwnerId, ct);
        if (r.FollowCash is { } follow) link.SetFollowCash(follow);
        return await SaveAsync(actor, pid, link, ct);
    }

    // ------------------------------------------------------------------ plumbing

    private async Task<(Guid PortfolioId, MailLink Link)> LoadAsync(string ownerId, CancellationToken ct)
    {
        await portfolioService.EnsurePortfolioAsync(ownerId, ct);
        var pid = (await portfolios.GetIdAsync(ownerId, ct))!.Value;
        var link = await mail.GetAsync(pid, ct);
        if (link is null) mail.Add(link = MailLink.Create(pid, ownerId));
        return (pid, link);
    }

    private async Task<Result<MailDto>> SaveAsync(Actor actor, Guid pid, MailLink link, CancellationToken ct)
    {
        try
        {
            await banking.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Result<MailDto>.Conflict("A mail check was saving at the same moment. Try again.");
        }

        return Result<MailDto>.Ok(await ToDtoAsync(actor.OwnerId, pid, link, ct));
    }

    private async Task<MailDto> ToDtoAsync(string ownerId, Guid pid, MailLink link, CancellationToken ct)
    {
        var accounts = await banking.GetAccountsAsync(pid, ct);
        var counts = await mail.CountsAsync(pid, ct);
        var portfolio = await portfolios.GetAsync(ownerId, ct);
        int Count(MailBank bank, params MailOutcome[] which) => counts.Where(c => c.Bank == bank && which.Contains(c.Outcome)).Sum(c => c.Count);
        return new MailDto(
            Low(link.Status), link.ClientId, link.ClientSecret.Length > 0, link.Address, link.FollowCash, portfolio?.NgnCash ?? 0, MailSync.NairaIn(accounts),
            link.CheckedAt, link.Problem, checker.Progress(ownerId),
            BankMail.All.Select(b =>
            {
                var s = link.For(b.Bank);
                var target = MailSync.Target(s, b, accounts);
                return new MailBankDto(b.Key, b.Name, b.AlertFrom, b.StatementFrom, s.Alerts, s.Statements && b.StatementFrom is not null, s.AccountId,
                    target?.Id, s.StatementPassword.Length > 0,
                    target is { SealedNumber.Length: > 0 } && b.Password is not null && b.Pick([target]) is not null, b.PasswordHint, Count(b.Bank, MailOutcome.Imported),
                    Count(b.Bank, MailOutcome.Locked), Count(b.Bank, MailOutcome.Unreadable, MailOutcome.NotTrusted, MailOutcome.NoAccount));
            }).ToList(),
            (await mail.RecentAsync(pid, RecentTake, ct)).Select(m => new MailRecentDto(BankMail.Of(m.Bank).Name, Low(m.Kind), m.ReceivedAt, Low(m.Outcome), m.Added, m.Detail)).ToList());
    }

    private static string Low<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    [GeneratedRegex(@"^\d{6,20}-[a-z0-9]{10,60}\.apps\.googleusercontent\.com$", RegexOptions.CultureInvariant)]
    private static partial Regex ClientId();

    [GeneratedRegex(@"^[A-Za-z0-9_\-]{16,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex ClientSecret();
}
