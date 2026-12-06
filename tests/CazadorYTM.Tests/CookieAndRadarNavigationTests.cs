namespace CazadorYTM.Tests;

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;
using CazadorYTM.Core.Services;

public class CookieAndRadarNavigationTests : IDisposable
{
    private readonly string _tempDir;

    public CookieAndRadarNavigationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cazador_cookie_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, true); } catch { }
        }
    }

    [Fact]
    public void CookieService_NetscapeToJson_ConvertsCorrectly()
    {
        var netscape = "# Netscape HTTP Cookie File\n" +
                       ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tsample_sid_token_123\n" +
                       ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tHSID\tsample_hsid_token_456\n";

        var json = CookieService.NetscapeToJson(netscape);

        Assert.Contains("SID", json);
        Assert.Contains("sample_sid_token_123", json);
        Assert.Contains("HSID", json);
        Assert.Contains(".youtube.com", json);
    }

    [Fact]
    public void CookieService_JsonToNetscape_ConvertsCorrectly()
    {
        var json = "[\n" +
                   "  {\n" +
                   "    \"domain\": \".youtube.com\",\n" +
                   "    \"path\": \"/\",\n" +
                   "    \"secure\": true,\n" +
                   "    \"expirationDate\": 1790000000,\n" +
                   "    \"name\": \"LOGIN_INFO\",\n" +
                   "    \"value\": \"sample_login_info_val\"\n" +
                   "  }\n" +
                   "]";

        var netscape = CookieService.JsonToNetscape(json);

        Assert.Contains("# Netscape HTTP Cookie File", netscape);
        Assert.Contains(".youtube.com\tTRUE\t/\tTRUE\t1790000000\tLOGIN_INFO\tsample_login_info_val", netscape);
    }

    [Fact]
    public async Task CookieService_SaveCookiesFromTextAsync_Netscape_DetectsAuthCookies()
    {
        var targetFile = Path.Combine(_tempDir, "cookies.txt");
        var futureExp = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds();
        var rawNetscape = "# Netscape HTTP Cookie File\n" +
                          $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\tSID\tabc123\n" +
                          $".youtube.com\tTRUE\t/\tTRUE\t{futureExp}\tLOGIN_INFO\txyz789\n";

        var result = await CookieService.SaveCookiesFromTextAsync(rawNetscape, targetFile, asJson: true);

        Assert.True(result.Success);
        Assert.Equal(2, result.Count);
        Assert.True(File.Exists(targetFile));

        var jsonFile = Path.ChangeExtension(targetFile, ".json");
        Assert.True(File.Exists(jsonFile));

        var status = CookieService.GetCookiesStatus(targetFile);
        Assert.True(status.Exists);
        Assert.True(status.HasYouTubeAuthCookies);
        Assert.Contains("SID", status.DetectedAuthKeys);
        Assert.Contains("LOGIN_INFO", status.DetectedAuthKeys);
    }

    [Fact]
    public async Task CookieService_SaveCookiesFromTextAsync_JsonFormat_ConvertsAndSaves()
    {
        var targetFile = Path.Combine(_tempDir, "cookies_from_json.txt");
        var rawJson = "[\n" +
                      "  {\n" +
                      "    \"domain\": \".youtube.com\",\n" +
                      "    \"path\": \"/\",\n" +
                      "    \"secure\": true,\n" +
                      "    \"expirationDate\": 1790000000,\n" +
                      "    \"name\": \"HSID\",\n" +
                      "    \"value\": \"hsid_value_from_json\"\n" +
                      "  }\n" +
                      "]";

        var result = await CookieService.SaveCookiesFromTextAsync(rawJson, targetFile);

        Assert.True(result.Success);
        Assert.Equal(1, result.Count);

        var content = File.ReadAllText(targetFile);
        Assert.Contains("# Netscape HTTP Cookie File", content);
        Assert.Contains("HSID", content);
    }

    [Fact]
    public async Task CookieService_ExportAndImport_PreservesIntegrity()
    {
        var originalFile = Path.Combine(_tempDir, "original.txt");
        var exportFile = Path.Combine(_tempDir, "exported.txt");
        var importFile = Path.Combine(_tempDir, "imported.txt");

        var raw = "# Netscape HTTP Cookie File\n.youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tsecret_sid\n";
        File.WriteAllText(originalFile, raw);

        var exportRes = await CookieService.ExportCookiesAsync(originalFile, exportFile);
        Assert.True(exportRes.Success);
        Assert.True(File.Exists(exportFile));

        var importRes = await CookieService.ImportCookiesAsync(exportFile, importFile);
        Assert.True(importRes.Success);
        Assert.True(File.Exists(importFile));

        var importedContent = File.ReadAllText(importFile);
        Assert.Contains("secret_sid", importedContent);
    }

    [Fact]
    public void RadarItem_PlaylistFlag_DistinguishesPlaylistsFromTracks()
    {
        var playlistItem = new RadarItem
        {
            Id = "PL12345",
            Title = "Mi Lista Favorita",
            IsPlaylist = true,
            Section = RadarSection.Playlists
        };

        var trackItem = new RadarItem
        {
            Id = "trk123",
            Title = "Canción Individual",
            IsPlaylist = false,
            Section = RadarSection.Playlists
        };

        Assert.True(playlistItem.IsPlaylist);
        Assert.False(trackItem.IsPlaylist);
    }

    [Fact]
    public void RadarItem_ToDownloadEntry_MapsFieldsAndBuildsFallbackUrl()
    {
        var withUrl = new RadarItem
        {
            Id = "trk1",
            Title = "Canción",
            Artist = "Artista",
            Url = "https://music.youtube.com/watch?v=trk1",
            Duration = 210
        };

        var entryWithUrl = withUrl.ToDownloadEntry();
        Assert.Equal("trk1", entryWithUrl.Id);
        Assert.Equal("Canción", entryWithUrl.Title);
        Assert.Equal("Artista", entryWithUrl.Uploader);
        Assert.Equal("https://music.youtube.com/watch?v=trk1", entryWithUrl.Url);
        Assert.Equal(210, entryWithUrl.Duration);

        var withoutUrl = new RadarItem { Id = "trk2", Title = "Otra" };
        var entryWithoutUrl = withoutUrl.ToDownloadEntry();
        Assert.Equal("https://music.youtube.com/watch?v=trk2", entryWithoutUrl.Url);
    }

    [Fact]
    public async Task ProcessRunner_NonExistentFile_ReturnsSafeError()
    {
        var result = await ProcessRunner.RunAsync("C:/archivo_que_no_existe_12345.exe", new[] { "--version" }, timeoutMs: 1000);
        Assert.False(result.Success);
        Assert.Contains("no existe", result.StandardError);
    }

    [Fact]
    public async Task ProcessRunner_EmptyFileName_ReturnsSafeError()
    {
        var result = await ProcessRunner.RunAsync("", new[] { "--version" });
        Assert.False(result.Success);
        Assert.Contains("no válido", result.StandardError);
    }

    [Fact]
    public void Constants_SupportTelegramUrl_MatchesNarayanPg()
    {
        Assert.Equal("https://t.me/narayanpg", CazadorYTM.Core.Constants.SupportTelegramUrl);
    }

    [Fact]
    public async Task CookieService_SaveCookiesFromTextAsync_WritesUtf8WithoutBom()
    {
        var targetFile = Path.Combine(_tempDir, "cookies_no_bom.txt");
        var rawNetscape = "# Netscape HTTP Cookie File\n" +
                          ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tabc123\n";

        var result = await CookieService.SaveCookiesFromTextAsync(rawNetscape, targetFile);

        Assert.True(result.Success);
        var bytes = File.ReadAllBytes(targetFile);
        Assert.False(
            bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "El archivo de cookies no debe empezar con BOM UTF-8; yt-dlp lo rechaza.");
        Assert.Equal((byte)'#', bytes[0]);
    }

    [Fact]
    public async Task CookieService_ImportCookiesAsync_WritesUtf8WithoutBom()
    {
        var sourceFile = Path.Combine(_tempDir, "cookies_source.txt");
        var targetFile = Path.Combine(_tempDir, "cookies_imported.txt");
        var rawNetscape = "# Netscape HTTP Cookie File\n" +
                          ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tabc123\n";
        File.WriteAllText(sourceFile, rawNetscape, new UTF8Encoding(true));

        var result = await CookieService.ImportCookiesAsync(sourceFile, targetFile);

        Assert.True(result.Success);
        var bytes = File.ReadAllBytes(targetFile);
        Assert.False(
            bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
            "El archivo importado no debe empezar con BOM UTF-8; yt-dlp lo rechaza.");
        Assert.Equal((byte)'#', bytes[0]);
    }

    [Fact]
    public void CookieService_RepairBomIfNeeded_RemovesBomAndPreservesContent()
    {
        var targetFile = Path.Combine(_tempDir, "cookies_with_bom.txt");
        var content = "# Netscape HTTP Cookie File\n" +
                      ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tabc123\n";
        File.WriteAllText(targetFile, content, new UTF8Encoding(true));

        Assert.True(CookieService.RepairBomIfNeeded(targetFile));

        var bytes = File.ReadAllBytes(targetFile);
        Assert.Equal((byte)'#', bytes[0]);
        Assert.Equal(content, File.ReadAllText(targetFile, Encoding.UTF8));
        Assert.False(CookieService.RepairBomIfNeeded(targetFile));
    }

    [Fact]
    public void CookieService_RepairBomIfNeeded_MissingFile_ReturnsFalse()
    {
        Assert.False(CookieService.RepairBomIfNeeded(Path.Combine(_tempDir, "no_existe.txt")));
        Assert.False(CookieService.RepairBomIfNeeded(null));
    }

    [Fact]
    public async Task CookieService_SaveCookiesFromTextAsync_InvalidContent_DoesNotOverwriteExistingFile()
    {
        var targetFile = Path.Combine(_tempDir, "cookies_saved.txt");
        var validContent = "# Netscape HTTP Cookie File\n" +
                           ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tvalid_sid\n";
        File.WriteAllText(targetFile, validContent);

        var result = await CookieService.SaveCookiesFromTextAsync("esto no es un archivo de cookies", targetFile);

        Assert.False(result.Success);
        Assert.Equal(0, result.Count);
        Assert.Equal(validContent, File.ReadAllText(targetFile));
    }

    [Fact]
    public async Task CookieService_ImportCookiesAsync_InvalidFile_DoesNotOverwriteExistingFile()
    {
        var sourceFile = Path.Combine(_tempDir, "invalid_source.txt");
        var targetFile = Path.Combine(_tempDir, "cookies_destination.txt");
        var validContent = "# Netscape HTTP Cookie File\n" +
                           ".youtube.com\tTRUE\t/\tTRUE\t1790000000\tSID\tvalid_sid\n";

        File.WriteAllText(sourceFile, "contenido inválido sin columnas");
        File.WriteAllText(targetFile, validContent);

        var result = await CookieService.ImportCookiesAsync(sourceFile, targetFile);

        Assert.False(result.Success);
        Assert.Equal(validContent, File.ReadAllText(targetFile));
    }

    [Fact]
    public void YouTubeMusicSessionExpiredException_InheritsFromYouTubeMusicException()
    {
        var inner = new InvalidOperationException("Inner error");
        var ex = new YouTubeMusicSessionExpiredException("Sesión caducada", inner);

        Assert.IsAssignableFrom<YouTubeMusicException>(ex);
        Assert.Equal("Sesión caducada", ex.Message);
        Assert.Same(inner, ex.InnerException);
    }

    [Fact]
    public void YtDlpArgumentBuilder_AppendCookieArgs_PrefersExistingCookiesFileOverBrowser()
    {
        var tempCookies = Path.Combine(_tempDir, "cookies_arg_test.txt");
        File.WriteAllText(tempCookies, "# Netscape HTTP Cookie File\n");

        var argsWithFile = new List<string>();
        YtDlpArgumentBuilder.AppendCookieArgs(argsWithFile, tempCookies, "Chrome");
        Assert.Equal(new[] { "--cookies", tempCookies }, argsWithFile);

        var argsWithBrowser = new List<string>();
        YtDlpArgumentBuilder.AppendCookieArgs(argsWithBrowser, Path.Combine(_tempDir, "missing.txt"), "Firefox");
        Assert.Equal(new[] { "--cookies-from-browser", "firefox" }, argsWithBrowser);

        var argsWithNone = new List<string>();
        YtDlpArgumentBuilder.AppendCookieArgs(argsWithNone, null, "Ninguno");
        Assert.Empty(argsWithNone);
    }
}
