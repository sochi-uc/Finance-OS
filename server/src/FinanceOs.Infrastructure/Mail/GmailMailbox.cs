using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FinanceOs.Application.Mail;

namespace FinanceOs.Infrastructure.Mail;

/// <summary>
/// Gmail through Google's REST API with one permission: read. Talks to three fixed Google hosts and nothing else.
/// </summary>
internal sealed class GmailMailbox(IHttpClientFactory http) : IMailbox
{
    public const string ClientName = "google";
    private const string Scope = "https://www.googleapis.com/auth/gmail.readonly";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";
    private const string RevokeUrl = "https://oauth2.googleapis.com/revoke";
    private const string Api = "https://gmail.googleapis.com/gmail/v1/users/me/";
    private const int MaxPages = 10; // of 500
    private const int MaxHtml = 512 * 1024;

    public Uri SignInUrl(string clientId, string redirectUri, string state, string codeChallenge) =>
        new("https://accounts.google.com/o/oauth2/v2/auth?" + string.Join('&', new (string Key, string Value)[]
        {
            ("client_id", clientId), ("redirect_uri", redirectUri), ("response_type", "code"), ("scope", Scope), ("state", state),
            ("code_challenge", codeChallenge), ("code_challenge_method", "S256"),
            ("access_type", "offline"), ("prompt", "consent"), // consent every time, or Google leaves out the lasting token
        }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")));

    public async Task<MailGrant> ExchangeAsync(MailApp app, string code, string redirectUri, string codeVerifier, CancellationToken ct)
    {
        using var reply = await TokenAsync(app, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri, ["code_verifier"] = codeVerifier }, ct);
        var root = reply.RootElement;
        if (!Text(root, "scope").Split(' ').Contains(Scope)) throw new MailAccessException("The box that lets the app read email wasn't ticked. Connect again and tick it.", reconnect: true);
        var refresh = Text(root, "refresh_token");
        if (refresh.Length == 0) throw new MailAccessException("Google didn't send a lasting permission. Try connecting again.", reconnect: true);
        using var profile = await GetJsonAsync(Text(root, "access_token"), "profile", ct) ?? throw new HttpRequestException("No profile.");
        return new MailGrant(refresh, Text(profile.RootElement, "emailAddress"));
    }

    public async Task<string> OpenAsync(MailApp app, string refreshToken, CancellationToken ct)
    {
        using var reply = await TokenAsync(app, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken }, ct);
        return Text(reply.RootElement, "access_token");
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        try
        {
            using var client = http.CreateClient(ClientName);
            using var body = new FormUrlEncodedContent([new("token", refreshToken)]);
            using var res = await client.PostAsync(new Uri(RevokeUrl), body, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // The token is deleted here either way, and Google lets the owner remove access from their own account page.
        }
    }

    public async Task<IReadOnlyList<string>> SearchAsync(string accessToken, string query, CancellationToken ct)
    {
        var ids = new List<string>();
        var page = string.Empty;
        for (var i = 0; i < MaxPages; i++)
        {
            using var doc = await GetJsonAsync(accessToken, $"messages?maxResults=500&q={Uri.EscapeDataString(query)}" + (page.Length > 0 ? $"&pageToken={Uri.EscapeDataString(page)}" : ""), ct);
            if (doc is null) break;
            if (doc.RootElement.TryGetProperty("messages", out var list)) ids.AddRange(list.EnumerateArray().Select(m => Text(m, "id")));
            page = Text(doc.RootElement, "nextPageToken");
            if (page.Length == 0) break;
        }

        ids.Reverse(); // Gmail lists the newest first
        return ids;
    }

    public async Task<MailItem?> GetAsync(string accessToken, string id, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(accessToken, $"messages/{Uri.EscapeDataString(id)}?format=full", ct);
        return doc is null ? null : Parse(doc.RootElement);
    }

    public async Task<byte[]> DownloadAsync(string accessToken, string messageId, MailAttachment attachment, CancellationToken ct)
    {
        if (attachment.InlineData.Length > 0) return Base64Url.DecodeFromChars(attachment.InlineData);
        using var doc = await GetJsonAsync(accessToken, $"messages/{Uri.EscapeDataString(messageId)}/attachments/{Uri.EscapeDataString(attachment.AttachmentId)}", ct)
            ?? throw new HttpRequestException("The attachment is gone.");
        return Base64Url.DecodeFromChars(Text(doc.RootElement, "data"));
    }

    // ------------------------------------------------------------------ message

    internal static MailItem Parse(JsonElement m)
    {
        var payload = m.GetProperty("payload");
        var html = string.Empty;
        var plain = string.Empty;
        var files = new List<MailAttachment>();
        Walk(payload, 0);

        var at = long.TryParse(Text(m, "internalDate"), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : default;
        // Google writes its own verdict above anything the sender put there, so only the first header counts.
        return new MailItem(Text(m, "id"), at, Header(payload, "From"), Header(payload, "Subject"), Header(payload, "Authentication-Results"),
            html.Length > 0 ? html : plain, files);

        void Walk(JsonElement part, int depth)
        {
            if (depth > 10) return;
            var type = Text(part, "mimeType");
            var name = Text(part, "filename");
            if (part.TryGetProperty("body", out var body))
            {
                var data = Text(body, "data");
                if (name.Length > 0)
                    files.Add(new MailAttachment(name, Text(body, "attachmentId"), data, body.TryGetProperty("size", out var size) ? size.GetInt64() : 0));
                else if (type == "text/html" && html.Length == 0) html = Decode(data);
                else if (type == "text/plain" && plain.Length == 0) plain = Decode(data);
            }

            if (!part.TryGetProperty("parts", out var parts)) return;
            foreach (var p in parts.EnumerateArray()) Walk(p, depth + 1);
        }
    }

    private static string Decode(string data)
    {
        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(data));
            return text.Length <= MaxHtml ? text : text[..MaxHtml];
        }
        catch (FormatException)
        {
            return string.Empty;
        }
    }

