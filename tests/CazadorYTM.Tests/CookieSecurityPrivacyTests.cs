namespace CazadorYTM.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using CazadorYTM.Core.Services;
using Xunit;

public class CookieSecurityPrivacyTests
{
    [Fact]
    public void FilterAllowedDomainsNetscape_StripsUnrelatedAndLookalikeDomains_AndDeletedValues()
    {
        var futureExp = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
        var raw = string.Join("\n", new[]
        {
            "# Netscape HTTP Cookie File",
            $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\tSAPISID\tvalid_yt_sapisid",
            $"#HttpOnly_.music.youtube.com\tTRUE\t/\tTRUE\t{futureExp}\tLOGIN_INFO\tvalid_login_info",
            $"accounts.google.com\tFALSE\t/\tTRUE\t{futureExp}\tSID\tvalid_google_sid",
            $".googlevideo.com\tTRUE\t/\tTRUE\t{futureExp}\tGV\tvalid_gv",
            $".bank.example.com\tTRUE\t/\tTRUE\t{futureExp}\tSESSION\tsuper_secret_bank",
            $"github.com\tFALSE\t/\tTRUE\t{futureExp}\tuser_session\tgh_secret",
            $"evilyoutube.com\tFALSE\t/\tTRUE\t{futureExp}\tSAPISID\tspoofed_token",
            $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\tOLD_COOKIE\tdeleted"
        });

        var filtered = CookieService.FilterAllowedDomainsNetscape(raw);

        Assert.Contains("valid_yt_sapisid", filtered);
        Assert.Contains("#HttpOnly_.music.youtube.com", filtered);
        Assert.Contains("valid_login_info", filtered);
        Assert.Contains("valid_google_sid", filtered);
        Assert.Contains("valid_gv", filtered);

        Assert.DoesNotContain("bank.example.com", filtered);
        Assert.DoesNotContain("super_secret_bank", filtered);
        Assert.DoesNotContain("github.com", filtered);
        Assert.DoesNotContain("gh_secret", filtered);
        Assert.DoesNotContain("evilyoutube.com", filtered);
        Assert.DoesNotContain("spoofed_token", filtered);
        Assert.DoesNotContain("OLD_COOKIE", filtered);
    }

    [Fact]
    public async Task SaveCookiesFromTextAsync_FiltersDomains_AndDeletesResidualJsonWhenAsJsonFalse()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cazador_t5_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var txtPath = Path.Combine(dir, "cookies.txt");
            var jsonPath = Path.Combine(dir, "cookies.json");
            var futureExp = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();

            var mixed = string.Join("\n", new[]
            {
                $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\t__Secure-3PAPISID\tyt_token_123",
                $"mybank.com\tFALSE\t/\tTRUE\t{futureExp}\tAUTH\tbank_secret_999"
            });

            var firstSave = await CookieService.SaveCookiesFromTextAsync(mixed, txtPath, asJson: true);
            Assert.True(firstSave.Success);
            Assert.True(File.Exists(jsonPath));
            Assert.DoesNotContain("mybank.com", File.ReadAllText(txtPath));
            Assert.DoesNotContain("mybank.com", File.ReadAllText(jsonPath));

            // Saving again with asJson: false must remove residual cookies.json
            var secondSave = await CookieService.SaveCookiesFromTextAsync(mixed, txtPath, asJson: false);
            Assert.True(secondSave.Success);
            Assert.False(File.Exists(jsonPath));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task SaveCookiesFromTextAsync_WithOnlyUnrelatedDomains_RejectsWithoutOverwriting()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cazador_t5_reject_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var txtPath = Path.Combine(dir, "cookies.txt");
            await File.WriteAllTextAsync(txtPath, "existing_content");
            var futureExp = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();

            var unrelatedOnly = $"mail.example.org\tFALSE\t/\tTRUE\t{futureExp}\tSID\tmail_token";
            var res = await CookieService.SaveCookiesFromTextAsync(unrelatedOnly, txtPath, asJson: false);

            Assert.False(res.Success);
            Assert.Equal("existing_content", await File.ReadAllTextAsync(txtPath));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void GetCookiesStatus_RequiresYouTubeDomain_NonExpired_AndDetectsSecure3PApisid()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cazador_t5_status_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var txtPath = Path.Combine(dir, "cookies.txt");
            var futureExp = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
            var pastExp = DateTimeOffset.UtcNow.AddDays(-10).ToUnixTimeSeconds();

            // Non-YouTube domain + expired YouTube cookie -> must NOT report HasYouTubeAuthCookies
            File.WriteAllText(txtPath, string.Join("\n", new[]
            {
                $"other.com\tFALSE\t/\tTRUE\t{futureExp}\tSAPISID\tnot_yt",
                $".youtube.com\tTRUE\t/\tTRUE\t{pastExp}\tLOGIN_INFO\texpired_token"
            }));

            var statusInvalid = CookieService.GetCookiesStatus(txtPath);
            Assert.False(statusInvalid.HasYouTubeAuthCookies);
            Assert.Empty(statusInvalid.DetectedAuthKeys);

            // Valid non-expired __Secure-3PAPISID on .youtube.com -> must be detected
            File.WriteAllText(txtPath, $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\t__Secure-3PAPISID\tvalid_3papisid");
            var statusValid = CookieService.GetCookiesStatus(txtPath);
            Assert.True(statusValid.HasYouTubeAuthCookies);
            Assert.Contains("__Secure-3PAPISID", statusValid.DetectedAuthKeys);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Theory]
    [InlineData("chrome", true)]
    [InlineData("Firefox", true)]
    [InlineData("EDGE", true)]
    [InlineData("opera", true)]
    [InlineData("brave", true)]
    [InlineData("vivaldi", true)]
    [InlineData("chromium", true)]
    [InlineData("Ninguno", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("chrome:C:\\other_profile", false)]
    [InlineData("firefox:/tmp/profile", false)]
    [InlineData("chrome+gnome", false)]
    [InlineData("--exec", false)]
    public void BrowserWhitelist_AllowsOnlySupportedBrowsers_AndBlocksInjection(string browser, bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, CookieService.IsAllowedBrowser(browser));

        var args = new List<string>();
        YtDlpArgumentBuilder.AppendCookieArgs(args, cookiesPath: null, cookiesBrowser: browser);

        if (expectedAllowed)
        {
            Assert.Equal(new[] { "--cookies-from-browser", browser.ToLowerInvariant() }, args);
        }
        else
        {
            Assert.Empty(args);
        }
    }

    [Fact]
    public void SharedHttpClients_DisableAutomaticCookieContainer()
    {
        var ytmField = typeof(YouTubeMusicClient).GetField("SharedHttp", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(ytmField);
        var ytmClient = Assert.IsType<HttpClient>(ytmField!.GetValue(null));

        Assert.False(ExtractSocketsHandler(ytmClient).UseCookies);
        Assert.False(ExtractSocketsHandler(SharedHttpClient.GitHubAndDownloads).UseCookies);
        Assert.False(ExtractSocketsHandler(SharedHttpClient.Metadata).UseCookies);
    }

    private static SocketsHttpHandler ExtractSocketsHandler(HttpClient client)
    {
        var handlerField = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(handlerField);
        var handler = handlerField!.GetValue(client);
        return Assert.IsType<SocketsHttpHandler>(handler);
    }
}
