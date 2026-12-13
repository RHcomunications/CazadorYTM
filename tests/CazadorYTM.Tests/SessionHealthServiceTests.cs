namespace CazadorYTM.Tests;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CazadorYTM.Core.Services;
using Xunit;

public class SessionHealthServiceTests : IDisposable
{
    private readonly string _tempDir;
    private static readonly DateTimeOffset FixedNow = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private const long FutureExp = 1_900_000_000;
    private const long PastExp = 1_700_000_000;

    public SessionHealthServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cazador_session_health_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    private string WriteCookies(string content, string name = "cookies.txt")
    {
        var path = Path.Combine(_tempDir, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void CheckLocal_NoFile_ReturnsNoFile()
    {
        var svc = new SessionHealthService(() => FixedNow, (_, _) => throw new InvalidOperationException());
        Assert.Equal(SessionHealthStatus.NoFile, svc.CheckLocal(null).Status);
        Assert.Equal(SessionHealthStatus.NoFile, svc.CheckLocal(Path.Combine(_tempDir, "missing.txt")).Status);
    }

    [Fact]
    public void CheckLocal_MissingLoginInfo_ReturnsMissingLoginInfo()
    {
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tsapisid-secret\n");
        var svc = new SessionHealthService(() => FixedNow, (_, _) => throw new InvalidOperationException());

        var result = svc.CheckLocal(path);

        Assert.Equal(SessionHealthStatus.MissingLoginInfo, result.Status);
        Assert.Null(YouTubeMusicSession.TryCreate(path, now: FixedNow));
    }

    [Fact]
    public void CheckLocal_ExpiredAuthCookies_ReturnsExpiredWithoutLeakingValues()
    {
        const string sapisidSecret = "SUPER_SECRET_SAPISID_VALUE_999";
        const string loginSecret = "SUPER_SECRET_LOGIN_INFO_VALUE_888";
        var path = WriteCookies(
            "# Netscape HTTP Cookie File\r\n" +
            $".youtube.com\tTRUE\t/\tTRUE\t{PastExp}\tSAPISID\t{sapisidSecret}\r\n" +
            $".youtube.com\tTRUE\t/\tTRUE\t{PastExp}\tLOGIN_INFO\t{loginSecret}\r\n");

        var svc = new SessionHealthService(() => FixedNow, (_, _) => throw new InvalidOperationException());
        var result = svc.CheckLocal(path);

        Assert.Equal(SessionHealthStatus.Expired, result.Status);
        Assert.True(result.IsLocalExpiration);
        Assert.NotNull(result.ExpiredAuthCookies);
        Assert.Contains("LOGIN_INFO", result.ExpiredAuthCookies!);
        Assert.Contains("SAPISID", result.ExpiredAuthCookies!);

        var serialized = JsonSerializer.Serialize(result) + " " + result;
        Assert.DoesNotContain(sapisidSecret, serialized);
        Assert.DoesNotContain(loginSecret, serialized);
    }

    [Fact]
    public void TryCreate_PrefersValidDuplicateAndRedactsToStringAndRejectsGoogleDomain()
    {
        const string sapisidSecret = "SECRET_SAPISID_777";
        const string loginSecret = "SECRET_LOGIN_666";
        var path = WriteCookies(
            "# Netscape HTTP Cookie File\r\n" +
            $".youtube.com\tTRUE\t/\tTRUE\t{PastExp}\tSAPISID\told-expired\r\n" +
            $"music.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\t{sapisidSecret}\r\n" +
            $".youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\t{loginSecret}\r\n" +
            $".google.com\tTRUE\t/\tTRUE\t{FutureExp}\tSID\tgoogle-sid-should-not-leak\r\n");

        var session = YouTubeMusicSession.TryCreate(path, now: FixedNow);
        Assert.NotNull(session);
        Assert.Equal(sapisidSecret, session!.Sapisid);
        Assert.DoesNotContain("google-sid-should-not-leak", session.CookieHeader);
        Assert.DoesNotContain(sapisidSecret, session.ToString());
        Assert.DoesNotContain(loginSecret, session.ToString());
    }

    [Fact]
    public async Task CheckAsync_CachesConnectedFor5Min_AndOfflineFor30Sec_AndInvalidatesOnContentChange()
    {
        var currentNow = FixedNow;
        var probeCalls = 0;
        var nextStatus = new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "Arturo");

        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tsec1\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tlog1\n");

        var svc = new SessionHealthService(
            () => currentNow,
            (_, _) =>
            {
                Interlocked.Increment(ref probeCalls);
                return Task.FromResult(nextStatus);
            });

        var r1 = await svc.CheckAsync(path);
        Assert.Equal(SessionHealthStatus.Connected, r1.Status);
        Assert.Equal("Arturo", r1.AccountName);
        Assert.Equal(1, probeCalls);

        // Within 5 min -> cached
        currentNow = currentNow.AddMinutes(4);
        var r2 = await svc.CheckAsync(path);
        Assert.Equal(SessionHealthStatus.Connected, r2.Status);
        Assert.Equal(1, probeCalls);

        // After 5 min -> re-probes (now offline)
        currentNow = currentNow.AddMinutes(2);
        nextStatus = new SessionHealthResult(SessionHealthStatus.ConnectedOffline);
        var r3 = await svc.CheckAsync(path);
        Assert.Equal(SessionHealthStatus.ConnectedOffline, r3.Status);
        Assert.Equal(2, probeCalls);

        // ConnectedOffline cached for 30s, expires at 31s
        currentNow = currentNow.AddSeconds(20);
        await svc.CheckAsync(path);
        Assert.Equal(2, probeCalls);

        currentNow = currentNow.AddSeconds(15);
        nextStatus = new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "Arturo");
        var r4 = await svc.CheckAsync(path);
        Assert.Equal(SessionHealthStatus.Connected, r4.Status);
        Assert.Equal(3, probeCalls);

        // Content change busts cache immediately via SHA-256
        WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tsec2\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tlog2\n");
        await svc.CheckAsync(path);
        Assert.Equal(4, probeCalls);

        // Explicit Invalidate busts cache
        svc.Invalidate();
        await svc.CheckAsync(path);
        Assert.Equal(5, probeCalls);
    }

