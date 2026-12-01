namespace CazadorYTM.Gui.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CazadorYTM.Core.Models;
using CazadorYTM.Gui.ViewModels;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class ResultSelectionContextMenuTests
{
    [Theory]
    [InlineData(Key.System, Key.F10, ModifierKeys.Shift, true)]
    [InlineData(Key.F10, Key.None, ModifierKeys.Shift, true)]
    [InlineData(Key.Apps, Key.None, ModifierKeys.None, true)]
    [InlineData(Key.System, Key.Apps, ModifierKeys.None, true)]
    [InlineData(Key.System, Key.F10, ModifierKeys.None, false)]
    [InlineData(Key.F10, Key.None, ModifierKeys.None, false)]
    [InlineData(Key.Enter, Key.None, ModifierKeys.None, false)]
    public void IsContextMenuShortcut_HandlesSystemF10WithShiftAndApps(
        Key key, Key systemKey, ModifierKeys modifiers, bool expected)
    {
        Assert.Equal(expected, ResultSelectionDialog.IsContextMenuShortcut(key, systemKey, modifiers));
    }

    [Theory]
    [InlineData(Key.System, Key.F10, ModifierKeys.Shift, false, true)]
    [InlineData(Key.F10, Key.None, ModifierKeys.Shift, false, true)]
    [InlineData(Key.System, Key.F10, ModifierKeys.Shift, true, false)]
    [InlineData(Key.Apps, Key.None, ModifierKeys.None, false, false)]
    [InlineData(Key.System, Key.Apps, ModifierKeys.None, false, false)]
    [InlineData(Key.Apps, Key.None, ModifierKeys.None, true, false)]
    public void ShouldOpenContextMenuOnKeyDown_OpensOnlyForNonRepeatShiftF10AndDefersAppsToKeyUp(
        Key key, Key systemKey, ModifierKeys modifiers, bool isRepeat, bool expected)
    {
        Assert.Equal(expected, ResultSelectionDialog.ShouldOpenContextMenuOnKeyDown(
            key, systemKey, modifiers, isRepeat));
    }

    [Theory]
    [InlineData(Key.Apps, Key.None, true, false, true)]
    [InlineData(Key.System, Key.Apps, true, false, true)]
    [InlineData(Key.Apps, Key.None, false, true, true)]
    [InlineData(Key.System, Key.Apps, false, true, true)]
    [InlineData(Key.Apps, Key.None, false, false, false)]
    [InlineData(Key.System, Key.F10, true, true, false)]
    public void ShouldHandleContextMenuKeyUp_HandlesAppsWhenListFocusedOrMenuOpen(
        Key key, Key systemKey, bool isTracksListFocused, bool isMenuOpen, bool expected)
    {
        Assert.Equal(expected, ResultSelectionDialog.ShouldHandleContextMenuKeyUp(
            key, systemKey, isTracksListFocused, isMenuOpen));
    }

    [Fact]
    public void TryOpenTrackContextMenuIfClosed_DoesNotReopenWhenAlreadyOpen()
    {
        WpfTestHost.Run(() =>
        {
            var entries = new List<DownloadEntry>
            {
                new() { Id = "dQw4w9WgXcQ", Title = "Track A", Url = "https://music.youtube.com/watch?v=dQw4w9WgXcQ" }
            };

            using var vm = new ResultSelectionViewModel("Search", "Results", entries);
            var dialog = new ResultSelectionDialog { DataContext = vm };
            var tracksList = dialog.FindName("TracksList") as ListBox;
            Assert.NotNull(tracksList?.ContextMenu);

            Assert.True(dialog.TryOpenTrackContextMenuIfClosed());
            Assert.True(tracksList!.ContextMenu!.IsOpen);

            var reopenedCount = 0;
            tracksList.ContextMenu.Opened += (_, _) => reopenedCount++;

            Assert.False(dialog.TryOpenTrackContextMenuIfClosed());
            Assert.Equal(0, reopenedCount);
            Assert.True(tracksList.ContextMenu.IsOpen);

            tracksList.ContextMenu.IsOpen = false;
        });
    }

    [Fact]
    public void OpenTrackContextMenu_SetsPlacementTargetAndViewModelDataContext()
    {
        WpfTestHost.Run(() =>
        {
            var entries = new List<DownloadEntry>
            {
                new() { Id = "dQw4w9WgXcQ", Title = "Track A", Url = "https://music.youtube.com/watch?v=dQw4w9WgXcQ" },
                new() { Id = "9bZkp7q19f0", Title = "Track B", Url = "https://music.youtube.com/watch?v=9bZkp7q19f0" }
            };

            using var vm = new ResultSelectionViewModel("Search", "Results", entries);
            var dialog = new ResultSelectionDialog { DataContext = vm };

            var tracksList = dialog.FindName("TracksList") as ListBox;
            Assert.NotNull(tracksList);
            Assert.NotNull(tracksList!.ContextMenu);

            dialog.OpenTrackContextMenu();

            Assert.Same(tracksList, tracksList.ContextMenu!.PlacementTarget);
            Assert.Same(vm, tracksList.ContextMenu.DataContext);
            Assert.True(tracksList.ContextMenu.IsOpen);

            tracksList.ContextMenu.IsOpen = false;
        });
    }

    [Fact]
    public void ResultSelectionViewModel_SelectedTrackChange_NotifiesRadarCommandsCanExecuteChanged()
    {
        WpfTestHost.Run(() =>
        {
            var entries = new List<DownloadEntry>
            {
                new() { Id = "dQw4w9WgXcQ", Title = "Track A", Url = "https://music.youtube.com/watch?v=dQw4w9WgXcQ" },
                new() { Id = "9bZkp7q19f0", Title = "Track B", Url = "https://music.youtube.com/watch?v=9bZkp7q19f0" }
            };

            using var vm = new ResultSelectionViewModel("Search", "Results", entries);

            int likeChanged = 0, dislikeChanged = 0, clearChanged = 0, addChanged = 0;
            vm.LikeTrackCommand.CanExecuteChanged += (_, _) => likeChanged++;
            vm.DislikeTrackCommand.CanExecuteChanged += (_, _) => dislikeChanged++;
            vm.ClearTrackRatingCommand.CanExecuteChanged += (_, _) => clearChanged++;
            vm.AddTrackToPlaylistCommand.CanExecuteChanged += (_, _) => addChanged++;

            vm.SelectedTrack = vm.Tracks[1];

            Assert.Equal(1, likeChanged);
            Assert.Equal(1, dislikeChanged);
            Assert.Equal(1, clearChanged);
            Assert.Equal(1, addChanged);
        });
    }

    [Fact]
    public void ContextMenu_AlwaysHasEnabledItemsEvenWithoutSession()
    {
        WpfTestHost.Run(() =>
        {
            var entries = new List<DownloadEntry>
            {
                new() { Id = "dQw4w9WgXcQ", Title = "Track A", Url = null }
            };

            using var vm = new ResultSelectionViewModel("Search", "Results", entries);
            var dialog = new ResultSelectionDialog { DataContext = vm };
            var tracksList = dialog.FindName("TracksList") as ListBox;
            Assert.NotNull(tracksList?.ContextMenu);

            dialog.OpenTrackContextMenu();

            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(
                DispatcherPriority.Background,
                new DispatcherOperationCallback(_ =>
                {
                    frame.Continue = false;
                    return null;
                }),
                null);
            Dispatcher.PushFrame(frame);

            var menuItems = tracksList!.ContextMenu!.Items.OfType<MenuItem>().ToList();
            Assert.Contains(menuItems, mi => mi.Command == vm.CopyUrlCommand && mi.IsEnabled);
            Assert.Contains(menuItems, mi => mi.Command == vm.OpenCookiesManagerCommand && mi.IsEnabled);
            Assert.True(menuItems.Count(mi => mi.IsEnabled) >= 2);

            tracksList.ContextMenu.IsOpen = false;
        });
    }

    [Fact]
    public void FocusTrackCheckBoxAt_UpdatesSelectedTrackAcrossVirtualizedItems()
    {
        WpfTestHost.Run(() =>
        {
            var entries = Enumerable.Range(1, 30)
                .Select(i => new DownloadEntry { Id = $"vid{i:D8}", Title = $"Track {i}", Url = $"https://youtu.be/vid{i:D8}" })
                .ToList();

            using var vm = new ResultSelectionViewModel("Search", "Results", entries);
            var dialog = new ResultSelectionDialog { DataContext = vm };
            var tracksList = dialog.FindName("TracksList") as ListBox;
            Assert.NotNull(tracksList);
            Assert.False(tracksList!.Focusable);

            tracksList.ItemsSource = vm.Tracks;
            dialog.FocusTrackCheckBoxAt(25);
            Assert.Equal(25, tracksList.SelectedIndex);
            Assert.Same(vm.Tracks[25], tracksList.SelectedItem);
        });
    }
}
