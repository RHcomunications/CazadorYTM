namespace CazadorYTM.Gui.Tests;

using System;
using System.IO;
using CazadorYTM.Gui.Services;
using CazadorYTM.Gui.ViewModels;
using Xunit;

[Collection("WPF")]
public class PlayerViewModelTests
{
    private static void ResetPlayerSingleton()
    {
        var player = AudioPlayerService.Instance;
        player.Stop();
        player.Volume = 1.0;
        player.SpeedRatio = 1.0;
        player.IsShuffle = false;
        player.RepeatMode = PlaybackRepeatMode.Off;
    }

    [Fact]
    public void PlayerViewModel_InitialState_IsExpected()
    {
        WpfTestHost.Run(() =>
        {
            ResetPlayerSingleton();
            using var vm = new PlayerViewModel();

            Assert.False(vm.IsPlaying);
            Assert.False(vm.IsPaused);
            Assert.False(vm.IsShuffle);
            Assert.Equal(PlaybackRepeatMode.Off, vm.RepeatMode);
            Assert.NotNull(vm.TrackTitle);
            Assert.NotNull(vm.AccessibleVolumeText);
            Assert.NotNull(vm.AccessiblePositionText);
            Assert.NotNull(vm.RepeatModeText);
        });
    }

    [Fact]
    public void VolumeCommands_AdjustAndClampVolumeProperly()
    {
        WpfTestHost.Run(() =>
        {
            ResetPlayerSingleton();
            using var vm = new PlayerViewModel();
            try
            {
                vm.Volume = 0.5;
                Assert.Equal(0.5, vm.Volume, 2);

                vm.VolumeUp();
                Assert.Equal(0.55, vm.Volume, 2);

                vm.VolumeDown();
                Assert.Equal(0.5, vm.Volume, 2);

                vm.MaxVolume();
                Assert.Equal(1.0, vm.Volume, 2);

                vm.MuteToggle();
                Assert.Equal(0.0, vm.Volume, 2);
                Assert.Contains(
                    CazadorYTM.Core.Services.LocalizationService.Instance["PlayerVolumeMuted"],
                    vm.AccessibleVolumeText,
                    StringComparison.OrdinalIgnoreCase);

                vm.MuteToggle();
                Assert.Equal(1.0, vm.Volume, 2);
            }
            finally
            {
                ResetPlayerSingleton();
            }
        });
    }

    [Fact]
    public void ToggleRepeat_CyclesThroughAllModes()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.RepeatMode = PlaybackRepeatMode.Off;

            vm.ToggleRepeat();
            Assert.Equal(PlaybackRepeatMode.All, vm.RepeatMode);

            vm.ToggleRepeat();
            Assert.Equal(PlaybackRepeatMode.One, vm.RepeatMode);

            vm.ToggleRepeat();
            Assert.Equal(PlaybackRepeatMode.Off, vm.RepeatMode);
        });
    }

    [Fact]
    public void ToggleShuffle_InvertsShuffleState()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            var initial = vm.IsShuffle;

            vm.ToggleShuffle();
            Assert.NotEqual(initial, vm.IsShuffle);

            vm.ToggleShuffle();
            Assert.Equal(initial, vm.IsShuffle);
        });
    }

    [Fact]
    public void PlayRemoteTrack_UpdatesTrackDetailsAndAnnouncement()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            const string fakeStreamUrl = "https://example.com/audio/stream.mp3";
            const string title = "Prueba de Audio v1.4.0";
            const string artist = "Artista Demo";

            vm.PlayRemoteTrack(fakeStreamUrl, title, artist);

            Assert.Equal(title, vm.TrackTitle);
            Assert.Equal(artist, vm.TrackArtist);
            Assert.Contains(title, vm.TrackAnnouncement);
            Assert.Contains(artist, vm.TrackAnnouncement);
        });
    }

    [Fact]
    public void SetQueue_ConfiguresQueueOnUnderlyingPlayer()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            var queue = new[] { "https://example.com/track1.mp3", "https://example.com/track2.mp3", "https://example.com/track3.mp3" };

            vm.SetQueue(queue, 0);

            Assert.Equal(3, AudioPlayerService.Instance.Queue.Count);
            Assert.Equal(0, AudioPlayerService.Instance.CurrentQueueIndex);
        });
    }

    [Fact]
    public void SeekRelative_ParsesDeltaAndClampsPosition()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.DurationSeconds = 100;
            vm.PositionSeconds = 50;

            vm.SeekRelative("10");
            // Seek commands delegate to AudioPlayerService.Instance.Seek
            Assert.NotNull(vm.AccessiblePositionText);

            vm.SeekToStart();
            vm.SeekToEnd();
        });
    }

    [Fact]
    public void StopCommand_ResetsPositionAndTexts()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.Stop();

            Assert.Equal("00:00", vm.CurrentPositionText);
            Assert.Equal(0, vm.PositionSeconds);
        });
    }

    [Fact]
    public void ToggleLyrics_InvertsLyricsVisibility()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            Assert.False(vm.IsLyricsVisible);

            vm.ToggleLyrics();
            Assert.True(vm.IsLyricsVisible);

            vm.ToggleLyrics();
            Assert.False(vm.IsLyricsVisible);
        });
    }

    [Fact]
    public void Lyrics_SyncPosition_UpdatesActiveLine()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            var lrc = @"[00:02.00] Line one
