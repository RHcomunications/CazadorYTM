namespace CazadorYTM.Core.Services;

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CazadorYTM.Core;

public class AppReleaseInfo
{
    public bool CheckSucceeded { get; set; }
    public string? ErrorMessage { get; set; }
    public bool HasUpdate { get; set; }
    public string CurrentVersion { get; set; } = Constants.AppVersion;
    public string LatestVersion { get; set; } = string.Empty;
    public string TagName { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string? AssetDownloadUrl { get; set; }
    public string? AssetName { get; set; }
    public string? AssetSha256 { get; set; }
    public string? ChecksumDownloadUrl { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public DateTime? PublishedAt { get; set; }
}

public static class AppUpdaterService
{
    private static readonly HttpClient HttpClient = SharedHttpClient.GitHubAndDownloads;

    public static async Task<AppReleaseInfo> CheckAppUpdateAsync(string repo = Constants.GitHubRepo)
    {
        var result = new AppReleaseInfo();
        try
        {
            var url = $"https://api.github.com/repos/{repo}/releases/latest";
            using var response = await HttpClient.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                result.CheckSucceeded = false;
                result.ErrorMessage = $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase})";
                return result;
            }

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("tag_name", out var tagProp))
            {
                result.TagName = tagProp.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("body", out var bodyProp))
            {
                result.ReleaseNotes = FormatReleaseNotesForDisplay(bodyProp.GetString() ?? string.Empty);
            }

            if (root.TryGetProperty("html_url", out var htmlProp))
            {
                result.HtmlUrl = htmlProp.GetString() ?? string.Empty;
            }

            if (root.TryGetProperty("published_at", out var pubProp) && pubProp.TryGetDateTime(out var pubDate))
            {
                result.PublishedAt = pubDate;
            }

            // Clean version tag: "v1.2.0" -> "1.2.0"
            var cleanTag = Regex.Replace(result.TagName, @"^[^\d]*", "");
            result.LatestVersion = cleanTag;

            var cleanLocal = Regex.Replace(Constants.AppVersion, @"^[^\d]*", "");

            result.HasUpdate = IsRemoteVersionNewer(cleanTag, cleanLocal);
            result.CheckSucceeded = true;

            // Find release zip asset
            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    if (asset.TryGetProperty("name", out var nameProp) &&
                        asset.TryGetProperty("browser_download_url", out var dlProp))
                    {
                        var name = nameProp.GetString() ?? string.Empty;
                        var dlUrl = dlProp.GetString() ?? string.Empty;

                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            result.AssetName = name;
                            result.AssetDownloadUrl = dlUrl;

                            if (asset.TryGetProperty("digest", out var digestProp) &&
                                DownloadIntegrity.TryNormalizeSha256(digestProp.GetString(), out var digest))
                            {
                                result.AssetSha256 = digest;
                            }

                            break;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(result.AssetName) &&
                    root.TryGetProperty("assets", out var checksumAssets) &&
                    checksumAssets.ValueKind == JsonValueKind.Array)
                {
                    var checksumName = result.AssetName + ".sha256";
                    foreach (var asset in checksumAssets.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                        if (!string.Equals(name, checksumName, StringComparison.OrdinalIgnoreCase))
                            continue;

                        result.ChecksumDownloadUrl = asset.TryGetProperty("browser_download_url", out var checksumUrlProp)
                            ? checksumUrlProp.GetString()
                            : null;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            result.CheckSucceeded = false;
            result.ErrorMessage = ex.Message;
            Debug.WriteLine($"[AppUpdater] Error comprobando actualización: {ex.Message}");
        }

        return result;
    }

    public static bool IsRemoteVersionNewer(string remoteVersionStr, string localVersionStr)
    {
        static string StripBuildMetadata(string? raw)
        {
            var value = (raw ?? string.Empty).Trim();
            var plusIdx = value.IndexOf('+');
            return plusIdx >= 0 ? value[..plusIdx] : value;
        }

        return BinaryUpdateHelpers.CompareVersionStrings(
            StripBuildMetadata(remoteVersionStr),
            StripBuildMetadata(localVersionStr)) > 0;
    }

