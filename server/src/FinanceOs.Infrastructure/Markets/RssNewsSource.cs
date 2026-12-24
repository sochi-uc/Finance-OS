using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using FinanceOs.Application.Markets;
using Microsoft.Extensions.Logging;

namespace FinanceOs.Infrastructure.Markets;

/// <summary>
/// Business headlines from publishers' own RSS feeds, plus Google News searches for the companies on this
/// server. Feeds are untrusted input: DTDs are refused, markup is stripped to plain text, only https links are
/// kept and every field has a length limit. A feed that fails keeps its last headlines, and the searches run
/// at most hourly, because Google turns away callers that ask more often.
/// </summary>
internal sealed partial class RssNewsSource(IHttpClientFactory http, TimeProvider clock, ILogger<RssNewsSource> log) : INewsSource
{
    private const int Keep = 200;
    private const int NamesPerSearch = 8;
    private const int MaxSearches = 4;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);
    private static readonly TimeSpan SearchGap = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, (DateTimeOffset AskedAt, List<NewsItem>? Items)> _last = new(StringComparer.Ordinal);

    /// <param name="Sections">When set, only links containing one of these path segments: the feed also carries sport and politics.</param>
    private sealed record Publisher(string Name, string Url, string Region, string[]? Sections = null);

    private static readonly Publisher[] Publishers =
    [
        new("Nairametrics", "https://nairametrics.com/category/market-news/feed/", "ng"),
        new("Nairametrics", "https://nairametrics.com/category/economy/feed/", "ng"),
        new("BusinessDay", "https://businessday.ng/feed/", "ng",
            ["/business-economy/", "/markets/", "/companies/", "/banking-finance/", "/energy/", "/technology/", "/real-estate/", "/agriculture/"]),
        new("TechCabal", "https://techcabal.com/feed/", "ng"),
        new("CNBC", "https://www.cnbc.com/id/10000664/device/rss/rss.html", "world"),
        new("MarketWatch", "https://feeds.content.dowjones.io/public/rss/mw_topstories", "world"),
    ];

    public async Task<IReadOnlyList<NewsItem>> GetAsync(IReadOnlyCollection<TrackedName> tracked, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var jobs = Publishers.Select(p => TryAsync(p.Name, p.Url, xml => Parse(xml, p.Name, p.Region, now)
            .Where(n => p.Sections is null || p.Sections.Any(s => n.Url.Contains(s, StringComparison.Ordinal)))
            .ToList(), TimeSpan.Zero, ct)).ToList();
        jobs.AddRange(tracked.Chunk(NamesPerSearch).Take(MaxSearches).Select(names =>
            TryAsync("Google News", SearchUrl(names), xml => Parse(xml, "Google News", "ng", now)
                .Where(n => names.Any(x => NameMatcher.Matches(n.Title, x))) // the search is loose; the headline must name the company
                .ToList(), SearchGap, ct)));

        var replies = await Task.WhenAll(jobs);
        if (replies.All(r => r is null)) throw new HttpRequestException("No news feed answered.");

        return replies.OfType<List<NewsItem>>().SelectMany(x => x)
            .OrderByDescending(n => n.PublishedAt)
            .DistinctBy(n => TitleKey(n.Title))
            .Take(Keep)
            .ToList();
    }

    /// <summary>One slow or broken publisher costs its own headlines, not everyone's.</summary>
    private async Task<List<NewsItem>?> TryAsync(string name, string url, Func<string, List<NewsItem>> parse, TimeSpan gap, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var known = _last.GetValueOrDefault(url);
        if (now - known.AskedAt < gap) return known.Items;
        try
        {
            using var client = http.CreateClient(MarketHttp.ClientName);
            var items = parse(await client.GetStringAsync(new Uri(url), ct));
            if (_last.Count > 100) _last.Clear(); // search addresses change as names are added
            _last[url] = (now, items);
            return items;
        }
        catch (Exception ex) when (ex is HttpRequestException or XmlException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("News feed {Feed} failed: {Reason}", name, ex.Message);
            _last[url] = (now, known.Items);
            return known.Items?.Where(n => now - n.PublishedAt <= MaxAge).ToList();
        }
    }

    internal static string SearchUrl(IEnumerable<TrackedName> names)
    {
        var q = string.Join(" OR ", names.Select(n => $"\"{NameMatcher.Clean(n.Name).Replace("\"", string.Empty, StringComparison.Ordinal)}\""));
        return $"https://news.google.com/rss/search?q={Uri.EscapeDataString($"({q}) when:14d")}&hl=en-NG&gl=NG&ceid=NG:en";
    }

    internal static List<NewsItem> Parse(string xml, string publisher, string region, DateTimeOffset now)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 4_000_000,
        });
        var items = new List<NewsItem>();
        foreach (var item in XDocument.Load(reader).Descendants("item").Take(100))
        {
            var title = Plain(item.Element("title")?.Value, 200);
            var link = (item.Element("link")?.Value ?? string.Empty).Trim();
            if (title.Length == 0 || link.Length > 2_000 || !Uri.TryCreate(link, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps) continue;
            if (!DateTimeOffset.TryParse(item.Element("pubDate")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)) continue;
            if (at > now) at = now; // some publishers stamp local time as UTC
            if (now - at > MaxAge) continue;

            // Aggregators name the real publisher in <source> and repeat it at the end of the headline.
            var source = Plain(item.Element("source")?.Value, 60);
            var aggregated = source.Length > 0;
            if (aggregated && title.EndsWith($" - {source}", StringComparison.Ordinal)) title = title[..^(source.Length + 3)];
            items.Add(new NewsItem(
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri)))[..16],
                title, url.AbsoluteUri, aggregated ? source : publisher, at.ToUniversalTime(),
                aggregated ? string.Empty : Summary(item.Element("description")?.Value), region));
        }

        return items;
    }

    private static string Summary(string? html)
    {
        var text = Plain(html, 1_000);
        var tail = text.IndexOf("The post ", StringComparison.Ordinal); // WordPress adds "The post X appeared first on Y"
        if (tail >= 0) text = text[..tail].Trim();
        return text.Length <= 220 ? text : text[..text.LastIndexOf(' ', 219)].TrimEnd(',', ';', ':', ' ') + "…";
    }

    /// <summary>Plain text only: tags out, entities decoded, whitespace collapsed.</summary>
    private static string Plain(string? html, int max)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var text = Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();
        return text.Length <= max ? text : text[..max].TrimEnd();
    }

    private static string TitleKey(string title) => new(title.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).Take(80).ToArray());

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