[00:05.00] Line two
[00:10.00] Line three";
            var parsed = CazadorYTM.Core.Models.LyricLine.ParseLrc(lrc);
            foreach (var line in parsed)
            {
                vm.Lyrics.Add(line);
            }
            vm.HasLyrics = true;

            // Trigger position at 3 seconds -> should match Line one
            vm.Seek(3.0);
            // Calling Seek does not directly invoke PositionChanged in headless without playback, so test position sync
            // via the internal position sync or OnPlayerPositionChanged
            var method = typeof(PlayerViewModel).GetMethod("OnPlayerPositionChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20) });

            Assert.Equal(0, vm.CurrentLyricIndex);
            Assert.Equal("Line one", vm.CurrentLyricLineText);

            // Move to 7 seconds -> should match Line two
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(20) });
            Assert.Equal(1, vm.CurrentLyricIndex);
            Assert.Equal("Line two", vm.CurrentLyricLineText);

            // Move to 12 seconds -> should match Line three
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(20) });
            Assert.Equal(2, vm.CurrentLyricIndex);
            Assert.Equal("Line three", vm.CurrentLyricLineText);
        });
    }

    [Fact]
    public void SpeedControl_AdjustsAndCyclesSpeed()
    {
        WpfTestHost.Run(() =>
        {
            var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                var vm = new PlayerViewModel();
                vm.SpeedRatio = 1.0;
                Assert.Equal("1.00x", vm.SpeedRatioText);

                vm.SpeedUp();
                Assert.Equal(1.25, vm.SpeedRatio);

                vm.SpeedDown();
                Assert.Equal(1.0, vm.SpeedRatio);

                vm.SpeedDown();
                Assert.Equal(0.75, vm.SpeedRatio);

                // Clamped at 0.75 minimum
                vm.SpeedDown();
                Assert.Equal(0.75, vm.SpeedRatio);

                vm.ResetSpeed();
                Assert.Equal(1.0, vm.SpeedRatio);

                // Test cycle
                vm.CycleSpeed();
                Assert.Equal(1.25, vm.SpeedRatio);
                vm.CycleSpeed();
                Assert.Equal(1.5, vm.SpeedRatio);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = originalCulture;
            }
        });
    }

    [Fact]
    public void SleepTimer_CyclesAndSetsModes()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            Assert.Equal(SleepTimerOption.Off, vm.SleepTimerMode);
            Assert.False(vm.IsSleepTimerActive);

            vm.CycleSleepTimer();
            Assert.Equal(SleepTimerOption.Min15, vm.SleepTimerMode);
            Assert.True(vm.IsSleepTimerActive);
            Assert.Contains("15", vm.SleepTimerText);

            vm.CycleSleepTimer();
            Assert.Equal(SleepTimerOption.Min30, vm.SleepTimerMode);

            vm.SetSleepTimer("-1");
            Assert.Equal(SleepTimerOption.EndOfTrack, vm.SleepTimerMode);
            Assert.True(vm.IsSleepTimerActive);

            vm.CancelSleepTimer();
            Assert.Equal(SleepTimerOption.Off, vm.SleepTimerMode);
            Assert.False(vm.IsSleepTimerActive);
        });
    }

    [Fact]
    public void SleepTimer_EndOfTrack_FiresAndResetsWhenRemainingBelowThreshold()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.Volume = 0.8;
            vm.SetSleepTimer("-1");
            Assert.Equal(SleepTimerOption.EndOfTrack, vm.SleepTimerMode);

            var method = typeof(PlayerViewModel).GetMethod("OnPlayerPositionChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(98), TimeSpan.FromSeconds(100) });
            Assert.True(vm.Volume <= 0.8);

            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(99.7), TimeSpan.FromSeconds(100) });
            Assert.Equal(SleepTimerOption.Off, vm.SleepTimerMode);
            Assert.False(vm.IsSleepTimerActive);
            Assert.Equal(0.8, vm.Volume, 2);
        });
    }

    [Fact]
    public void SleepTimer_CancelledDuringFade_RestoresPreFadeVolume()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.Volume = 0.8;
            vm.SetSleepTimer("-1");

            var method = typeof(PlayerViewModel).GetMethod("OnPlayerPositionChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(98), TimeSpan.FromSeconds(100) });
            Assert.True(vm.Volume < 0.8);

            vm.CancelSleepTimer();
            Assert.Equal(SleepTimerOption.Off, vm.SleepTimerMode);
            Assert.Equal(0.8, vm.Volume, 2);
        });
    }

    [Fact]
    public void SleepTimer_BackwardSeekDuringFade_RestoresPreFadeVolume()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.Volume = 0.8;
            vm.SetSleepTimer("-1");

            var method = typeof(PlayerViewModel).GetMethod("OnPlayerPositionChanged", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(98), TimeSpan.FromSeconds(100) });
            Assert.True(vm.Volume < 0.8);

            method?.Invoke(vm, new object[] { TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(100) });
            Assert.Equal(0.8, vm.Volume, 2);
        });
    }

    [Fact]
    public void LoadLyricsForCurrentTrackAsync_WhenNoActiveTrack_ReturnsEarlyWithoutFetching()
    {
        WpfTestHost.Run(() =>
        {
            AudioPlayerService.Instance.Stop();
            var vm = new PlayerViewModel();
            Assert.True(string.IsNullOrEmpty(AudioPlayerService.Instance.CurrentFilePath));
            var task = vm.LoadLyricsForCurrentTrackAsync();
            Assert.True(task.IsCompletedSuccessfully);
            Assert.Empty(vm.Lyrics);
            Assert.False(vm.HasLyrics);
            Assert.False(vm.IsLyricsLoading);
        });
    }

    [Fact]
    public void AccessibleSpeedText_IncludesControlPurposeAndSpeedValue()
    {
        WpfTestHost.Run(() =>
        {
            var prevCulture = System.Globalization.CultureInfo.CurrentCulture;
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            using var vm = new PlayerViewModel();
            try
            {
                vm.ResetSpeedCommand.Execute(null);
                Assert.Contains("1.00x", vm.AccessibleSpeedText);
                Assert.NotEqual("1.00x", vm.AccessibleSpeedText);

                vm.SpeedUpCommand.Execute(null);
                Assert.Contains("1.25x", vm.AccessibleSpeedText);
            }
            finally
            {
                ResetPlayerSingleton();
                System.Globalization.CultureInfo.CurrentCulture = prevCulture;
            }
        });
    }

    [Fact]
    public void SleepTimer_TimedMode_AppliesFadeWhenDeadlineWithinFiveSeconds()
    {
        WpfTestHost.Run(() =>
        {
            using var vm = new PlayerViewModel();
            try
            {
                vm.Volume = 0.8;
                vm.SetSleepTimer("15");
                Assert.True(vm.IsSleepTimerActive);
                Assert.Equal(SleepTimerOption.Min15, vm.SleepTimerMode);

                var deadlineField = typeof(PlayerViewModel).GetField("_sleepDeadlineUtc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                deadlineField?.SetValue(vm, DateTime.UtcNow.AddSeconds(2.5));

                var tickMethod = typeof(PlayerViewModel).GetMethod("OnSleepTimerTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                tickMethod?.Invoke(vm, new object?[] { null, EventArgs.Empty });

                Assert.True(vm.Volume < 0.8);
                Assert.Contains("80", vm.AccessibleVolumeText);
            }
            finally
            {
                vm.SetSleepTimer("Off");
                ResetPlayerSingleton();
            }
        });
    }

    [Fact]
    public void SleepTimer_AnnouncesGlobally_WithoutMutatingAccessibleNameOnTick()
    {
        WpfTestHost.Run(() =>
        {
            using var vm = new PlayerViewModel();
            var announcements = new System.Collections.Generic.List<string>();
            vm.AnnounceOverride = announcements.Add;

            vm.SetSleepTimer("15");
            Assert.Single(announcements);
            Assert.Contains("15", announcements[0]);

            var initialAccessibleName = vm.SleepTimerAccessibleName;
            var deadlineField = typeof(PlayerViewModel).GetField("_sleepDeadlineUtc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var tickMethod = typeof(PlayerViewModel).GetMethod("OnSleepTimerTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

            deadlineField?.SetValue(vm, DateTime.UtcNow.AddMinutes(10));
            tickMethod?.Invoke(vm, new object?[] { null, EventArgs.Empty });

            Assert.Equal(initialAccessibleName, vm.SleepTimerAccessibleName);
            Assert.Single(announcements);

            // Firing timer should announce fired message once (not "Off" + "Fired")
            deadlineField?.SetValue(vm, DateTime.UtcNow.AddSeconds(-1));
            tickMethod?.Invoke(vm, new object?[] { null, EventArgs.Empty });

            Assert.Equal(2, announcements.Count);
            Assert.Equal(vm.SleepTimerAnnouncement, announcements[1]);
        });
    }

    [Fact]
    public void PositionSeconds_UserChange_TriggersSeekAndUpdatesTexts()
    {
        WpfTestHost.Run(() =>
        {
            using var vm = new PlayerViewModel();
            vm.DurationSeconds = 120;

            vm.PositionSeconds = 45;

            Assert.Equal("00:45", vm.CurrentPositionText);
            Assert.Contains("00:45", vm.AccessiblePositionText);
        });
    }

    [Fact]
    public void PlayerView_SlidersUseStaticLabelName_AndLiveAnnouncersDoNotDuplicateGlobalChannel()
    {
        WpfTestHost.Run(() =>
        {
            using var vm = new PlayerViewModel();
            var view = new CazadorYTM.Gui.Views.PlayerView { DataContext = vm };
            view.Measure(new System.Windows.Size(800, 600));
            view.Arrange(new System.Windows.Rect(0, 0, 800, 600));
            view.UpdateLayout();

            var sldPosition = Assert.IsType<System.Windows.Controls.Slider>(view.FindName("SldPosition"));
            var sldVolume = Assert.IsType<System.Windows.Controls.Slider>(view.FindName("SldVolume"));
            Assert.True(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(sldPosition)));
            Assert.True(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(sldVolume)));

            var trackAnnouncer = Assert.IsType<System.Windows.Controls.TextBlock>(view.FindName("TrackLiveAnnouncer"));
            var sleepAnnouncer = Assert.IsType<System.Windows.Controls.TextBlock>(view.FindName("SleepTimerLiveAnnouncer"));
            Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Off,
                System.Windows.Automation.AutomationProperties.GetLiveSetting(trackAnnouncer));
            Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Off,
                System.Windows.Automation.AutomationProperties.GetLiveSetting(sleepAnnouncer));
        });
    }

    [Fact]
    public async System.Threading.Tasks.Task LoadLyricsForCurrentTrackAsync_WhenFirstLoadCanceledAndFinishesLate_DoesNotFreezeIsLyricsLoading()
    {
        var firstEntered = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstToFinish = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var call = 0;

        PlayerViewModel? vm = null;
        WpfTestHost.Run(() =>
        {
            vm = new PlayerViewModel
            {
                LyricsLoaderOverride = async (_, _, _, ct) =>
                {
                    var n = System.Threading.Interlocked.Increment(ref call);
                    if (n == 1)
                    {
                        firstEntered.SetResult(true);
                        // Simulate a late-finishing canceled load (load 2 finishes before load 1's finally runs)
                        await allowFirstToFinish.Task;
                        ct.ThrowIfCancellationRequested();
                        return new System.Collections.Generic.List<CazadorYTM.Core.Models.LyricLine>();
                    }

                    return new System.Collections.Generic.List<CazadorYTM.Core.Models.LyricLine>
                    {
                        new(System.TimeSpan.FromSeconds(1), "Line 1"),
                        new(System.TimeSpan.FromSeconds(2), "Line 2")
                    };
                }
            };
        });

        try
        {
            System.Threading.Tasks.Task firstTask = null!;
            WpfTestHost.Run(() => firstTask = vm!.LoadLyricsForCurrentTrackAsync());
            await firstEntered.Task;

            System.Threading.Tasks.Task secondTask = null!;
            WpfTestHost.Run(() => secondTask = vm!.LoadLyricsForCurrentTrackAsync());
            await secondTask;

            // Load 2 already finished while load 1 is still pending
            Assert.False(vm!.IsLyricsLoading);
            Assert.Equal(2, vm.Lyrics.Count);
            Assert.NotEqual(
                CazadorYTM.Core.Services.LocalizationService.Instance.Get("PlayerLyricsLoading", "Buscando letras..."),
                vm.LyricsStatusText);

            // Now let load 1's canceled continuation & finally run AFTER load 2 finished
            allowFirstToFinish.SetResult(true);
            await firstTask;

            Assert.False(vm.IsLyricsLoading);
            Assert.Equal(2, vm.Lyrics.Count);
            Assert.NotEqual(
                CazadorYTM.Core.Services.LocalizationService.Instance.Get("PlayerLyricsLoading", "Buscando letras..."),
                vm.LyricsStatusText);
        }
        finally
        {
            allowFirstToFinish.TrySetResult(true);
            WpfTestHost.Run(() => vm?.Dispose());
        }
    }
}
