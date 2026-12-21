namespace CazadorYTM.Tests;

using System;
using System.IO;
using Xunit;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;

public class AppConfigTests : IDisposable
{
    private readonly string _tempConfigPath;

    public AppConfigTests()
    {
        _tempConfigPath = Path.Combine(Path.GetTempPath(), $"test_config_{Guid.NewGuid():N}.json");
    }

    public void Dispose()
    {
        if (File.Exists(_tempConfigPath))
        {
            try { File.Delete(_tempConfigPath); } catch { }
        }
    }

    [Fact]
    public void AppConfig_GetSet_PersistsValues()
    {
        var config = new AppConfig(_tempConfigPath);
        config.Set("format", "flac");
        config.Set("max_concurrent", 5);
        config.Save();

        var loaded = new AppConfig(_tempConfigPath);
        Assert.Equal("flac", loaded.Get("format", "mp3"));
        Assert.Equal(5, loaded.Get("max_concurrent", 3));
    }

    [Fact]
    public void AppConfig_StartupTab_PersistsAndLoadsCorrectly()
    {
        var config = new AppConfig(_tempConfigPath);
        config.Set("startup_tab", "Radar YTM");
        config.Save();

        var loaded = new AppConfig(_tempConfigPath);
        Assert.Equal("Radar YTM", loaded.Get("startup_tab", "Descarga"));
    }

    [Fact]
    public void AppConfig_GetDefault_WhenKeyMissing()
    {
        var config = new AppConfig(_tempConfigPath);
        Assert.Equal("default_val", config.Get("non_existent", "default_val"));
        Assert.Equal(42, config.Get("missing_int", 42));
    }

    [Fact]
    public void AppConfig_Save_CleansUpAnyTempFilesAndPersists()
    {
        var config = new AppConfig(_tempConfigPath);
        config.Set("test_key", "test_value");
        config.Save();

        Assert.True(File.Exists(_tempConfigPath));
        var dir = Path.GetDirectoryName(_tempConfigPath) ?? "";
        var leftoverTmp = Directory.GetFiles(dir, $"{Path.GetFileName(_tempConfigPath)}.*.tmp");
        Assert.Empty(leftoverTmp);
    }

    [Fact]
    public void AppConfig_SharedState_PreservesMutationsAcrossInstances()
    {
        var first = new AppConfig(_tempConfigPath);
        first.Set("custom_a", "alpha");

        var second = new AppConfig(_tempConfigPath);
        Assert.Equal("alpha", second.Get("custom_a", ""));

        second.Set("custom_b", "beta");
        second.Save();

        Assert.Equal("beta", first.Get("custom_b", ""));
        Assert.Equal("alpha", first.Get("custom_a", ""));
    }

    [Fact]
    public void AppConfig_CorruptJson_CreatesBakFileAndLoadsDefaults()
    {
        const string corruptJson = "{ not valid json !!!";
        var bakPath = _tempConfigPath + ".bak";
        try
        {
            File.WriteAllText(_tempConfigPath, corruptJson);

            var config = new AppConfig(_tempConfigPath);

            Assert.True(File.Exists(bakPath));
            Assert.Equal(corruptJson, File.ReadAllText(bakPath));
            Assert.Equal("mp3", config.Get("format", "wav"));
        }
        finally
        {
            try { if (File.Exists(bakPath)) File.Delete(bakPath); } catch { }
        }
    }

    [Fact]
    public void AppConfig_EmptyFile_PreservesInMemoryStateAndDoesNotCreateBak()
    {
        var bakPath = _tempConfigPath + ".bak";
        try
        {
            var config = new AppConfig(_tempConfigPath);
            config.Set("format", "flac");
            File.WriteAllText(_tempConfigPath, "   ");

            config.Load();

            Assert.False(File.Exists(bakPath));
            Assert.Equal("flac", config.Get("format", "mp3"));
        }
        finally
        {
            try { if (File.Exists(bakPath)) File.Delete(bakPath); } catch { }
        }
    }

