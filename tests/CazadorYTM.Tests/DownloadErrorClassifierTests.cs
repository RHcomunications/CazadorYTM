namespace CazadorYTM.Tests;

using System;
using CazadorYTM.Core.Services;
using Xunit;

public class DownloadErrorClassifierTests
{
    [Theory]
    [InlineData("ERROR: [youtube] dQw4w9WgXcQ: Video unavailable. This video is private", 1, DownloadErrorCategory.VideoUnavailableOrPrivate)]
    [InlineData("ERROR: HTTP Error 404: Not Found", 1, DownloadErrorCategory.VideoUnavailableOrPrivate)]
    [InlineData("ERROR: [youtube] abc123: Sign in to confirm your age. This video may be inappropriate", 1, DownloadErrorCategory.AgeOrLoginRequired)]
    [InlineData("ERROR: [youtube] abc123: Sign in to confirm you're not a bot", 1, DownloadErrorCategory.AgeOrLoginRequired)]
    [InlineData("ERROR: Failed to decrypt with DPAPI", 1, DownloadErrorCategory.CookiesExpiredOrInvalid)]
    [InlineData("ERROR: HTTP Error 401: Unauthorized - cookies have expired", 1, DownloadErrorCategory.CookiesExpiredOrInvalid)]
    [InlineData("ERROR: Unable to download webpage: <urlopen error [Errno 11001] getaddrinfo failed>", 1, DownloadErrorCategory.NetworkError)]
    [InlineData("", -999, DownloadErrorCategory.NetworkError)]
    [InlineData("ERROR: ffprobe and ffmpeg not found. Please install or provide the path", 1, DownloadErrorCategory.FfmpegMissingOrError)]
    [InlineData("ERROR: Postprocessing: Error converting audio with ffmpeg exited with code 1", 1, DownloadErrorCategory.FfmpegMissingOrError)]
    [InlineData("ERROR: unable to open for writing: [Errno 28] No space left on device", 1, DownloadErrorCategory.DiskFullOrInvalidPath)]
    [InlineData("ERROR: [WinError 5] Access is denied", 1, DownloadErrorCategory.DiskFullOrInvalidPath)]
    [InlineData("ERROR: Unable to extract uploader id; please update yt-dlp", 1, DownloadErrorCategory.YtDlpOutdated)]
    [InlineData("ERROR: [youtube] xyz: Requested format is not available (nsig extraction failed)", 1, DownloadErrorCategory.YtDlpOutdated)]
    [InlineData("ERROR: [youtube] xyz: HTTP Error 403: Forbidden", 1, DownloadErrorCategory.YtDlpOutdated)]
    [InlineData("ERROR: [youtube] xyz: The uploader has not made this video available in your country", 1, DownloadErrorCategory.GeoBlocked)]
    [InlineData("ERROR: some unexpected engine failure xyz", 1, DownloadErrorCategory.Unknown)]
    [InlineData("", 1, DownloadErrorCategory.Unknown)]
    public void DetectCategory_ClassifiesAllCommonYtDlpAndFfmpegErrors(
        string stderr, int exitCode, DownloadErrorCategory expected)
    {
        var category = DownloadErrorClassifier.DetectCategory(stderr, exitCode);
        Assert.Equal(expected, category);
    }

    [Fact]
    public void Classify_UnknownCategory_IncludesGenericFriendlyMessageAndTechnicalDetail()
    {
        var result = DownloadErrorClassifier.Classify("ERROR: unexpected codec quirk 999", 1);

        Assert.Equal(DownloadErrorCategory.Unknown, result.Category);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("unexpected codec quirk 999", result.TechnicalDetail);
        Assert.Contains("1", result.TechnicalDetail);
        Assert.Contains("unexpected codec quirk 999", result.FriendlyMessage);
    }

    [Fact]
    public void SanitizeForDisplay_RemovesLocalPathsAndCookieSecrets()
    {
        var raw = @"ERROR: unable to open C:\Users\artik\AppData\Roaming\CazadorYTM\cookies.txt with SAPISID=super_secret_token_123 and Cookie: SID=abc999";

        var sanitized = DownloadErrorClassifier.SanitizeForDisplay(raw);

        Assert.DoesNotContain(@"C:\Users\artik", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cookies.txt", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("super_secret_token_123", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("abc999", sanitized, StringComparison.Ordinal);
        Assert.Contains("<ruta>", sanitized);
    }

    [Fact]
    public void Classify_AllKnownCategories_ReturnDistinctNonEmptyFriendlyMessages()
    {
        var samples = new[]
        {
            ("Video unavailable", DownloadErrorCategory.VideoUnavailableOrPrivate),
            ("Sign in to confirm your age", DownloadErrorCategory.AgeOrLoginRequired),
            ("DPAPI failed to decrypt", DownloadErrorCategory.CookiesExpiredOrInvalid),
            ("getaddrinfo failed", DownloadErrorCategory.NetworkError),
            ("ffmpeg not found", DownloadErrorCategory.FfmpegMissingOrError),
            ("No space left on device", DownloadErrorCategory.DiskFullOrInvalidPath),
            ("nsig extraction failed", DownloadErrorCategory.YtDlpOutdated),
            ("not available in your country", DownloadErrorCategory.GeoBlocked)
        };

        foreach (var (stderr, expectedCategory) in samples)
        {
            var res = DownloadErrorClassifier.Classify(stderr, 1);
            Assert.Equal(expectedCategory, res.Category);
            Assert.False(string.IsNullOrWhiteSpace(res.FriendlyMessage));
            Assert.DoesNotContain("Código de salida: 1", res.FriendlyMessage);
            Assert.Contains("1", res.TechnicalDetail);
        }
    }
}