    [Fact]
    public async Task CheckAsync_CoalescesConcurrentCallers_SingleFlight()
    {
        var probeCalls = 0;
        var gate = new TaskCompletionSource<SessionHealthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tsec1\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tlog1\n");

        var svc = new SessionHealthService(
            () => FixedNow,
            (_, _) =>
            {
                Interlocked.Increment(ref probeCalls);
                return gate.Task;
            });

        var t1 = svc.CheckAsync(path);
        var t2 = svc.CheckAsync(path);
        gate.SetResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "Arturo"));

        var results = await Task.WhenAll(t1, t2);
        Assert.Equal(1, probeCalls);
        Assert.All(results, r => Assert.Equal("Arturo", r.AccountName));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"responseContext\":{},\"actions\":[{\"openPopupAction\":{\"popup\":{\"multiPageMenuRenderer\":{\"header\":{\"activeAccountHeaderRenderer\":{\"accountName\":{\"runs\":[{\"text\":\"Arturo\"},{\"text\":\" Music\"}]}}}}}}}]}", SessionHealthStatus.Connected, "Arturo Music")]
    [InlineData(HttpStatusCode.OK, "{\"responseContext\":{},\"actions\":[{\"openPopupAction\":{\"popup\":{\"multiPageMenuRenderer\":{\"header\":{\"activeAccountHeaderRenderer\":{\"accountName\":{\"simpleText\":\"Simple\\nName\"}}}}}}}]}", SessionHealthStatus.Connected, "SimpleName")]
    [InlineData(HttpStatusCode.OK, "{\"responseContext\":{},\"actions\":[{\"signInEndpoint\":{}}]}", SessionHealthStatus.Expired, null)]
    [InlineData(HttpStatusCode.Unauthorized, "{}", SessionHealthStatus.Expired, null)]
    [InlineData(HttpStatusCode.Forbidden, "{}", SessionHealthStatus.Expired, null)]
    [InlineData(HttpStatusCode.OK, "<html><body>Captive Portal Login</body></html>", SessionHealthStatus.ConnectedOffline, null)]
    [InlineData(HttpStatusCode.Found, "", SessionHealthStatus.ConnectedOffline, null)]
    [InlineData(HttpStatusCode.BadRequest, "{\"error\":\"stale clientVersion\"}", SessionHealthStatus.ConnectedOffline, null)]
    [InlineData(HttpStatusCode.ServiceUnavailable, "", SessionHealthStatus.ConnectedOffline, null)]
    public async Task ProbeAccountAsync_ClassifiesResponsesCorrectly(
        HttpStatusCode statusCode,
        string body,
        SessionHealthStatus expectedStatus,
        string? expectedAccount)
    {
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n");
        var session = YouTubeMusicSession.TryCreate(path, now: FixedNow)!;
        var handler = new StubHandler(_ => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        });
        var client = new YouTubeMusicClient(session, "es", new HttpClient(handler));

        var result = await client.ProbeAccountAsync();

        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedAccount, result.AccountName);
    }

    [Fact]
    public async Task ProbeAccountAsync_NetworkError_ReturnsConnectedOffline()
    {
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n");
        var session = YouTubeMusicSession.TryCreate(path, now: FixedNow)!;
        var handler = new StubHandler(_ => throw new HttpRequestException("No internet"));
        var client = new YouTubeMusicClient(session, "es", new HttpClient(handler));

        var result = await client.ProbeAccountAsync();

        Assert.Equal(SessionHealthStatus.ConnectedOffline, result.Status);
    }

    [Fact]
    public async Task CookieService_JsonExportAndImport_RoundTripsWithBomPascalCaseAndNullSecure()
    {
        var srcTxt = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}.5\tSAPISID\tsec-abc\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}.75\tLOGIN_INFO\tlog-xyz\n",
            "src.txt");

        // Decimal expiration must be treated as valid (not expired)
        var local = new SessionHealthService(() => FixedNow, (_, _) => throw new InvalidOperationException()).CheckLocal(srcTxt);
        Assert.Equal(SessionHealthStatus.ConnectedOffline, local.Status);

        // Export as JSON and re-import
        var exportedJson = Path.Combine(_tempDir, "exported.json");
        var expRes = await CookieService.ExportCookiesAsync(srcTxt, exportedJson, asJson: true);
        Assert.True(expRes.Success);

        var reimportedTxt = Path.Combine(_tempDir, "reimported.txt");
        var impRes = await CookieService.ImportCookiesAsync(exportedJson, reimportedTxt);
        Assert.True(impRes.Success);

        var session = YouTubeMusicSession.TryCreate(reimportedTxt, now: FixedNow);
        Assert.NotNull(session);
        Assert.Equal("sec-abc", session!.Sapisid);

        // UTF-8 BOM + legacy PascalCase JSON + "secure": null must succeed without throwing
        var bomJsonPath = Path.Combine(_tempDir, "bom_pascal.json");
        var bomJson = "\uFEFF[{\"Domain\":\".youtube.com\",\"Path\":\"/\",\"Secure\":null,\"Expiration\":1900000000,\"Name\":\"SAPISID\",\"Value\":\"bom-sec\"},{\"Domain\":\".youtube.com\",\"Path\":\"/\",\"Secure\":\"true\",\"Expiration\":1900000000,\"Name\":\"LOGIN_INFO\",\"Value\":\"bom-log\"}]";
        File.WriteAllText(bomJsonPath, bomJson, new UTF8Encoding(true));

        var bomTarget = Path.Combine(_tempDir, "bom_out.txt");
        var bomRes = await CookieService.ImportCookiesAsync(bomJsonPath, bomTarget);
        Assert.True(bomRes.Success);
        Assert.NotNull(YouTubeMusicSession.TryCreate(bomTarget, now: FixedNow));
    }

    [Theory]
    [InlineData("--netrc-cmd \"cmd /c whoami\"")]
    [InlineData("--ppa ffmpeg:-i")]
    [InlineData("-a cookies.txt")]
    [InlineData("-io out.mp3")]
    [InlineData("--print-traffic")]
    [InlineData("-v")]
    [InlineData("--no-check-certificates")]
    [InlineData("--ffmpeg-location C:\\evil")]
    public void YtDlpArgumentBuilder_BlocksDangerousRawArgsAndShortClusters(string rawArgs)
    {
        Assert.Throws<ArgumentException>(() =>
            YtDlpArgumentBuilder.Build(formatType: "mp3", bitrate: "320K", rawArgs: rawArgs));
    }

    [Fact]
    public void Sanitizers_RedactPrefixedNetscapeLines_SapisidHash_RotatingCookies_AndSocks5Credentials()
    {
        var logLine = "[2026-12-01 10:00:00] [INFO] .youtube.com\tTRUE\t/\tTRUE\t1900000000\tSAPISID\tSECRET_NETSCAPE_VAL";
        var authLine = "Authorization: SAPISIDHASH 1700000000_deadbeef123456 Cookie: __Secure-1PSIDTS=SECRET_TS_VAL";
        var proxyLine = "Error connecting to socks5://myuser:MY_SECRET_PASS@127.0.0.1:1080";

        var diagLog = DiagnosticReportService.SanitizeText(logLine);
        Assert.DoesNotContain("SECRET_NETSCAPE_VAL", diagLog);

        var diagAuth = DiagnosticReportService.SanitizeText(authLine);
        Assert.DoesNotContain("deadbeef123456", diagAuth);
        Assert.DoesNotContain("SECRET_TS_VAL", diagAuth);

        var logSanitized = CazadorYTM.Core.Helpers.SanitizeLogMessage(proxyLine + " " + authLine + " " + logLine);
        Assert.DoesNotContain("MY_SECRET_PASS", logSanitized);
        Assert.DoesNotContain("deadbeef123456", logSanitized);
        Assert.DoesNotContain("SECRET_TS_VAL", logSanitized);
        Assert.DoesNotContain("SECRET_NETSCAPE_VAL", logSanitized);
    }

    [Fact]
    public async Task CheckAsync_ForceRefreshIncrementsGeneration_SoStaleProbeCannotOverwriteCache()
    {
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tsec1\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tlog1\n");

        var callNum = 0;
        var firstGate = new TaskCompletionSource<SessionHealthResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var svc = new SessionHealthService(
            () => FixedNow,
            (_, _) =>
            {
                var n = Interlocked.Increment(ref callNum);
                if (n == 1) return firstGate.Task;
                return Task.FromResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "FreshAccount"));
            });

        var staleTask = svc.CheckAsync(path);
        var freshResult = await svc.CheckAsync(path, forceRefresh: true);
        Assert.Equal("FreshAccount", freshResult.AccountName);

        // Now release the stale probe with Expired; cache must stay FreshAccount
        firstGate.SetResult(new SessionHealthResult(SessionHealthStatus.Expired));
        await staleTask;

        var cached = svc.GetCachedResult(path);
        Assert.NotNull(cached);
        Assert.Equal(SessionHealthStatus.Connected, cached!.Status);
        Assert.Equal("FreshAccount", cached.AccountName);
    }

    [Fact]
    public async Task GetCachedResult_ReturnsNull_WhenCookiesFileChangesOrIsDeleted()
    {
        var path = WriteCookies(
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tinitial_val\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tinitial_log\n");

        var svc = new SessionHealthService(
            () => FixedNow,
            (_, _) => Task.FromResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "CachedUser")));

        await svc.CheckAsync(path);
        Assert.NotNull(svc.GetCachedResult(path));

        // Modify file externally -> SHA-256 changes -> cache must invalidate
        File.WriteAllText(path,
            $"# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tSAPISID\tupdated_val\n.youtube.com\tTRUE\t/\tTRUE\t{FutureExp}\tLOGIN_INFO\tupdated_log\n");
        Assert.Null(svc.GetCachedResult(path));

        // Re-populate and then delete file -> cache must return null
        await svc.CheckAsync(path);
        Assert.NotNull(svc.GetCachedResult(path));
        File.Delete(path);
        Assert.Null(svc.GetCachedResult(path));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }
}