    private static string Header(JsonElement payload, string name) =>
        payload.TryGetProperty("headers", out var headers)
            ? headers.EnumerateArray().Where(h => Text(h, "name").Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => Text(h, "value")).FirstOrDefault() ?? string.Empty
            : string.Empty;

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : string.Empty;

    // ------------------------------------------------------------------ transport

    private async Task<JsonDocument> TokenAsync(MailApp app, Dictionary<string, string> form, CancellationToken ct)
    {
        form["client_id"] = app.ClientId;
        form["client_secret"] = app.ClientSecret;
        using var client = http.CreateClient(ClientName);
        using var body = new FormUrlEncodedContent(form);
        using var res = await client.PostAsync(new Uri(TokenUrl), body, ct);
        if ((int)res.StatusCode >= 500) throw new HttpRequestException("Google token service unavailable.", null, res.StatusCode);
        var doc = await ReadAsync(res, ct);
        if (res.IsSuccessStatusCode) return doc;
        var error = Text(doc.RootElement, "error");
        doc.Dispose();
        throw error switch
        {
            "invalid_grant" => new MailAccessException("Google ended the permission. Connect again to carry on.", reconnect: true),
            "invalid_client" or "unauthorized_client" => new MailAccessException("Google didn't accept the client ID and secret. Check them and connect again.", reconnect: true),
            _ => new MailAccessException("Google refused the request. Connect again.", reconnect: true),
        };
    }

    private async Task<JsonDocument?> GetJsonAsync(string accessToken, string path, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var client = http.CreateClient(ClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, Api + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var res = await client.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return await ReadAsync(res, ct);
            if (res.StatusCode == HttpStatusCode.NotFound) return null;

            var detail = await res.Content.ReadAsStringAsync(ct);
            var slow = res.StatusCode == HttpStatusCode.TooManyRequests || detail.Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase);
            if (attempt < 3 && (slow || (int)res.StatusCode >= 500))
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), ct);
                continue;
            }

            if (slow || (int)res.StatusCode >= 500) throw new HttpRequestException("Gmail is busy.", null, res.StatusCode);
            if (detail.Contains("accessNotConfigured", StringComparison.Ordinal) || detail.Contains("SERVICE_DISABLED", StringComparison.Ordinal))
                throw new MailAccessException("The Gmail API is switched off in your Google project. Turn it on, wait a minute, then check again.", reconnect: false);
            throw new MailAccessException("Gmail refused access. Connect again to carry on.", reconnect: true);
        }
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage res, CancellationToken ct)
    {
        try
        {
            return await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), default, ct);
        }
        catch (JsonException ex)
        {
            throw new HttpRequestException("Google sent something unreadable.", ex);
        }
    }
}
