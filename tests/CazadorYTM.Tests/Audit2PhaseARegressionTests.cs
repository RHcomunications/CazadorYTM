namespace CazadorYTM.Tests;

using System;
using System.IO;
using CazadorYTM.Core.Services;
using Xunit;

public class Audit2PhaseARegressionTests
{
    [Fact]
    public void BinaryManager_ResolveCookiesPath_HonorsExplicitProvidedPath()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_bm_cookies_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var customCookies = Path.Combine(tempDir, "custom_cookies.txt");
            File.WriteAllText(customCookies, "# Netscape HTTP Cookie File\n");

            var resolved = BinaryManager.ResolveCookiesPath(customCookies);
            Assert.Equal(customCookies, resolved);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void DownloadEngine_CleanupTempFiles_MatchesOnlyNumericFormatSuffixes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_clean_tmp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Should be deleted: prefix "Track.f mix" matches after stripping ".f140" and ".part"
            var matchingPart = Path.Combine(tempDir, "Track.f mix.f140.mp4.part");
            // Should NOT be deleted: different prefix
            var unrelatedPart = Path.Combine(tempDir, "OtherSong.f140.mp4.part");

            File.WriteAllText(matchingPart, "partial");
            File.WriteAllText(unrelatedPart, "other");

            DownloadEngine.CleanupTempFiles(tempDir, prefix: "Track.f mix");

            Assert.False(File.Exists(matchingPart));
            Assert.True(File.Exists(unrelatedPart));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
