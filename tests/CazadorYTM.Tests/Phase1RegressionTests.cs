namespace CazadorYTM.Tests;

using System;
using System.IO;
using System.Threading.Tasks;
using CazadorYTM.Core.Services;
using Xunit;

public class Phase1RegressionTests
{
    [Fact]
    public async Task CookieService_SaveCookiesFromTextAsync_PrependsNetscapeHeaderWhenMissing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_cookie_hdr_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var targetPath = Path.Combine(tempDir, "cookies.txt");
            var rawWithoutHeader = ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\tabc123xyz";

            var (success, _, count) = await CookieService.SaveCookiesFromTextAsync(rawWithoutHeader, targetPath);

            Assert.True(success);
            Assert.Equal(1, count);
            var written = await File.ReadAllTextAsync(targetPath);
            Assert.StartsWith("# Netscape HTTP Cookie File", written);
            Assert.Contains("SAPISID\tabc123xyz", written);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task CookieService_ImportCookiesAsync_PrependsNetscapeHeaderWhenMissing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_cookie_imp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var sourcePath = Path.Combine(tempDir, "src.txt");
            var destPath = Path.Combine(tempDir, "dest.txt");
            await File.WriteAllTextAsync(sourcePath, ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSID\tsid_val");

            var (success, _) = await CookieService.ImportCookiesAsync(sourcePath, destPath);

            Assert.True(success);
            var written = await File.ReadAllTextAsync(destPath);
            Assert.StartsWith("# Netscape HTTP Cookie File", written);
            Assert.Contains("SID\tsid_val", written);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void YtDlpArgumentBuilder_DoesNotForcePlayerClientByDefault_AndHonorsExplicitClient()
    {
        var defaultArgs = YtDlpArgumentBuilder.Build(
            formatType: "mp3",
            bitrate: "320K");

        Assert.DoesNotContain("--extractor-args", defaultArgs);
        Assert.DoesNotContain(defaultArgs, a => a.Contains("po_token=web+", StringComparison.OrdinalIgnoreCase));

        var explicitArgs = YtDlpArgumentBuilder.Build(
            formatType: "mp3",
            bitrate: "320K",
            playerClient: "ios");

        var idx = explicitArgs.IndexOf("--extractor-args");
        Assert.True(idx >= 0 && idx + 1 < explicitArgs.Count);
        Assert.Equal("youtube:player_client=ios", explicitArgs[idx + 1]);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PL12345", true)]
    [InlineData("https://music.youtube.com/watch?v=dQw4w9WgXcQ&list=RDAMVM123", true)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", true)]
    [InlineData("https://www.youtube.com/playlist?list=PL12345", false)]
    [InlineData("https://music.youtube.com/playlist?list=PL12345", false)]
    [InlineData("plain search query", false)]
    public void MetadataService_ShouldAddNoPlaylistFlag_DistinguishesSingleVideoFromPlaylist(string input, bool expected)
    {
        Assert.Equal(expected, MetadataService.ShouldAddNoPlaylistFlag(input));
    }

    [Fact]
    public void AppReleaseInfo_DefaultsToCheckSucceededFalse()
    {
        var info = new AppReleaseInfo();
        Assert.False(info.CheckSucceeded);
        Assert.False(info.HasUpdate);
    }
}
