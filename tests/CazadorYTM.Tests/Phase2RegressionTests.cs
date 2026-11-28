namespace CazadorYTM.Tests;

using System;
using System.IO;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using Xunit;

public class Phase2RegressionTests
{
    [Fact]
    public void DiagnosticReportService_SanitizeText_RedactsNetscapeTabCookiesAndQuerySecrets()
    {
        var netscapeLine = ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\tsuper_secret_cookie_val";
        Assert.Equal("<netscape-cookie-line-redacted>", DiagnosticReportService.SanitizeText(netscapeLine));

        var httpOnlyLine = "#HttpOnly_.youtube.com\tTRUE\t/\tTRUE\t1900000000\t__Secure-3PSID\tsecret_httponly";
        Assert.Equal("<netscape-cookie-line-redacted>", DiagnosticReportService.SanitizeText(httpOnlyLine));

        var tabLine = "Cookie dump: SAPISID\tabc987secret __Secure-3PSID psid3_secret __Secure-1PSID psid1_secret and url https://example.com/v?sig=secretSig&po_token=secretPot&id=123";
        var sanitized = DiagnosticReportService.SanitizeText(tabLine);

        Assert.DoesNotContain("abc987secret", sanitized);
        Assert.DoesNotContain("psid3_secret", sanitized);
        Assert.DoesNotContain("psid1_secret", sanitized);
        Assert.DoesNotContain("secretSig", sanitized);
        Assert.DoesNotContain("secretPot", sanitized);
        Assert.Contains("SAPISID <redacted>", sanitized);
        Assert.Contains("__Secure-3PSID <redacted>", sanitized);
        Assert.Contains("__Secure-1PSID <redacted>", sanitized);
        Assert.Contains("sig=<redacted>", sanitized);
        Assert.Contains("po_token=<redacted>", sanitized);
        Assert.Contains("id=123", sanitized);
    }

    [Fact]
    public void BinaryUpdateLogic_ParseFfmpegBuildDate_UsesUtcNotLocalTimezone()
    {
        // 00:30 UTC would shift to previous day in UTC-6 if parsed as Local time!
        var json = "{\"published_at\":\"2026-11-28T00:30:00Z\"}";
        Assert.Equal("2026.11.28", BinaryUpdateLogic.ParseFfmpegBuildDate(json));
    }

    [Theory]
    [InlineData("v1.6.0", "1.6.0", 0)]
    [InlineData("1.6.0", "1.6.0-beta", 1)]
    [InlineData("1.6.0-beta", "1.6.0", -1)]
    [InlineData("1.6.0-rc.1", "1.6.0-beta.2", 1)]
    [InlineData("v2.0.0", "v1.9.9", 1)]
    public void BinaryUpdateHelpers_CompareVersionStrings_HandlesPrefixVAndPrerelease(string remote, string local, int expected)
    {
        Assert.Equal(expected, BinaryUpdateHelpers.CompareVersionStrings(remote, local));
    }

    [Fact]
    public void MetadataHelpers_Score_UsesWordBoundariesWithoutFalsePenalties()
    {
        var alive = new DownloadEntry { Title = "Alive", Uploader = "Pearl Jam - Topic" };
        var discover = new DownloadEntry { Title = "Discover and Recover", Uploader = "Artist - Topic" };
        var liveConcert = new DownloadEntry { Title = "Alive (Live Concert)", Uploader = "Pearl Jam - Topic" };
        var remix = new DownloadEntry { Title = "Track (Remix)", Uploader = "Artist - Topic" };

        Assert.Equal(50, MetadataHelpers.Score(alive));
        Assert.Equal(50, MetadataHelpers.Score(discover));
        Assert.Equal(30, MetadataHelpers.Score(liveConcert)); // 50 - 20 (Live|Concert once)
        Assert.Equal(35, MetadataHelpers.Score(remix));       // 50 - 15 (Remix once, not double-penalized)
    }

    [Theory]
    [InlineData("7 Rings.mp3", "7 Rings", "")]
    [InlineData("99 Problems.mp3", "99 Problems", "")]
    [InlineData("1979 - Smashing Pumpkins.mp3", "Smashing Pumpkins", "1979")]
    [InlineData("01. Artist - Song Title - Club Remix.mp3", "Song Title - Club Remix", "Artist")]
    [InlineData("05 - Artist - My Track.flac", "My Track", "Artist")]
    public void MetadataHelpers_ExtractTitleArtist_PreservesNumericTitlesAndMultiPartTitles(
        string filename, string expectedTitle, string expectedArtist)
    {
        var (title, artist) = MetadataHelpers.ExtractTitleArtist(filename);
        Assert.Equal(expectedTitle, title);
        Assert.Equal(expectedArtist, artist);
    }

    [Fact]
    public void AppConfig_Validate_PreservesConfiguredDestinationFolderEvenWhenOffline()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_cfg_offline_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var cfgPath = Path.Combine(tempDir, "config.json");
            var offlineDrivePath = @"Z:\DisconnectedUsbDrive\Music";
            var cfg1 = new AppConfig(cfgPath);
            cfg1.Set("destination_folder", offlineDrivePath);
            cfg1.Save();

            var cfg2 = new AppConfig(cfgPath);
            Assert.Equal(offlineDrivePath, cfg2.Get("destination_folder", string.Empty));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void AppUpdaterService_GenerateUpdateBatchScript_AbortsBeforeRelaunchIfSecondXcopyFails()
    {
        var script = AppUpdaterService.GenerateUpdateBatchScript(@"C:\Temp\src", @"C:\App", @"C:\Temp");
        Assert.Contains("if errorlevel 1 goto UPDATE_FAILED", script);
        Assert.Contains(":UPDATE_FAILED", script);
    }
}
