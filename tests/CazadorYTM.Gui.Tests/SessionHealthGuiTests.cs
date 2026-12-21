namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Services;
using CazadorYTM.Gui.ViewModels;
using Xunit;

[Collection("WPF")]
public class SessionHealthGuiTests : IDisposable
{
    private readonly string _tempDir;

    public SessionHealthGuiTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cazador_session_gui_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
    }

    private (AppConfig Config, string ConfigPath, string CookiesPath) CreateConfigWithCookies(string? cookieLines, string browser = "Ninguno")
    {
        var cfgPath = Path.Combine(_tempDir, $"cfg_{Guid.NewGuid():N}.json");
        var cookiesPath = Path.Combine(_tempDir, $"cookies_{Guid.NewGuid():N}.txt");
        if (cookieLines != null)
        {
            File.WriteAllText(cookiesPath, cookieLines, new UTF8Encoding(false));
        }

        var cfg = new AppConfig(cfgPath);
        cfg.Set("cookies_path", cookiesPath);
        cfg.Set("cookies_browser", browser);
        cfg.Save();
        return (cfg, cfgPath, cookiesPath);
    }

    [Fact]
    public async Task CookiesManagerViewModel_ShowsConnectedAccountAndForcesRefreshOnCheckSession()
    {
        var (cfg, _, cookiesPath) = CreateConfigWithCookies(
            "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n");

        var probeCalls = 0;
        var health = new SessionHealthService(
            () => DateTimeOffset.UtcNow,
            (_, _) =>
            {
                probeCalls++;
                return Task.FromResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "Arturo YTM"));
            });

        var vm = new CookiesManagerViewModel(cfg, health)
        {
            CookiesPathProvider = () => cookiesPath
        };
        vm.RefreshStatus();
        await vm.CheckSessionAsync(forceRefresh: true);

        Assert.Equal("Arturo YTM", vm.ConnectedAccountName);
        Assert.Contains("Arturo YTM", vm.StatusSummary);
        Assert.False(vm.IsCheckingSession);
        Assert.True(probeCalls >= 1);
    }

    [Fact]
    public async Task CookiesManagerViewModel_SaveManualAndDelete_UsesProviderPathAndResetsBrowser()
    {
        var (cfg, _, cookiesPath) = CreateConfigWithCookies(null, browser: "Chrome");
        var health = new SessionHealthService(
            () => DateTimeOffset.UtcNow,
            (_, _) => Task.FromResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "CustomPathUser")));

        var vm = new CookiesManagerViewModel(cfg, health)
        {
            CookiesPathProvider = () => cookiesPath
        };
        vm.RefreshStatus();
        vm.ManualCookiesText =
            "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n";

        await vm.SaveManualCookies();

        Assert.True(File.Exists(cookiesPath));
        Assert.Equal(cookiesPath, vm.CurrentCookiesPath);
        Assert.True(vm.HasActiveCookies);

        WpfTestHost.Run(() => vm.DeleteCookies());

        Assert.False(File.Exists(cookiesPath));
        Assert.Equal("Ninguno", cfg.Get("cookies_browser", string.Empty));
        Assert.False(vm.HasActiveCookies);
    }

    [Fact]
    public void CookiesManagerViewModel_RefreshStatus_AlwaysUsesDefaultPathRegardlessOfConfig()
    {
        var (cfg, _, _) = CreateConfigWithCookies(null, browser: "Ninguno");
        var vm = new CookiesManagerViewModel(cfg, new SessionHealthService());

        vm.RefreshStatus();

        Assert.Equal(Helpers.GetDefaultCookiesPath(), vm.CurrentCookiesPath);
    }

    [Fact]
    public async Task RadarViewModel_OnTabActivated_ConnectedOffline_KeepsActionsOptimisticallyEnabledAndAnnouncesOnce()
    {
        var (cfg, _, cookiesPath) = CreateConfigWithCookies(
            "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n");

        var health = new SessionHealthService(
            () => DateTimeOffset.UtcNow,
            (_, _) => Task.FromResult(new SessionHealthResult(SessionHealthStatus.ConnectedOffline)));

        var announcements = new List<string>();
        using var vm = new RadarViewModel(cfg, sessionHealth: health, announce: msg => announcements.Add(msg))
        {
            CookiesPathProvider = () => cookiesPath
        };

        await vm.OnTabActivatedAsync();
        await vm.OnTabActivatedAsync(); // second activation with identical status should not double-announce

        Assert.True(vm.HasSessionConnected);
        Assert.False(vm.IsSessionExpired);
        Assert.Single(announcements);
        Assert.Equal(LocalizationService.Instance["SessionStatusConnectedOffline"], announcements[0]);
    }

    [Fact]
    public async Task RadarViewModel_OnTabActivated_NoFileWithBrowserFallback_PreservesHasSessionConnected()
    {
        var (cfg, _, missingCookiesPath) = CreateConfigWithCookies(null, browser: "Firefox");
        var health = new SessionHealthService();
        var announcements = new List<string>();

        using var vm = new RadarViewModel(cfg, sessionHealth: health, announce: msg => announcements.Add(msg))
        {
            CookiesPathProvider = () => missingCookiesPath
        };
        await vm.OnTabActivatedAsync();

        Assert.True(vm.HasSessionConnected);
        Assert.False(vm.IsSessionExpired);
        Assert.Single(announcements);
        Assert.Contains("Firefox", announcements[0]);
    }

    [Fact]
    public async Task MainViewModel_StartupSessionCheck_SilentWhenConnected_AnnouncesWhenExpired()
    {
        var (_, cfgConnectedPath, cookiesConnectedPath) = CreateConfigWithCookies(
            "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t0\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t0\tLOGIN_INFO\tlog\n");
        var announcementsConnected = new List<string>();
        var healthConnected = new SessionHealthService(
            () => DateTimeOffset.UtcNow,
            (_, _) => Task.FromResult(new SessionHealthResult(SessionHealthStatus.Connected, AccountName: "Arturo")));

        MainViewModel? mainConnected = null;
        WpfTestHost.Run(() =>
        {
            mainConnected = new MainViewModel(cfgConnectedPath, enableAutoUpdateCheck: false, sessionHealth: healthConnected, announce: m => announcementsConnected.Add(m))
            {
                CookiesPathProvider = () => cookiesConnectedPath
            };
        });
        try
        {
            await mainConnected!.CheckSessionOnStartupAsync(delayMs: 0);
        }
        finally
        {
            WpfTestHost.Run(() => mainConnected?.Dispose());
        }
        Assert.Empty(announcementsConnected);

        var (_, cfgExpiredPath, cookiesExpiredPath) = CreateConfigWithCookies(
            "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t1700000000\tSAPISID\tsec\n.youtube.com\tTRUE\t/\tTRUE\t1700000000\tLOGIN_INFO\tlog\n");
        var announcementsExpired = new List<string>();
        var healthExpired = new SessionHealthService();

        MainViewModel? mainExpired = null;
        WpfTestHost.Run(() =>
        {
            mainExpired = new MainViewModel(cfgExpiredPath, enableAutoUpdateCheck: false, sessionHealth: healthExpired, announce: m => announcementsExpired.Add(m))
            {
                CookiesPathProvider = () => cookiesExpiredPath
            };
        });
        try
        {
            await mainExpired!.CheckSessionOnStartupAsync(delayMs: 0);
        }
        finally
        {
            WpfTestHost.Run(() => mainExpired?.Dispose());
        }
        Assert.Single(announcementsExpired);
        Assert.Equal(LocalizationService.Instance["SessionStatusExpired"], announcementsExpired[0]);
    }

    [Fact]
    public void RadarView_FocusVisibleFallbackControl_FocusesActiveCardButtonWhenListHidden()
    {
        var (cfgNoSession, _, _) = CreateConfigWithCookies(null, browser: "Ninguno");
        WpfTestHost.Run(() =>
        {
            using var vm = new RadarViewModel(cfgNoSession, checkSessionConnected: () => false);
            var view = new CazadorYTM.Gui.Views.RadarView { DataContext = vm };
            view.Measure(new System.Windows.Size(800, 600));
            view.Arrange(new System.Windows.Rect(0, 0, 800, 600));
            view.UpdateLayout();

            // No session -> BtnRadarConnect
            vm.HasSessionConnected = false;
            vm.IsSessionExpired = false;
            view.UpdateLayout();
            var focusedNoSession = view.FocusVisibleFallbackControl() as System.Windows.FrameworkElement;
            Assert.NotNull(focusedNoSession);
            Assert.Equal("BtnRadarConnect", focusedNoSession!.Name);

            // Expired session -> BtnRadarUpdateCookies
            vm.IsSessionExpired = true;
            view.UpdateLayout();
            var focusedExpired = view.FocusVisibleFallbackControl() as System.Windows.FrameworkElement;
            Assert.NotNull(focusedExpired);
            Assert.Equal("BtnRadarUpdateCookies", focusedExpired!.Name);
        });
    }

    [Fact]
    public void PlayerViewModel_ShortcutsExposeShuffleStateAndAnnounceGlobally()
    {
        WpfTestHost.Run(() =>
        {
            var prevRepeat = AudioPlayerService.Instance.RepeatMode;
            var prevShuffle = AudioPlayerService.Instance.IsShuffle;
            var prevSpeed = AudioPlayerService.Instance.SpeedRatio;
            var prevVol = AudioPlayerService.Instance.Volume;
            try
            {
                AudioPlayerService.Instance.IsShuffle = false;
                var announcements = new List<string>();
                using var vm = new PlayerViewModel { AnnounceOverride = msg => announcements.Add(msg) };

                vm.ToggleShuffle();
                Assert.Equal(vm.ShuffleModeText, announcements[^1]);
                Assert.Contains(LocalizationService.Instance["PlayerShuffleOn"], vm.ShuffleModeText);

                vm.ToggleShuffle();
                Assert.Contains(LocalizationService.Instance["PlayerShuffleOff"], vm.ShuffleModeText);

                vm.ToggleRepeat();
                Assert.Equal(vm.RepeatModeText, announcements[^1]);

                vm.SpeedUp();
                Assert.Equal(vm.AccessibleSpeedText, announcements[^1]);

                vm.VolumeUp();
                Assert.Equal(vm.AccessibleVolumeText, announcements[^1]);
            }
            finally
            {
                AudioPlayerService.Instance.RepeatMode = prevRepeat;
                AudioPlayerService.Instance.IsShuffle = prevShuffle;
                AudioPlayerService.Instance.SpeedRatio = prevSpeed;
                AudioPlayerService.Instance.Volume = prevVol;
            }
        });
    }
}
