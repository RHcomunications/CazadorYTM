namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.ViewModels;
using Xunit;

public class Phase1GuiRegressionTests
{
    [Fact]
    public async Task RadarViewModel_LoadSectionAsync_NoSessionAndCacheEarlyReturnsClearIsLoading()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_radar_p1_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var cfg = new AppConfig(Path.Combine(tempDir, "config.json"));
            cfg.Set("cookies_browser", "Ninguno");
            var missingCookies = Path.Combine(tempDir, "nonexistent_cookies.txt");

            // 1. No-session early return must clear IsLoading
            using var vmNoSession = new RadarViewModel(
                cfg,
                (_, _) => Task.FromResult(new List<RadarItem>()))
            {
                CookiesPathProvider = () => missingCookies
            };

            await vmNoSession.LoadSectionAsync(RadarSection.History, force: false);
            Assert.False(vmNoSession.IsLoading);
            Assert.False(vmNoSession.HasSessionConnected);

            // 2. Cached-section early return must also clear IsLoading
            var validCookies = Path.Combine(tempDir, "cookies.txt");
            await File.WriteAllTextAsync(validCookies,
                "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\tabc\n.youtube.com\tTRUE\t/\tTRUE\t2147483647\tLOGIN_INFO\tlogin-token");

            int fetchCount = 0;
            using var vmCached = new RadarViewModel(
                cfg,
                (_, _) =>
                {
                    Interlocked.Increment(ref fetchCount);
                    return Task.FromResult(new List<RadarItem>
                    {
                        new() { Id = "vid1", Title = "Track 1", Artist = "Artist 1" }
                    });
                })
            {
                CookiesPathProvider = () => validCookies
            };

            await vmCached.LoadSectionAsync(RadarSection.History, force: false);
            Assert.False(vmCached.IsLoading);
            Assert.Equal(1, fetchCount);

            // Second call hits cache early return
            await vmCached.LoadSectionAsync(RadarSection.History, force: false);
            Assert.False(vmCached.IsLoading);
            Assert.Equal(1, fetchCount);
            Assert.Single(vmCached.FilteredItems);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
