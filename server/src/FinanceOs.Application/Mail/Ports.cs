using FinanceOs.Domain.Banking;

namespace FinanceOs.Application.Mail;

/// <summary>Encrypts what has to be stored but must never be readable from the database file. Bound to one owner and one use.</summary>
public interface ISecretBox
{
    string Seal(string ownerId, string purpose, string value);

    /// <summary>Null when it can't be opened, for example after the server's keys were replaced.</summary>
    string? Open(string ownerId, string purpose, string value);
}

public sealed record MailApp(string ClientId, string ClientSecret);

public sealed record MailGrant(string RefreshToken, string Address);

public sealed record MailAttachment(string FileName, string AttachmentId, string InlineData, long Size);

/// <param name="Authentication">Google's own verdict on who sent it: the topmost Authentication-Results header.</param>
public sealed record MailItem(
    string Id, DateTimeOffset ReceivedAt, string From, string Subject, string Authentication, string Html, IReadOnlyList<MailAttachment> Attachments);

/// <summary>Read-only access to one inbox.</summary>
public interface IMailbox
{
    Uri SignInUrl(string clientId, string redirectUri, string state, string codeChallenge);
    Task<MailGrant> ExchangeAsync(MailApp app, string code, string redirectUri, string codeVerifier, CancellationToken ct);

    /// <summary>A short-lived access token. Throws <see cref="MailAccessException"/> when the permission is gone.</summary>
    Task<string> OpenAsync(MailApp app, string refreshToken, CancellationToken ct);

    /// <summary>Matching message ids, oldest first.</summary>
    Task<IReadOnlyList<string>> SearchAsync(string accessToken, string query, CancellationToken ct);

    /// <summary>Null when the message has since been deleted.</summary>
    Task<MailItem?> GetAsync(string accessToken, string id, CancellationToken ct);
    Task<byte[]> DownloadAsync(string accessToken, string messageId, MailAttachment attachment, CancellationToken ct);

    /// <summary>Tells Google to cancel the permission. Best effort.</summary>
    Task RevokeAsync(string refreshToken, CancellationToken ct);
}

/// <summary>Google refused. The message is safe to show; <see cref="Reconnect"/> means only the owner can fix it.</summary>
public sealed class MailAccessException(string message, bool reconnect) : Exception(message)
{
    public bool Reconnect { get; } = reconnect;
}

/// <summary>One alert, translated out of the bank's own layout.</summary>
/// <param name="Amount">Signed: money in is positive.</param>
/// <param name="Reference">Whatever makes this movement unique at the bank; hashed, never stored as text.</param>
public sealed record ParsedAlert(
    string AccountMask, string HolderName, string Currency, DateOnly PostedOn, DateOnly ValueOn, decimal Amount, decimal? Balance,
    string Narration, string Counterparty, string Reference);

public interface IBankMailReader
{
    /// <summary>True when the sender is exactly the bank's address and Google vouches for the bank's domain.</summary>
    bool IsGenuine(MailItem mail, BankMail bank, string from);

    /// <summary>Null when the layout isn't one this version knows.</summary>
    ParsedAlert? ReadAlert(MailItem mail, MailBank bank);
}

public interface IMailStore
{
    Task<MailLink?> GetAsync(Guid portfolioId, CancellationToken ct);
    void Add(MailLink link);
    Task<IReadOnlyList<string>> ConnectedOwnersAsync(CancellationToken ct);

    Task<HashSet<string>> SeenAsync(Guid portfolioId, MailBank bank, CancellationToken ct);
    Task<IReadOnlyList<MailMessage>> PendingAsync(Guid portfolioId, MailBank bank, CancellationToken ct);

    /// <summary>Puts messages that were waiting for a setting back in the queue.</summary>
    Task RetryAsync(Guid portfolioId, MailBank bank, CancellationToken ct);
    void Add(MailMessage message);

    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<MailMessage>> RecentAsync(Guid portfolioId, int take, CancellationToken ct);
    Task<IReadOnlyList<(MailBank Bank, MailOutcome Outcome, int Count)>> CountsAsync(Guid portfolioId, CancellationToken ct);
}

public sealed record MailProgress(string Bank, int Done, int Total);

/// <summary>The background worker, seen from a request.</summary>
public interface IMailChecker
{
    /// <summary>False when a check asked for by hand already ran in the last minute.</summary>
    bool RequestCheck(string ownerId, bool always = false);
    MailProgress? Progress(string ownerId);
}