    [Fact]
    public void AppConfig_LockedFile_PreservesInMemoryStateAndDoesNotCreateBak()
    {
        var bakPath = _tempConfigPath + ".bak";
        try
        {
            var config = new AppConfig(_tempConfigPath);
            config.Set("format", "flac");
            config.Save();

            using (var lockStream = new FileStream(_tempConfigPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                config.Load();
            }

            Assert.False(File.Exists(bakPath));
            Assert.Equal("flac", config.Get("format", "mp3"));
        }
        finally
        {
            try { if (File.Exists(bakPath)) File.Delete(bakPath); } catch { }
        }
    }

    [Fact]
    public void NormalizeCookiesPath_MigratesOnlyWhenSourceExistsAndDestinationMissing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cazador_norm_cookies_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var src = Path.Combine(tempDir, "old_cookies.txt");
            var dst = Path.Combine(tempDir, "app_cookies.txt");
            File.WriteAllText(src, "source-content");

            // a) source exists, destination missing -> copies and returns destination
            Assert.Equal(dst, AppConfig.NormalizeCookiesPath(src, dst));
            Assert.True(File.Exists(dst));
            Assert.Equal("source-content", File.ReadAllText(dst));

            // b) source exists, destination already exists -> does NOT overwrite
            File.WriteAllText(src, "new-source-content");
            File.WriteAllText(dst, "keep-existing");
            Assert.Equal(dst, AppConfig.NormalizeCookiesPath(src, dst));
            Assert.Equal("keep-existing", File.ReadAllText(dst));

            // c) invalid path -> returns destination without throwing
            Assert.Equal(dst, AppConfig.NormalizeCookiesPath(@"C:\no<>existe\x.txt", dst));

            // d) empty or null -> returns destination without throwing
            Assert.Equal(dst, AppConfig.NormalizeCookiesPath("", dst));
            Assert.Equal(dst, AppConfig.NormalizeCookiesPath(null, dst));
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void AppConfig_CustomCookiesPathInJson_IsNormalizedToDefaultPath()
    {
        var customPath = Path.Combine(Path.GetTempPath(), $"nonexistent_custom_{Guid.NewGuid():N}.txt");
        File.WriteAllText(_tempConfigPath, $"{{\"cookies_path\": \"{customPath.Replace("\\", "\\\\")}\"}}");

        var config = new AppConfig(_tempConfigPath);

        Assert.Equal(Helpers.GetDefaultCookiesPath(), config.Get("cookies_path", string.Empty));
    }
}

public class RadarItemTests
{
    [Fact]
    public void RadarItem_ToDownloadEntry_MapsPropertiesCorrectly()
    {
        var item = new CazadorYTM.Core.Services.RadarItem
        {
            Id = "test12345",
            Title = "Canción de Prueba",
            Artist = "Artista de Prueba",
            Duration = 215,
            Url = "https://music.youtube.com/watch?v=test12345"
        };

        var entry = item.ToDownloadEntry();

        Assert.Equal("test12345", entry.Id);
        Assert.Equal("Canción de Prueba", entry.Title);
        Assert.Equal("Artista de Prueba", entry.Uploader);
        Assert.Equal(215, entry.Duration);
        Assert.Equal("https://music.youtube.com/watch?v=test12345", entry.Url);
    }

    [Fact]
    public void RadarItem_ToString_ReturnsTitleAndArtist()
    {
        var item = new CazadorYTM.Core.Services.RadarItem
        {
            Title = "Canción de Prueba",
            Artist = "Artista de Prueba"
        };

        Assert.Equal("Canción de Prueba — Artista de Prueba", item.ToString());
    }
}

public class HistoryManagerTests : IDisposable
{
    private readonly string _tempHistoryPath;

    public HistoryManagerTests()
    {
        _tempHistoryPath = Path.Combine(Path.GetTempPath(), $"test_history_{Guid.NewGuid():N}.json");
    }

    public void Dispose()
    {
        HistoryManager.FlushAll();
        if (File.Exists(_tempHistoryPath))
        {
            try { File.Delete(_tempHistoryPath); } catch { }
        }
    }

    [Fact]
    public void HistoryManager_AddAndGetEntries_WorksCorrectly()
    {
        var history = new HistoryManager(_tempHistoryPath);
        history.AddEntry(new DownloadEntry
        {
            Title = "Test Song 1",
            Url = "https://youtube.com/watch?v=1",
            FilePath = "C:/Music/1.mp3"
        });
        history.AddEntry(new DownloadEntry
        {
            Title = "Test Song 2",
            Url = "https://youtube.com/watch?v=2",
            FilePath = "C:/Music/2.mp3"
        });

        var entries = history.GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.Equal("Test Song 2", entries[0].Title); // Most recent first
    }

    [Fact]
    public void HistoryManager_SameTrackDifferentFormats_PreservesBothEntries()
    {
        var history = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var mp3 = new DownloadEntry
        {
            Title = "Same Song",
            Url = "https://music.youtube.com/watch?v=same123",
            Format = "MP3",
            FilePath = "C:/Music/Same Song.mp3"
        };
        var flac = new DownloadEntry
        {
            Title = "Same Song",
            Url = "https://music.youtube.com/watch?v=same123",
            Format = "FLAC",
            FilePath = "C:/Music/Same Song.flac"
        };

        history.AddEntry(mp3);
        history.AddEntry(flac);

        var entries = history.GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Format == "MP3");
        Assert.Contains(entries, e => e.Format == "FLAC");

        history.RemoveEntry(mp3);
        var remaining = history.GetEntries();
        Assert.Single(remaining);
        Assert.Equal("FLAC", remaining[0].Format);
    }

