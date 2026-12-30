using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Domain.Banking;

/// <summary>Banks whose emails the app knows how to read.</summary>
public enum MailBank
{
    Uba = 0,
    Access = 1,
    Opay = 2,
    Bamboo = 3,
}

public enum MailLinkStatus
{
    /// <summary>No Google permission yet.</summary>
    Off = 0,
    Connected = 1,

    /// <summary>Google withdrew the permission (password change, revoked access): the owner has to allow it again.</summary>
    Reconnect = 2,
}

/// <summary>
/// One owner's link to their Gmail inbox. Secrets arrive already sealed by the application layer; this class
/// never sees a usable client secret, token or statement password.
/// </summary>
public sealed class MailLink
{
    public const int SealedMax = 4_000;
    public const int ProblemMax = 300;
    private readonly List<MailBankSetting> _banks = [];

    private MailLink() { }

    public Guid PortfolioId { get; private set; }
    public string OwnerId { get; private set; } = string.Empty;
    public string ClientId { get; private set; } = string.Empty;
    public string ClientSecret { get; private set; } = string.Empty;
    public string RefreshToken { get; private set; } = string.Empty;

    /// <summary>The connected inbox, shown so the owner can see which one it is.</summary>
    public string Address { get; private set; } = string.Empty;

    public MailLinkStatus Status { get; private set; }

    /// <summary>When on, a balance that changes by email also moves the portfolio's Naira cash to the accounts' total.</summary>
    public bool FollowCash { get; private set; } = true;

    public DateTimeOffset? CheckedAt { get; private set; }

    /// <summary>Why the last check failed, in words for the owner; empty when it worked.</summary>
    public string Problem { get; private set; } = string.Empty;

    public int Version { get; private set; }
    public IReadOnlyList<MailBankSetting> Banks => _banks;

    public static MailLink Create(Guid portfolioId, string ownerId)
    {
        var link = new MailLink { PortfolioId = portfolioId, OwnerId = ownerId };
        link._banks.AddRange(Enum.GetValues<MailBank>().Select(MailBankSetting.Create));
        return link;
    }

    public MailBankSetting For(MailBank bank)
    {
        var found = _banks.FirstOrDefault(b => b.Bank == bank);
        if (found is null) _banks.Add(found = MailBankSetting.Create(bank));
        return found;
    }

    /// <summary>New Google project details. A different project can't use the old permission, so that is dropped.</summary>
    public void SetClient(string clientId, string? sealedSecret)
    {
        if (sealedSecret is null && (ClientSecret.Length == 0 || clientId != ClientId))
            throw new DomainException("clientSecret", "Paste the client secret too.");
        if (clientId != ClientId || sealedSecret is not null)
        {
            RefreshToken = string.Empty;
            Address = string.Empty;
            Status = MailLinkStatus.Off;
            Problem = string.Empty;
        }

        ClientId = clientId;
        if (sealedSecret is not null) ClientSecret = sealedSecret;
        Version++;
    }

    public void Connect(string sealedToken, string address)
    {
        if (address != Address)
        {
            foreach (var b in _banks) b.StartOver(); // a different inbox holds different mail
        }

        RefreshToken = sealedToken;
        Address = Rules.Text(address, 254, "address");
        Status = MailLinkStatus.Connected;
        Problem = string.Empty;
        Version++;
    }

    /// <summary>Forgets Google altogether. What was already imported stays.</summary>
    public void Disconnect()
    {
        ClientId = ClientSecret = RefreshToken = Address = Problem = string.Empty;
        Status = MailLinkStatus.Off;
        CheckedAt = null;
        Version++;
    }

    public void SetFollowCash(bool on)
    {
        FollowCash = on;
        Version++;
    }

    public void Checked(DateTimeOffset at)
    {
        CheckedAt = at;
        Problem = string.Empty;
        Version++;
    }

    public void Failed(string problem, bool needsReconnect)
    {
        Problem = problem.Length <= ProblemMax ? problem : problem[..ProblemMax];
        if (needsReconnect) Status = MailLinkStatus.Reconnect;
        Version++;
    }

    public void Touch() => Version++;
}

/// <summary>What to read from one bank, and where it goes.</summary>
public sealed class MailBankSetting
{
    private MailBankSetting() { }

    public MailBank Bank { get; private set; }
    public bool Alerts { get; private set; } = true;
    public bool Statements { get; private set; } = true;

    /// <summary>The account to file into. Null lets the app pick the one account at this bank.</summary>
    public Guid? AccountId { get; private set; }

    public string StatementPassword { get; private set; } = string.Empty;

    /// <summary>Everything received before this has been looked at. Null means start from the beginning.</summary>
    public DateTimeOffset? SyncedTo { get; private set; }

    public static MailBankSetting Create(MailBank bank) => new() { Bank = bank };

    /// <param name="sealedPassword">Null keeps the saved one, empty forgets it.</param>
    public void Set(bool alerts, bool statements, Guid? accountId, string? sealedPassword)
    {
        if ((alerts && !Alerts) || (statements && !Statements) || accountId != AccountId) StartOver();
        Alerts = alerts;
        Statements = statements;
        AccountId = accountId;
        if (sealedPassword is not null) StatementPassword = sealedPassword;
    }

    public void StartOver() => SyncedTo = null;
    public void Reached(DateTimeOffset at) => SyncedTo = at;
}

public enum MailKind
{
    Alert = 0,
    Statement = 1,
}

public enum MailOutcome
{
    /// <summary>Look at it again: something it was waiting for has changed.</summary>
    Pending = 0,
    Imported = 1,

    /// <summary>The movement was already there.</summary>
    Known = 2,

    /// <summary>For an account that isn't the one set up for this bank.</summary>
    OtherAccount = 3,

    /// <summary>No account, or more than one, could take it.</summary>
    NoAccount = 4,

    /// <summary>The statement needs a password, or the saved one is wrong.</summary>
    Locked = 5,

    /// <summary>Google couldn't confirm the bank sent it.</summary>
    NotTrusted = 6,
    Unreadable = 7,
}

/// <summary>
/// A bank email the app has dealt with, so none is read twice. Holds what happened, never what the email said.
/// </summary>
public sealed class MailMessage
{
    public const int DetailMax = 200;

    private MailMessage() { }

    public long Id { get; private set; }
    public Guid PortfolioId { get; private set; }
    public string MessageId { get; private set; } = string.Empty;
    public MailBank Bank { get; private set; }
    public MailKind Kind { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public MailOutcome Outcome { get; private set; }
    public int Added { get; private set; }
    public string Detail { get; private set; } = string.Empty;

    public static MailMessage Create(Guid portfolioId, string messageId, MailBank bank, MailKind kind, DateTimeOffset receivedAt) =>
        new() { PortfolioId = portfolioId, MessageId = messageId, Bank = bank, Kind = kind, ReceivedAt = receivedAt };

    public void Set(MailOutcome outcome, int added = 0, string detail = "")
    {
        Outcome = outcome;
        Added = added;
        Detail = detail.Length <= DetailMax ? detail : detail[..DetailMax];
    }
}