    public static async Task DownloadAndApplyUpdateAsync(
        string assetUrl,
        string targetBaseDir,
        Action<string>? statusCallback = null,
        Action<int>? progressCallback = null,
        string? expectedSha256 = null,
        string? checksumUrl = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(assetUrl, UriKind.Absolute, out var assetUri) ||
            assetUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("La URL del paquete de actualización no es válida.");
        }

        if (!string.IsNullOrWhiteSpace(checksumUrl) &&
            (!Uri.TryCreate(checksumUrl, UriKind.Absolute, out var checksumUri) ||
             checksumUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("La URL del checksum de actualización no es válida.");
        }

        if (!DownloadIntegrity.TryNormalizeSha256(expectedSha256, out var verifiedSha256) &&
            !string.IsNullOrWhiteSpace(checksumUrl))
        {
            verifiedSha256 = await DownloadIntegrity.FetchSha256Async(
                HttpClient,
                checksumUrl,
                cancellationToken) ?? string.Empty;
        }

        if (!DownloadIntegrity.TryNormalizeSha256(verifiedSha256, out verifiedSha256))
        {
            throw new InvalidOperationException(
                "La actualización no incluye un checksum SHA-256 verificable y no se aplicará.");
        }

        EnsureDirectoryWritable(targetBaseDir);

        var tempRoot = Path.Combine(Path.GetTempPath(), $"CazadorYTM_Update_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        var tempZip = Path.Combine(tempRoot, "update_package.zip");
        var extractedDir = Path.Combine(tempRoot, "extracted");

        statusCallback?.Invoke("Descargando paquete de actualización desde GitHub...");

        try
        {
            using (var response = await HttpClient.GetAsync(
                       assetUrl,
                       HttpCompletionOption.ResponseHeadersRead,
                       cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidDataException("La descarga del paquete no usa HTTPS.");
                }

                const long maxDownloadBytes = 1024L * 1024 * 1024;
                var totalBytes = response.Content.Headers.ContentLength ?? -1L;
                if (totalBytes > maxDownloadBytes)
                {
                    throw new InvalidDataException("El paquete de actualización excede el tamaño máximo permitido.");
                }

                var downloadedBytes = 0L;

                using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None);

                var buffer = new byte[64 * 1024];
                int read;
                while ((read = await contentStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                {
                    downloadedBytes += read;
                    if (downloadedBytes > 1024L * 1024 * 1024)
                    {
                        throw new InvalidDataException("El paquete de actualización excede el tamaño máximo permitido.");
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    if (totalBytes > 0 && progressCallback != null)
                    {
                        var pct = (int)(downloadedBytes * 100 / totalBytes);
                        progressCallback(Math.Clamp(pct, 0, 100));
                    }
                }
            }

            statusCallback?.Invoke("Verificando integridad del paquete...");
            await DownloadIntegrity.VerifyFileAsync(tempZip, verifiedSha256, cancellationToken);
        }
        catch
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
            throw;
        }

        statusCallback?.Invoke("Extrayendo paquete de actualización...");
        Directory.CreateDirectory(extractedDir);
        ValidateZipArchive(tempZip, extractedDir);
        ZipFile.ExtractToDirectory(tempZip, extractedDir, true);

        // If files are nested in a subfolder inside the zip, locate the real content root
        var actualSourceDir = extractedDir;
        var subDirs = Directory.GetDirectories(extractedDir);
        if (subDirs.Length == 1 && !File.Exists(Path.Combine(extractedDir, "CazadorYTM.Gui.exe")) && !File.Exists(Path.Combine(extractedDir, "CazadorYTM.Gui.dll")))
        {
            actualSourceDir = subDirs[0];
        }

        if (!File.Exists(Path.Combine(actualSourceDir, "CazadorYTM.Gui.exe")) &&
            !File.Exists(Path.Combine(actualSourceDir, "CazadorYTM.Gui.dll")))
        {
            throw new InvalidDataException("El paquete de actualización no contiene CazadorYTM.Gui.exe ni CazadorYTM.Gui.dll.");
        }

        statusCallback?.Invoke("Preparando script de actualización y reinicio...");

        var batPath = Path.Combine(tempRoot, "apply_update.bat");
        var batContent = GenerateUpdateBatchScript(actualSourceDir, targetBaseDir, tempRoot);
        File.WriteAllText(batPath, batContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        statusCallback?.Invoke("Reiniciando Cazador YTM para completar la actualización...");

        var cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        if (!File.Exists(cmdExe))
        {
            cmdExe = "cmd.exe";
        }

        var psi = new ProcessStartInfo
        {
            FileName = cmdExe,
            Arguments = $"/s /c \"\"{batPath}\"\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = tempRoot
        };

        var started = Process.Start(psi);
        if (started == null)
        {
            throw new InvalidOperationException("No se pudo iniciar el proceso de actualización (cmd.exe).");
        }
    }

    internal static void EnsureDirectoryWritable(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new ArgumentException("La carpeta de destino no es válida.", nameof(directoryPath));
        }

        Directory.CreateDirectory(directoryPath);
        var probeFile = Path.Combine(directoryPath, $".cazador_write_probe_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(probeFile, "ok", new UTF8Encoding(false));
        }
        finally
        {
            try { if (File.Exists(probeFile)) File.Delete(probeFile); } catch { }
        }
    }

    internal static void ValidateZipArchive(string zipPath, string destinationDir)
    {
        var destinationRoot = Path.GetFullPath(destinationDir);
        long totalLength = 0;

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            totalLength += entry.Length;
            if (totalLength > 2L * 1024 * 1024 * 1024)
            {
                throw new InvalidDataException("El paquete de actualización excede el tamaño máximo permitido.");
            }

            var targetPath = Path.GetFullPath(Path.Combine(destinationRoot, entry.FullName));
            var relativePath = Path.GetRelativePath(destinationRoot, targetPath);
            if (relativePath.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
            {
                throw new InvalidDataException("El paquete de actualización contiene una ruta no válida.");
            }
        }
    }

    public static string FormatReleaseNotesForDisplay(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return string.Empty;

        var text = markdown;
        // Strip markdown header indicators (e.g. ## Title -> Title)
        text = Regex.Replace(text, @"^#{1,6}\s*", "", RegexOptions.Multiline);
        // Strip bold and italic markdown markers
        text = Regex.Replace(text, @"\*\*([^*]+)\*\*", "$1");
        text = Regex.Replace(text, @"\*([^*]+)\*", "$1");
        // Strip inline code markers
        text = Regex.Replace(text, @"`([^`]+)`", "$1");
        // Replace markdown list dashes with clear bullet points
        text = Regex.Replace(text, @"^\s*-\s+", "  • ", RegexOptions.Multiline);
        return text.Trim();
    }

    public static string GenerateUpdateBatchScript(string actualSourceDir, string targetBaseDir, string? tempRoot = null)
    {
        static string EscapeBatchPath(string path)
        {
            if (path.IndexOfAny(new[] { '\r', '\n', '"', '&', '|', '^', '!', '<', '>' }) >= 0)
            {
                throw new ArgumentException("La ruta de actualización contiene caracteres no permitidos.", nameof(path));
            }
            var trimmed = path.TrimEnd('\\', '/');
            if (trimmed.Length == 2 && trimmed[1] == ':')
            {
                trimmed += "\\";
            }
            return trimmed.Replace("%", "%%", StringComparison.Ordinal);
        }

        var safeSourceDir = EscapeBatchPath(actualSourceDir);
        var safeTargetDir = EscapeBatchPath(targetBaseDir);
        var safeTempRoot = string.IsNullOrEmpty(tempRoot) ? null : EscapeBatchPath(tempRoot);

        var batContent = new StringBuilder();
        batContent.AppendLine("@echo off");
        batContent.AppendLine("chcp 65001 > nul");
        batContent.AppendLine("set RETRIES=0");
        batContent.AppendLine(":WAIT_LOOP");
        batContent.AppendLine("tasklist /FI \"IMAGENAME eq CazadorYTM.Gui.exe\" 2>NUL | find /I /N \"CazadorYTM.Gui.exe\">NUL");
        batContent.AppendLine("if \"%ERRORLEVEL%\"==\"0\" (");
        batContent.AppendLine("    set /a RETRIES+=1");
        batContent.AppendLine("    if %RETRIES% geq 30 (");
        batContent.AppendLine("        taskkill /F /IM CazadorYTM.Gui.exe >nul 2>&1");
        batContent.AppendLine("        timeout /t 1 /nobreak > nul");
        batContent.AppendLine("        goto APPLY_COPY");
        batContent.AppendLine("    )");
        batContent.AppendLine("    timeout /t 1 /nobreak > nul");
        batContent.AppendLine("    goto WAIT_LOOP");
        batContent.AppendLine(")");
        batContent.AppendLine(":APPLY_COPY");
        batContent.AppendLine("timeout /t 1 /nobreak > nul");
        batContent.AppendLine($"xcopy \"{safeSourceDir}\\*\" \"{safeTargetDir}\\\" /E /Y /Q /R /H");
        batContent.AppendLine("if errorlevel 1 (");
        batContent.AppendLine("    timeout /t 2 /nobreak > nul");
        batContent.AppendLine($"    xcopy \"{safeSourceDir}\\*\" \"{safeTargetDir}\\\" /E /Y /Q /R /H");
        batContent.AppendLine(")");
        batContent.AppendLine("if errorlevel 1 goto UPDATE_FAILED");
        batContent.AppendLine($"cd /d \"{safeTargetDir}\"");
        batContent.AppendLine("if exist \"CazadorYTM.Gui.exe\" (");
        batContent.AppendLine("    start \"\" \"CazadorYTM.Gui.exe\"");
        batContent.AppendLine(")");
        if (!string.IsNullOrEmpty(safeTempRoot))
        {
            batContent.AppendLine("cd /d \"%TEMP%\"");
            batContent.AppendLine($"start \"\" /b cmd /c ping 127.0.0.1 -n 4 ^>nul ^& rd /s /q \"{safeTempRoot}\"");
        }
        batContent.AppendLine("exit /b 0");
        batContent.AppendLine(":UPDATE_FAILED");
        batContent.AppendLine("echo [%DATE% %TIME%] Update copy failed >> \"%TEMP%\\CazadorYTM_update_error.log\"");
        batContent.AppendLine($"cd /d \"{safeTargetDir}\"");
        batContent.AppendLine("if exist \"CazadorYTM.Gui.exe\" (");
        batContent.AppendLine("    start \"\" \"CazadorYTM.Gui.exe\"");
        batContent.AppendLine(")");
        batContent.AppendLine("exit /b 1");
        return batContent.ToString();
    }

    public static bool CleanStaleUpdateArtifacts(string? tempPath = null)
    {
        var cleaned = false;
        try
        {
            if (tempPath != null)
            {
                if (Directory.Exists(tempPath))
                {
                    Directory.Delete(tempPath, true);
                    cleaned = true;
                }
                return cleaned;
            }

            var tempBase = Path.GetTempPath();
            var candidates = new List<string> { Path.Combine(tempBase, "CazadorYTM_Update") };
            try
            {
                candidates.AddRange(Directory.GetDirectories(tempBase, "CazadorYTM_Update_*"));
            }
            catch { }

            foreach (var root in candidates)
            {
                if (!Directory.Exists(root)) continue;
                var age = DateTime.UtcNow - Directory.GetLastWriteTimeUtc(root);
                if (age > TimeSpan.FromMinutes(2))
                {
                    try
                    {
                        Directory.Delete(root, true);
                        cleaned = true;
                    }
                    catch { }
                }
            }
        }
        catch { }

        return cleaned;
    }
}