    [Fact]
    public void HistoryManager_RemoveEntry_RemovesTarget()
    {
        var history = new HistoryManager(_tempHistoryPath);
        var entry = new DownloadEntry
        {
            Title = "To Delete",
            Url = "https://youtube.com/watch?v=del",
            FilePath = "C:/Music/del.mp3"
        };
        history.AddEntry(entry);
        Assert.Single(history.GetEntries());

        history.RemoveEntry(entry);
        Assert.Empty(history.GetEntries());
    }

    [Fact]
    public void HistoryManager_Clear_EmptiesAll()
    {
        var history = new HistoryManager(_tempHistoryPath);
        history.Add("Song A", "urlA", "mp3", "OK");
        history.Add("Song B", "urlB", "flac", "OK");
        Assert.Equal(2, history.GetEntries().Count);

        history.Clear();
        Assert.Empty(history.GetEntries());
    }

    [Fact]
    public void HistoryManager_RemoveEntries_RemovesMultipleEntries()
    {
        var history = new HistoryManager(_tempHistoryPath);
        var entry1 = new DownloadEntry { Title = "Song 1", Url = "url1", FilePath = "C:/Music/1.mp3" };
        var entry2 = new DownloadEntry { Title = "Song 2", Url = "url2", FilePath = "C:/Music/2.mp3" };
        var entry3 = new DownloadEntry { Title = "Song 3", Url = "url3", FilePath = "C:/Music/3.mp3" };

        history.AddEntry(entry1);
        history.AddEntry(entry2);
        history.AddEntry(entry3);
        Assert.Equal(3, history.GetEntries().Count);

        var removed = history.RemoveEntries(new[] { entry1, entry3 });
        Assert.Equal(2, removed);

        var remaining = history.GetEntries();
        Assert.Single(remaining);
        Assert.Equal("Song 2", remaining[0].Title);
    }

    [Fact]
    public void HistoryManager_Flush_PersistsToDiskImmediately()
    {
        var history = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 5000);
        history.Add("Debounced Song", "https://youtube.com/watch?v=debounce", "mp3", "OK");

        // Before explicit flush, disk might not have it yet if debounce hasn't elapsed
        history.Flush();

        // New instance directly loading from disk
        var reloaded = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var entries = reloaded.GetEntries();
        Assert.Single(entries);
        Assert.Equal("Debounced Song", entries[0].Title);
    }

    [Fact]
    public void HistoryManager_FlushAll_PersistsAllInstances()
    {
        var history = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 5000);
        history.Add("FlushAll Song", "https://youtube.com/watch?v=flushall", "mp3", "OK");

        HistoryManager.FlushAll();

        var reloaded = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var entries = reloaded.GetEntries();
        Assert.Single(entries);
        Assert.Equal("FlushAll Song", entries[0].Title);
    }

    [Fact]
    public void HistoryManager_AddAndRemove_WithSharedFolderFilePath_DoesNotDeleteUnrelatedTracks()
    {
        var sharedDir = Path.GetTempPath();
        var history = new HistoryManager(_tempHistoryPath);

        var track1 = new DownloadEntry
        {
            Title = "Track One",
            Url = "https://music.youtube.com/watch?v=one",
            FilePath = sharedDir
        };
        var track2 = new DownloadEntry
        {
            Title = "Track Two",
            Url = "https://music.youtube.com/watch?v=two",
            FilePath = sharedDir
        };

        history.AddEntry(track1);
        history.AddEntry(track2);

        var allAfterAdd = history.GetEntries();
        Assert.Equal(2, allAfterAdd.Count);

        history.RemoveEntry(track1);

        var remaining = history.GetEntries();
        Assert.Single(remaining);
        Assert.Equal("Track Two", remaining[0].Title);
    }

    [Fact]
    public void HistoryManager_TwoInstances_SamePath_ShareState()
    {
        var first = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var second = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);

        first.Add("Shared Song", "https://youtube.com/watch?v=shared", "mp3", "OK");

        var entries = second.GetEntries();
        Assert.Single(entries);
        Assert.Equal("Shared Song", entries[0].Title);
    }

    [Fact]
    public void HistoryManager_TwoInstances_BothWrite_DoNotLoseEntries()
    {
        var first = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var second = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);

        first.AddEntry(new DownloadEntry { Title = "Song A", Url = "urlA", FilePath = "C:/Music/a.mp3" });
        second.AddEntry(new DownloadEntry { Title = "Song B", Url = "urlB", FilePath = "C:/Music/b.mp3" });

        first.Flush();
        second.Flush();

        var reloaded = new HistoryManager(_tempHistoryPath, debounceMilliseconds: 0);
        var entries = reloaded.GetEntries();

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Title == "Song A");
        Assert.Contains(entries, e => e.Title == "Song B");
    }
}

