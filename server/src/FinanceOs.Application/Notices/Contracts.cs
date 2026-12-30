using FinanceOs.Domain.Portfolios;

namespace FinanceOs.Application.Notices;

/// <param name="Unread">New notices worth a badge. The quiet ones (priority 3) never count.</param>
/// <param name="Groups">The group holding the most pressing notice first.</param>
public sealed record NoticesDto(int Unread, IReadOnlyList<NoticeGroupDto> Groups);

public sealed record NoticeGroupDto(string Key, string Label, string? Hint, IReadOnlyList<NoticeDto> Items);

/// <param name="Priority">1 needs you now, 2 worth knowing, 3 for reference.</param>
/// <param name="Tone">good, warn or info.</param>
/// <param name="Go">A page in the app, such as "money/activity".</param>
/// <param name="Source">The book or guide a rule of thumb comes from.</param>
public sealed record NoticeDto(
    string Key, int Priority, string Tone, string Title, string Body, DateOnly? On, bool New, string? Go = null, string? Source = null,
    IReadOnlyList<NoticeStockDto>? Stocks = null, IReadOnlyList<NoticeLinkDto>? Links = null);

public sealed record NoticeStockDto(string Ticker, string Name, bool Held, decimal? Price, decimal? ChangePct);

public sealed record NoticeLinkDto(string Title, string Url, string Source);

public sealed record NoticeKeysRequest(IReadOnlyList<string>? Keys);

public interface INoticeStore
{
    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<NoticeMark>> GetAsync(Guid portfolioId, CancellationToken ct);
    void Add(NoticeMark mark);
    void RemoveRange(IEnumerable<NoticeMark> marks);
}
