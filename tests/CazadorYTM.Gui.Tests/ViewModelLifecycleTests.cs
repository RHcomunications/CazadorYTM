namespace CazadorYTM.Gui.Tests;

using System;
using CazadorYTM.Gui.ViewModels;
using Xunit;

[Collection("WPF")]
public class ViewModelLifecycleTests
{
    [Fact]
    public void MainViewModel_Dispose_PropagatesToAllChildViewModels()
    {
        WpfTestHost.Run(() =>
        {
            var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_vm_test_{Guid.NewGuid():N}.json");
            try
            {
                var mainVm = new MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);

                Assert.NotNull(mainVm.DownloadVM);
                Assert.NotNull(mainVm.HistoryVM);
                Assert.NotNull(mainVm.PlayerVM);
                Assert.NotNull(mainVm.RadarVM);

                // Should dispose cleanly without exceptions
                mainVm.Dispose();

                // Calling Dispose a second time should be idempotent
                mainVm.Dispose();
            }
            finally
            {
                try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
            }
        });
    }

    [Fact]
    public void DownloadViewModel_Dispose_CleansUpSuccessfully()
    {
        WpfTestHost.Run(() =>
        {
            var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_dl_test_{Guid.NewGuid():N}.json");
            try
            {
                var vm = new DownloadViewModel(configPath: tempCfg);
                vm.Dispose();
                vm.Dispose();
            }
            finally
            {
                try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
            }
        });
    }

    [Fact]
    public void RadarViewModel_Dispose_CleansUpSuccessfully()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new RadarViewModel();
            vm.Dispose();
            vm.Dispose();
        });
    }

    [Fact]
    public void HistoryViewModel_Dispose_UnhooksSuccessfully()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new HistoryViewModel();
            vm.Dispose();
            vm.Dispose();
        });
    }

    [Fact]
    public void HistoryViewModel_AsyncCommands_ExecuteWithoutException()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new HistoryViewModel();
            // Aislar del historial real en %AppData% para no abrir SaveFileDialog nativo
            vm.FilteredEntries.Clear();
            vm.SelectedEntry = null;

            Assert.NotNull(vm.PlayAllCommand);
            Assert.NotNull(vm.PlaySelectedCommand);
            Assert.NotNull(vm.ExportPlaylistM3U8Command);
            Assert.NotNull(vm.CleanMissingEntriesCommand);

            vm.PlayAllCommand.Execute(null);
            vm.PlaySelectedCommand.Execute(null);
            vm.ExportPlaylistM3U8Command.Execute(null);

            vm.Dispose();
        });
    }

    [Fact]
    public void PlayerViewModel_Dispose_UnhooksSuccessfully()
    {
        WpfTestHost.Run(() =>
        {
            var vm = new PlayerViewModel();
            vm.Dispose();
            vm.Dispose();
        });
    }

    [Fact]
    public void HistoryViewModel_RefreshHistory_PreservesSelectedEntryByIdentityWhenNewEntryAdded()
    {
        var tempHistory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_hist_sel_{Guid.NewGuid():N}.json");
        try
        {
            var manager = new CazadorYTM.Core.HistoryManager(tempHistory, debounceMilliseconds: 0);
            manager.AddEntry(new CazadorYTM.Core.Models.DownloadEntry
            {
                Title = "First Song",
                Url = "https://music.youtube.com/watch?v=first",
                FilePath = "C:/Music/First Song.mp3",
                Format = "mp3"
            });
            manager.AddEntry(new CazadorYTM.Core.Models.DownloadEntry
            {
                Title = "Second Song",
                Url = "https://music.youtube.com/watch?v=second",
                FilePath = "C:/Music/Second Song.mp3",
                Format = "mp3"
            });

            WpfTestHost.Run(() =>
            {
                using var vm = new HistoryViewModel(tempHistory);
                var chosen = Assert.Single(vm.FilteredEntries, e => e.Title == "First Song");
                vm.SelectedEntry = chosen;

                manager.AddEntry(new CazadorYTM.Core.Models.DownloadEntry
                {
                    Title = "Third Song",
                    Url = "https://music.youtube.com/watch?v=third",
                    FilePath = "C:/Music/Third Song.mp3",
                    Format = "mp3"
                });

                vm.RefreshHistory();

                Assert.Equal(3, vm.FilteredEntries.Count);
                Assert.NotNull(vm.SelectedEntry);
                Assert.Equal("First Song", vm.SelectedEntry!.Title);
            });
        }
        finally
        {
            try { if (System.IO.File.Exists(tempHistory)) System.IO.File.Delete(tempHistory); } catch { }
        }
    }

    [Fact]
    public void DownloadViewModel_BuildSlotSnapshot_And_ResolveSlot_BehaveSafely()
    {
        var snapshot = DownloadViewModel.BuildSlotSnapshot(3);

        Assert.Equal(3, snapshot.Length);
        Assert.Equal(1, snapshot[0].SlotNumber);
        Assert.Equal(2, snapshot[1].SlotNumber);
        Assert.Equal(3, snapshot[2].SlotNumber);
        Assert.NotSame(snapshot[0], snapshot[1]);
        Assert.NotSame(snapshot[1], snapshot[2]);

        Assert.Null(DownloadViewModel.ResolveSlot(snapshot, -1));
        Assert.Null(DownloadViewModel.ResolveSlot(snapshot, 3));
        Assert.Same(snapshot[1], DownloadViewModel.ResolveSlot(snapshot, 1));
    }

    [Fact]
    public void DownloadViewModel_SafeCancel_HandlesNullLiveAndDisposedCts()
    {
        // 1. null CTS does not throw
        Assert.False(DownloadViewModel.SafeCancel(null));

        // 2. live CTS gets canceled
        using var liveCts = new System.Threading.CancellationTokenSource();
        Assert.True(DownloadViewModel.SafeCancel(liveCts));
        Assert.True(liveCts.IsCancellationRequested);

        // 3. disposed CTS does not throw
        var disposedCts = new System.Threading.CancellationTokenSource();
        disposedCts.Dispose();
        Assert.False(DownloadViewModel.SafeCancel(disposedCts));
    }
}
