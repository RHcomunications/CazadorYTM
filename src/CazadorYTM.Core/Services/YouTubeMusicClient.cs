namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public sealed class YouTubeMusicClient
{
    private const string Origin = "https://music.youtube.com";
    private const string FallbackClientVersion = "1.20261018.16.00";
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private const int MaxPages = 30;

    private static readonly HttpClient SharedHttp = CreateHttpClient(allowAutoRedirect: false);
    private static readonly HttpClient SharedProbeHttp = SharedHttp;
    private static readonly SemaphoreSlim VersionLock = new(1, 1);
    private static readonly Regex ClientVersionRegex = new("\"INNERTUBE_CLIENT_VERSION\":\"([^\"]+)\"", RegexOptions.Compiled);
    private static readonly Regex LoggedOutRegex = new(
        @"\""(?:logged_in|yt_li)\""\s*,\s*\""value\""\s*:\s*\""0\""|\""signInEndpoint\""|(?i)\""(?:SIGN_IN|Sign in to confirm)\""",
        RegexOptions.Compiled);
    private static string? _cachedClientVersion;
    private static DateTime _versionRetryAfterUtc = DateTime.MinValue;

    private readonly YouTubeMusicSession _session;
    private readonly string _language;
    private readonly HttpClient _http;
    private readonly HttpClient _probeHttp;

    public YouTubeMusicClient(YouTubeMusicSession session, string? language = null)
        : this(session, language, null)
    {
    }

    public YouTubeMusicClient(YouTubeMusicSession session, string? language, HttpClient? httpClient)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _language = string.IsNullOrWhiteSpace(language) ? "es" : language.Trim();
        _http = httpClient ?? SharedHttp;
        _probeHttp = httpClient ?? SharedProbeHttp;
    }

    public async Task<List<RadarItem>> FetchSectionAsync(RadarSection section, int maxItems = 1000, CancellationToken cancellationToken = default)
    {
        var browseId = section switch
        {
            RadarSection.History => "FEmusic_history",
            RadarSection.LikedSongs => "VLLM",
            RadarSection.Playlists => "FEmusic_liked_playlists",
            RadarSection.Albums => "FEmusic_liked_albums",
            RadarSection.Artists => "FEmusic_library_corpus_artists",
            _ => null
        };

        if (browseId == null)
        {
            return new List<RadarItem>();
        }

        return await FetchAllAsync(browseId, section, maxItems, cancellationToken).ConfigureAwait(false);
    }

    public async Task<List<RadarItem>> FetchPlaylistTracksAsync(string playlistIdOrUrl, int maxItems = 1000, CancellationToken cancellationToken = default)
    {
        var browseId = ToPlaylistBrowseId(playlistIdOrUrl);
        return browseId == null
            ? new List<RadarItem>()
            : await FetchAllAsync(browseId, RadarSection.Playlists, maxItems, cancellationToken).ConfigureAwait(false);
    }

    public static string? ToPlaylistBrowseId(string? playlistIdOrUrl)    {
        if (string.IsNullOrWhiteSpace(playlistIdOrUrl))
        {
            return null;
        }

        var value = playlistIdOrUrl.Trim();
        if (value.Contains("list=", StringComparison.Ordinal))
        {
            var listId = ExtractListId(value);
            if (string.IsNullOrWhiteSpace(listId))
            {
                return null;
            }

            return listId.StartsWith("VL", StringComparison.Ordinal) ? listId : "VL" + listId;
        }

        if (value.Contains("/browse/", StringComparison.OrdinalIgnoreCase))
        {
            var idx = value.IndexOf("/browse/", StringComparison.OrdinalIgnoreCase);
            var id = value.Substring(idx + "/browse/".Length).Split('?')[0].Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(id)) return id;
        }

        if (value.Contains("/channel/", StringComparison.OrdinalIgnoreCase))
        {
            var idx = value.IndexOf("/channel/", StringComparison.OrdinalIgnoreCase);
            var id = value.Substring(idx + "/channel/".Length).Split('?')[0].Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(id)) return id;
        }

        if (value.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        if (value.StartsWith("MPRE", StringComparison.Ordinal) ||
            value.StartsWith("MPLA", StringComparison.Ordinal) ||
            value.StartsWith("UC", StringComparison.Ordinal) ||
            value.StartsWith("FEmusic", StringComparison.Ordinal))
        {
            return value;
        }

        return value.StartsWith("VL", StringComparison.Ordinal) ? value : "VL" + value;
    }

    public async Task SetTrackRatingAsync(string videoId, RadarRating rating, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(videoId))
        {
            throw new ArgumentException("Se requiere el identificador de la pista.", nameof(videoId));
        }

        var endpoint = rating switch
        {
            RadarRating.Like => "like/like",
            RadarRating.Dislike => "like/dislike",
            RadarRating.None => "like/removelike",
            _ => throw new ArgumentOutOfRangeException(nameof(rating))
        };

        var payload = new Dictionary<string, object?>
        {
            ["target"] = new Dictionary<string, object?>
            {
                ["videoId"] = videoId
            }
        };

        var root = await PostAsync(endpoint, payload, cancellationToken).ConfigureAwait(false);
        EnsureWriteSucceeded(root);
    }

    public async Task AddTrackToPlaylistAsync(string playlistId, string videoId, CancellationToken cancellationToken = default)
    {
        var normalizedPlaylistId = NormalizePlaylistId(playlistId);
        if (string.IsNullOrWhiteSpace(normalizedPlaylistId))
        {
            throw new ArgumentException("Se requiere el identificador de la lista.", nameof(playlistId));
        }

        if (string.IsNullOrWhiteSpace(videoId))
        {
            throw new ArgumentException("Se requiere el identificador de la pista.", nameof(videoId));
        }

        var payload = new Dictionary<string, object?>
        {
            ["playlistId"] = normalizedPlaylistId,
            ["actions"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["action"] = "ACTION_ADD_VIDEO",
                    ["addedVideoId"] = videoId,
                    ["dedupeOption"] = "DEDUPE_OPTION_SKIP"
                }
            }
        };

        var root = await PostAsync("browse/edit_playlist", payload, cancellationToken).ConfigureAwait(false);
        EnsureWriteSucceeded(root);
    }

    public async Task<string> CreatePlaylistWithTrackAsync(string title, string videoId, CancellationToken cancellationToken = default)
    {
        var normalizedTitle = title?.Trim() ?? string.Empty;
        if (normalizedTitle.Length == 0)
        {
            throw new ArgumentException("Se requiere un título para la lista.", nameof(title));
        }

        if (string.IsNullOrWhiteSpace(videoId))
        {
            throw new ArgumentException("Se requiere el identificador de la pista.", nameof(videoId));
        }

        if (normalizedTitle.Contains('<') || normalizedTitle.Contains('>'))
        {
            throw new YouTubeMusicException("El título de la lista no puede contener < ni >.");
        }

        var payload = new Dictionary<string, object?>
        {
            ["title"] = normalizedTitle,
            ["description"] = string.Empty,
            ["privacyStatus"] = "PRIVATE",
            ["videoIds"] = new[] { videoId }
        };

        var root = await PostAsync("playlist/create", payload, cancellationToken).ConfigureAwait(false);
        if (root.TryGetProperty("playlistId", out var playlistId) &&
            playlistId.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(playlistId.GetString()))
        {
            return playlistId.GetString()!;
        }

        EnsureWriteSucceeded(root);
        throw new YouTubeMusicException("YouTube Music no devolvió el identificador de la lista creada.");
    }

    public static string NormalizePlaylistId(string? playlistIdOrUrl)
    {
        var browseId = ToPlaylistBrowseId(playlistIdOrUrl);
        if (browseId == null)
        {
            return string.Empty;
        }

        return browseId.StartsWith("VL", StringComparison.Ordinal) ? browseId.Substring(2) : browseId;
    }

    private static string? ExtractListId(string value)
    {
        var queryIndex = value.IndexOf('?');
        if (queryIndex < 0)
        {
            return null;
        }

        var query = value.Substring(queryIndex + 1);
        foreach (var pair in query.Split('&'))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            if (pair.Substring(0, separator) == "list")
            {
                return Uri.UnescapeDataString(pair.Substring(separator + 1));
            }
        }

        return null;
    }

    private async Task<List<RadarItem>> FetchAllAsync(string browseId, RadarSection section, int maxItems, CancellationToken cancellationToken)
    {
        var clientVersion = await GetClientVersionAsync(cancellationToken).ConfigureAwait(false);
        var items = new List<RadarItem>();
        string? continuation = null;

        for (var page = 0; page < MaxPages && items.Count < maxItems; page++)
        {
            var payload = new Dictionary<string, object?>
            {
                ["context"] = BuildContext(clientVersion)
            };

            if (continuation == null)
            {
                payload["browseId"] = browseId;
            }
            else
            {
                payload["continuation"] = continuation;
            }

            var root = await PostAsync("browse", payload, cancellationToken, retryOnTransient: true).ConfigureAwait(false);
            var (pageItems, nextContinuation) = YouTubeMusicResponseParser.Parse(root, section);

            foreach (var item in pageItems)
            {
                if (items.Count >= maxItems)
                {
                    break;
                }

                items.Add(item);
            }

            if (nextContinuation == null || pageItems.Count == 0)
            {
                break;
            }

            continuation = nextContinuation;
        }

        return items;
    }

    private Dictionary<string, object?> BuildContext(string clientVersion)
    {
        return new Dictionary<string, object?>
        {
            ["client"] = new Dictionary<string, object?>
            {
                ["clientName"] = "WEB_REMIX",
                ["clientVersion"] = clientVersion,
                ["hl"] = _language
            },
            ["user"] = new Dictionary<string, object?>
            {
                ["lockedSafetyMode"] = false
            },
            ["request"] = new Dictionary<string, object?>
            {
                ["useSsl"] = true
            }
        };
    }

    private HttpRequestMessage CreatePostRequest(string endpoint, Dictionary<string, object?> payload, string clientVersion)
    {
        payload["context"] = BuildContext(clientVersion);
        var json = JsonSerializer.Serialize(payload);
        var url = $"{Origin}/youtubei/v1/{endpoint}?prettyPrint=false";
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("Cookie", _session.CookieHeader);
        request.Headers.TryAddWithoutValidation("Authorization", _session.CreateAuthorizationHeader(DateTimeOffset.UtcNow, Origin));
        request.Headers.TryAddWithoutValidation("Origin", Origin);
        request.Headers.TryAddWithoutValidation("Referer", Origin + "/");
        request.Headers.TryAddWithoutValidation("X-Goog-AuthUser", _session.AccountIndex.ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("X-Goog-Request-Time", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    /// <summary>
    /// Sonda ligera de cuenta en vivo vía /youtubei/v1/account/account_menu (timeout 5 s, sin redirecciones automáticas).
    /// Inspirada en KeyTune de Eduardo Ferreira (github.com/Ed-Fe/KeyTune, MIT).
    /// </summary>
    public async Task<SessionHealthResult> ProbeAccountAsync(CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

        var payload = new Dictionary<string, object?>
        {
            ["deviceTheme"] = "DEVICE_THEME_SUPPORTED",
            ["userInterfaceTheme"] = "USER_INTERFACE_THEME_DARK"
        };

        var clientVersion = _cachedClientVersion ?? FallbackClientVersion;

        try
        {
            using var request = CreatePostRequest("account/account_menu", payload, clientVersion);
            using var response = await _probeHttp
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);

            var statusCode = (int)response.StatusCode;
            if (statusCode is 401 or 403)
            {
                return new SessionHealthResult(SessionHealthStatus.Expired, LiveProbeHttpStatus: statusCode);
            }

            if (statusCode != 200)
            {
                return new SessionHealthResult(SessionHealthStatus.ConnectedOffline, LiveProbeHttpStatus: statusCode);
            }

            var body = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(body);
                root = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return new SessionHealthResult(SessionHealthStatus.ConnectedOffline, LiveProbeHttpStatus: statusCode);
            }

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("responseContext", out _))
            {
                return new SessionHealthResult(SessionHealthStatus.ConnectedOffline, LiveProbeHttpStatus: statusCode);
            }

            if (TryFindProperty(root, "activeAccountHeaderRenderer", out var accountHeader))
            {
                var accountName = SanitizeAccountName(ExtractAccountName(accountHeader));
                return new SessionHealthResult(
                    SessionHealthStatus.Connected,
                    AccountName: accountName,
                    LiveProbeHttpStatus: statusCode);
            }

            if (LoggedOutRegex.IsMatch(body) || TryFindProperty(root, "signInEndpoint", out _))
            {
                return new SessionHealthResult(SessionHealthStatus.Expired, LiveProbeHttpStatus: statusCode);
            }

            return new SessionHealthResult(SessionHealthStatus.ConnectedOffline, LiveProbeHttpStatus: statusCode);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        }
        catch (HttpRequestException)
        {
            return new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        }
    }

    private static bool TryFindProperty(JsonElement element, string propertyName, out JsonElement found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.NameEquals(propertyName))
                {
                    found = prop.Value;
                    return true;
                }

                if (TryFindProperty(prop.Value, propertyName, out found))
                {
                    return true;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindProperty(item, propertyName, out found))
                {
                    return true;
                }
            }
        }

        found = default;
        return false;
    }

    private static string? ExtractAccountName(JsonElement accountHeader)
    {
        if (accountHeader.ValueKind != JsonValueKind.Object ||
            !accountHeader.TryGetProperty("accountName", out var accountNameEl))
        {
            return null;
        }

        if (accountNameEl.ValueKind == JsonValueKind.Object)
        {
            if (accountNameEl.TryGetProperty("simpleText", out var simpleText) &&
                simpleText.ValueKind == JsonValueKind.String)
            {
                return simpleText.GetString();
            }

            if (accountNameEl.TryGetProperty("runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var run in runs.EnumerateArray())
                {
                    if (run.ValueKind == JsonValueKind.Object &&
                        run.TryGetProperty("text", out var textEl) &&
                        textEl.ValueKind == JsonValueKind.String)
                    {
                        sb.Append(textEl.GetString());
                    }
                }
                return sb.Length > 0 ? sb.ToString() : null;
            }
        }

        return null;
    }

    private static string? SanitizeAccountName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var sb = new StringBuilder(Math.Min(raw.Length, 80));
        foreach (var ch in raw)
        {
            if (char.IsControl(ch))
            {
                continue;
            }

            sb.Append(ch);
            if (sb.Length >= 80)
            {
                break;
            }
        }

        var cleaned = sb.ToString().Trim();
        return cleaned.Length > 0 ? cleaned : null;
    }

    private async Task<JsonElement> PostAsync(
        string endpoint,
        Dictionary<string, object?> payload,
        CancellationToken cancellationToken,
        bool retryOnTransient = false)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var clientVersion = await GetClientVersionAsync(cancellationToken).ConfigureAwait(false);
            using var request = CreatePostRequest(endpoint, payload, clientVersion);

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                if (retryOnTransient && attempt == 0 && ((int)response.StatusCode == 400 || (int)response.StatusCode >= 500))
                {
                    _cachedClientVersion = null;
                    _versionRetryAfterUtc = DateTime.MinValue;
                    continue;
                }

                throw new YouTubeMusicException($"YouTube Music respondió {(int)response.StatusCode}.");
            }

            if (LoggedOutRegex.IsMatch(body))
            {
                throw new YouTubeMusicSessionExpiredException("La sesión de YouTube Music no está autenticada (cookies vencidas o incompletas).");
            }

            try
            {
                using var document = JsonDocument.Parse(body);
                return document.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new YouTubeMusicException("Respuesta inválida de YouTube Music.", ex);
            }
        }

        throw new YouTubeMusicException("No se pudo completar la consulta a YouTube Music.");
    }

    private static void EnsureWriteSucceeded(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new YouTubeMusicException("YouTube Music devolvió una respuesta inesperada.");
        }

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (action.ValueKind == JsonValueKind.Object &&
                    action.TryGetProperty("showEngagementPanelEndpoint", out _))
                {
                    throw new YouTubeMusicException(
                        "YouTube Music pidió una interacción adicional y no completó la acción. La cuenta puede estar restringida temporalmente.");
                }
            }
        }

        if (root.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
        {
            var value = status.GetString();
            if (!string.Equals(value, "STATUS_SUCCEEDED", StringComparison.Ordinal))
            {
                throw new YouTubeMusicException($"YouTube Music rechazó la acción ({value}).");
            }
        }
    }

    private async Task<string> GetClientVersionAsync(CancellationToken cancellationToken)
    {
        if (_cachedClientVersion != null)
        {
            return _cachedClientVersion;
        }
        if (DateTime.UtcNow < _versionRetryAfterUtc)
        {
            return FallbackClientVersion;
        }

        await VersionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cachedClientVersion != null)
            {
                return _cachedClientVersion;
            }
            if (DateTime.UtcNow < _versionRetryAfterUtc)
            {
                return FallbackClientVersion;
            }

            try
            {
                using var response = await _http.GetAsync(Origin + "/", cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    var match = ClientVersionRegex.Match(html);
                    if (match.Success)
                    {
                        _cachedClientVersion = match.Groups[1].Value;
                        return _cachedClientVersion;
                    }
                }
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }

            _versionRetryAfterUtc = DateTime.UtcNow.AddMinutes(5);
            return FallbackClientVersion;
        }
        finally
        {
            VersionLock.Release();
        }
    }

    private static HttpClient CreateHttpClient(bool allowAutoRedirect)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = allowAutoRedirect,
            UseCookies = false
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }
}

public enum RadarRating
{
    None,
    Like,
    Dislike
}

public class YouTubeMusicException : Exception
{
    public YouTubeMusicException(string message) : base(message)
    {
    }

    public YouTubeMusicException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public class YouTubeMusicSessionExpiredException : YouTubeMusicException
{
    public YouTubeMusicSessionExpiredException(string message) : base(message)
    {
    }

    public YouTubeMusicSessionExpiredException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
