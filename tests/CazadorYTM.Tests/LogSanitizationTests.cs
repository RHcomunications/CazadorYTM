namespace CazadorYTM.Tests;

using System;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;
using Xunit;

public class LogSanitizationTests
{
    [Theory]
    [InlineData("{\"SAPISID\":\"secret_sapisid_val\"}", "secret_sapisid_val")]
    [InlineData("\"LOGIN_INFO\": \"secret_login_info\"", "secret_login_info")]
    [InlineData("Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig", "eyJhbGciOiJIUzI1NiJ9.payload.sig")]
    [InlineData("SAPISID whitespace_secret_token", "whitespace_secret_token")]
    [InlineData("https://example.com/api?cookie=mycookie123&auth=myauth456&api_key=mykey789", "mycookie123")]
    [InlineData("https://example.com/api?auth=myauth456&api_key=mykey789", "myauth456")]
    [InlineData("https://example.com/api?api_key=mykey789", "mykey789")]
    [InlineData("SIDCC=secret_sidcc; OSID=secret_osid; __Secure-OSID=secret_sosid", "secret_sidcc")]
    [InlineData("LSID=secret_lsid; __Host-1PLSID=secret_1plsid; __Host-3PLSID=secret_3plsid; VISITOR_INFO1_LIVE=secret_vis", "secret_1plsid")]
    [InlineData(".youtube.com\tTRUE\t/\tTRUE\t-1\tSAPISID\tneg_exp_secret", "neg_exp_secret")]
    [InlineData("{'Cookie': 'SID=py_single_quote_secret'}", "py_single_quote_secret")]
    [InlineData("{'SAPISID': 'py_sapisid_secret'}", "py_sapisid_secret")]
    [InlineData("SAPISIDHASH 1700000000_abcdef0123456789", "1700000000_abcdef0123456789")]
    [InlineData("http://user:ipv6pass@[::1]:8080/proxy", "ipv6pass")]
    [InlineData("https://rr1.googlevideo.com/videoplayback?ip=203.0.113.42&lsig=AG3C_xAwRQ", "203.0.113.42")]
    [InlineData("https://rr1.googlevideo.com/videoplayback?ip=203.0.113.42&lsig=AG3C_xAwRQ", "AG3C_xAwRQ")]
    [InlineData("C:/Users/TestUser/AppData/cookies.txt", "TestUser")]
    [InlineData("C:\\\\Users\\\\TestUser2\\\\AppData\\\\cookies.txt", "TestUser2")]
    public void SanitizeLogMessage_And_DiagnosticSanitizeText_RedactSensitivePatterns(string input, string secret)
    {
        var logSanitized = Helpers.SanitizeLogMessage(input);
        var diagSanitized = DiagnosticReportService.SanitizeText(input);

        Assert.DoesNotContain(secret, logSanitized, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, diagSanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizeLogMessage_RedactsUserProfilePath()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return;
        }

        var path = System.IO.Path.Combine(userProfile, "AppData", "Roaming", "CazadorYTM", "cookies.txt");
        var sanitized = Helpers.SanitizeLogMessage($"Loading cookies from {path}");

        Assert.DoesNotContain(userProfile, sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<USERPROFILE>", sanitized);
    }
}
