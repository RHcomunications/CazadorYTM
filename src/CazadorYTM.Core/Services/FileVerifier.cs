namespace CazadorYTM.Core.Services;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CazadorYTM.Core;
using CazadorYTM.Core.Models;

public static class FileVerifier
{
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".opus", ".wav", ".ogg", ".wma", ".aac", ".webm", ".mp4"
    };

    private static readonly HashSet<int> ValidSampleRates = new()
    {
        8000, 11025, 16000, 22050, 32000, 44100, 48000, 88200, 96000
    };

    private const double MinDurationSecs = 5.0;
    private const string ReportFilename = "_REPORTE_INTEGRIDAD.txt";
    private const int MaxVerifyWorkers = 4;
    private const int MaxFilesToVerify = 20000;

    private static readonly Regex AnsiEscapeRegex = new(@"\x1b\[[0-9;]*[a-zA-ZK]|\x1b\[[0-9;]*[A-Za-z]");

    private static string? RunFfprobe(string ffprobePath, string filepath)
    {
        var args = new[]
        {
            "-v", "fatal",
            "-print_format", "json",
            "-show_streams",
            "-show_format",
            filepath
        };

        try
        {
            var result = ProcessRunner.RunAsync(
                ffprobePath,
                args,
                timeoutMs: 10000,
                maxCapturedChars: 2 * 1024 * 1024).GetAwaiter().GetResult();

            if (result.TimedOut || result.OutputTruncated)
                return null;

            return string.IsNullOrWhiteSpace(result.StandardOutput) ? null : result.StandardOutput;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string? DecodeCheck(string ffprobePath, string filepath)
    {
        var dir = Path.GetDirectoryName(ffprobePath);
        var ffmpegPath = !string.IsNullOrEmpty(dir)
            ? Path.Combine(dir, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffmpeg.exe" : "ffmpeg")
            : (Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffmpeg.exe" : "ffmpeg");

        var args = new[]
        {
            "-v", "error",
            "-i", filepath,
            "-f", "null",
            "-"
        };

        try
        {
            var result = ProcessRunner.RunAsync(
                ffmpegPath,
                args,
                timeoutMs: 30000,
                maxCapturedChars: 1024 * 1024).GetAwaiter().GetResult();

            if (result.TimedOut)
            {
                return "Timeout al decodificar (proceso colgado)";
            }

            if (result.ExitCode != 0)
            {
                if (!string.IsNullOrWhiteSpace(result.StandardError))
                {
                    var errors = result.StandardError.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Where(l => !string.IsNullOrWhiteSpace(l))
                        .Take(3)
                        .ToList();
                    if (errors.Count > 0)
                        return string.Join("; ", errors);
                }
                return $"Fallo al decodificar audio (código {result.ExitCode})";
            }
            return null;
        }
        catch (TimeoutException)
        {
            return "Timeout al decodificar (posible archivo muy grande o corrupto)";
        }
        catch (Exception e)
        {
            return $"Error de sistema: {e.Message}";
        }
    }

    internal static void EvaluateProbeMetadata(JsonElement formatInfo, JsonElement streams, ResultadoArchivo r)
    {
        static string? ReadStr(JsonElement element) =>
            element.ValueKind == JsonValueKind.String ? element.GetString() : null;

        var audioStream = streams.ValueKind == JsonValueKind.Array
            ? streams.EnumerateArray().FirstOrDefault(s =>
                s.TryGetProperty("codec_type", out var ct) && ReadStr(ct) == "audio")
            : default;

        var videoStream = streams.ValueKind == JsonValueKind.Array
            ? streams.EnumerateArray().FirstOrDefault(s =>
                s.TryGetProperty("codec_type", out var ct) && ReadStr(ct) == "video")
            : default;

        EvaluateStreamPresenceAndDuration(formatInfo, streams, audioStream, videoStream, r);
    }

    private static string? TryReadDurationString(JsonElement formatInfo, JsonElement streams)
    {
        static bool IsPresentLocal(JsonElement element) =>
            element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

        static string? ReadStr(JsonElement element) =>
            element.ValueKind == JsonValueKind.String ? element.GetString() : null;

        var durStr = IsPresentLocal(formatInfo) && formatInfo.TryGetProperty("duration", out var dur)
            ? ReadStr(dur)
            : null;
        if (string.IsNullOrEmpty(durStr) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streams.EnumerateArray())
            {
                if (s.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.String)
                {
                    durStr = d.GetString();
                    if (!string.IsNullOrEmpty(durStr)) break;
                }
            }
        }
        return durStr;
    }

    private static void EvaluateStreamPresenceAndDuration(
        JsonElement formatInfo,
        JsonElement streams,
        JsonElement audioStream,
        JsonElement videoStream,
        ResultadoArchivo r)
    {
        var hasAudio = audioStream.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
        var hasVideo = videoStream.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

        if (!hasAudio && !hasVideo)
        {
            r.Errores.Add("No se encontró ningún stream de audio ni de video en el archivo");
            return;
        }

        if (!hasAudio && hasVideo)
        {
            r.Advertencias.Add("El archivo contiene stream de video sin audio");
        }

        var durStr = TryReadDurationString(formatInfo, streams);
        if (!string.IsNullOrEmpty(durStr) &&
            double.TryParse(durStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var durSecs) &&
            durSecs <= 0)
        {
            r.Errores.Add("La duración del archivo es cero o inválida");
        }
    }

    /// <summary>
    /// Verifica la integridad de un archivo multimedia mediante <c>ffprobe</c> (y <c>ffmpeg</c> en modo profundo).
    /// No llamar desde el hilo de UI; usar <c>Task.Run</c> porque ejecuta subprocesos de forma síncrona.
    /// </summary>
    public static ResultadoArchivo VerificarArchivo(string ffprobeExe, string filepath, bool deepVerify = false)
    {
        var r = new ResultadoArchivo(filepath);

        var probeDataStr = RunFfprobe(ffprobeExe, filepath);

        if (probeDataStr is null)
        {
            r.Errores.Add("ffprobe no pudo leer el archivo (posible corrupción total)");
            return r;
        }

        JsonDocument probeData;
        try
        {
            probeData = JsonDocument.Parse(probeDataStr);
        }
        catch (JsonException)
        {
            r.Errores.Add("ffprobe devolvió información no válida para el archivo");
            return r;
        }

        using var probeDataScope = probeData;

        var root = probeData.RootElement;
        var formatInfo = root.TryGetProperty("format", out var fmt) ? fmt : default;
        var streams = root.TryGetProperty("streams", out var str) ? str : default;

        static bool IsPresent(JsonElement element) =>
            element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

        static string? ReadString(JsonElement element) =>
            element.ValueKind == JsonValueKind.String ? element.GetString() : null;

        try
        {
            var tBytes = new FileInfo(filepath).Length;
            r.Info["Tamaño"] = $"{tBytes / (1024.0 * 1024.0):F2} MB";
            if (tBytes == 0)
            {
                r.Errores.Add("El archivo tiene 0 bytes (está vacío)");
                return r;
            }
        }
        catch (Exception)
        {
            r.Errores.Add("No se pudo obtener el tamaño del archivo");
            return r;
        }

        var audioStream = streams.ValueKind == JsonValueKind.Array
            ? streams.EnumerateArray().FirstOrDefault(s =>
                s.TryGetProperty("codec_type", out var ct) && ReadString(ct) == "audio")
            : default;

        var videoStream = streams.ValueKind == JsonValueKind.Array
            ? streams.EnumerateArray().FirstOrDefault(s =>
                s.TryGetProperty("codec_type", out var ct) && ReadString(ct) == "video")
            : default;

        EvaluateStreamPresenceAndDuration(formatInfo, streams, audioStream, videoStream, r);
        if (r.Errores.Count > 0)
        {
            return r;
        }

        var primaryStream = IsPresent(audioStream) ? audioStream : videoStream;
        var codecName = primaryStream.TryGetProperty("codec_name", out var cn)
            ? ReadString(cn)?.ToUpperInvariant()
            : null;
        r.Info["Códec"] = codecName ?? "DESCONOCIDO";

        if (IsPresent(audioStream) && audioStream.TryGetProperty("sample_rate", out var sr))
        {
            try
            {
                var sampleRate = sr.ValueKind == JsonValueKind.Number
                    ? sr.GetInt32()
                    : int.Parse(ReadString(sr) ?? "0", System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture);
                r.Info["Frecuencia"] = $"{sampleRate} Hz";
                if (!ValidSampleRates.Contains(sampleRate))
                    r.Advertencias.Add($"Frecuencia de muestreo inusual: {sampleRate} Hz");
            }
            catch { }
        }
        else if (IsPresent(audioStream))
        {
            r.Advertencias.Add("No se pudo leer la frecuencia de muestreo");
        }

        var channels = IsPresent(audioStream) && audioStream.TryGetProperty("channels", out var ch) && ch.ValueKind == JsonValueKind.Number
            ? ch.GetInt32()
            : 0;
        var channelLayout = IsPresent(audioStream) && audioStream.TryGetProperty("channel_layout", out var cl) ? ReadString(cl) : null;
        if (IsPresent(audioStream))
        {
            if (channels == 1)
                r.Info["Canales"] = "1 (Mono)";
            else if (channels == 2)
                r.Info["Canales"] = "2 (Estéreo)";
            else if (channels > 2)
                r.Info["Canales"] = $"{channels} ({channelLayout ?? "Multicanal"})";
            else
                r.Info["Canales"] = "Desconocido";
        }

        var durStr = TryReadDurationString(formatInfo, streams);

        if (!string.IsNullOrEmpty(durStr))
        {
            try
            {
                var durSecs = double.Parse(durStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
                var mins = (int)(durSecs / 60);
                var secs = (int)(durSecs % 60);
                r.Info["Duración"] = $"{mins}:{secs:D2} ({durSecs:F1}s)";
                if (durSecs > 0 && durSecs < MinDurationSecs)
                    r.Advertencias.Add($"Duración muy corta ({durSecs:F1}s, mínimo {MinDurationSecs}s)");
            }
            catch { }
        }

        var bitrateStr = IsPresent(formatInfo) && formatInfo.TryGetProperty("bit_rate", out var br)
            ? ReadString(br)
            : null;
        if (string.IsNullOrEmpty(bitrateStr) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streams.EnumerateArray())
            {
                if (s.TryGetProperty("bit_rate", out var b) && b.ValueKind == JsonValueKind.String)
                {
                    bitrateStr = b.GetString();
                    if (!string.IsNullOrEmpty(bitrateStr)) break;
                }
            }
        }

        if (!string.IsNullOrEmpty(bitrateStr))
        {
            try
            {
                var brKbps = int.Parse(bitrateStr, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture) / 1000;
                r.Info["Bitrate"] = $"{brKbps} kbps";
                if (brKbps < 64)
                    r.Advertencias.Add($"Bitrate excesivamente bajo ({brKbps} kbps)");
            }
            catch { }
        }

        JsonElement tagsProp = default;
        var hasTags = (IsPresent(formatInfo) && formatInfo.TryGetProperty("tags", out tagsProp) && tagsProp.ValueKind == JsonValueKind.Object) ||
                      (IsPresent(audioStream) && audioStream.TryGetProperty("tags", out tagsProp) && tagsProp.ValueKind == JsonValueKind.Object);

        if (hasTags)
        {
            var tagsLower = new Dictionary<string, string>();
            foreach (var prop in tagsProp.EnumerateObject())
                tagsLower[prop.Name.ToLowerInvariant()] = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString() ?? ""
                    : prop.Value.ToString();

            var tieneTitulo = tagsLower.ContainsKey("title") && !string.IsNullOrEmpty(tagsLower["title"]);
            var tieneArtista = tagsLower.ContainsKey("artist") && !string.IsNullOrEmpty(tagsLower["artist"]);

            if (tieneTitulo && tieneArtista)
                r.Info["Etiquetas"] = $"\"{tagsLower["title"]}\" — {tagsLower["artist"]}";
            else if (tieneTitulo)
                r.Info["Etiquetas"] = $"\"{tagsLower["title"]}\" (Sin artista)";
            else
                r.Advertencias.Add("Faltan etiquetas ID3/metadatos principales (Título/Artista)");
        }
        else
        {
            r.Advertencias.Add("Faltan etiquetas ID3/metadatos principales (Título/Artista)");
        }

        if (deepVerify && r.Ok)
        {
            var errDecode = DecodeCheck(ffprobeExe, filepath);
            if (errDecode is not null)
                r.Errores.Add($"Corrupción en stream de audio: {errDecode}");
        }

        return r;
    }

    public static List<ResultadoArchivo> VerificarDirectorio(
        string carpeta,
        Action<string>? loggerCallback = null,
        Action<int, string>? progressCallback = null,
        bool deepVerify = false,
        int maxWorkers = MaxVerifyWorkers,
        System.Threading.CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(carpeta))
        {
            loggerCallback?.Invoke($"[ERROR] La carpeta no existe: {carpeta}");
            return new List<ResultadoArchivo>();
        }

        var ffprobeLoc = BinaryManager.FindFfmpegPath();
        if (ffprobeLoc is null)
        {
            loggerCallback?.Invoke("[ERROR] ffprobe/ffmpeg no encontrado. No se puede verificar la integridad.");
            return new List<ResultadoArchivo>();
        }

        var ffprobeExe = Path.Combine(ffprobeLoc, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffprobe.exe" : "ffprobe");

        var enumOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };

        var boundedAudio = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var omitidos = 0;
        foreach (var f in Directory.EnumerateFiles(carpeta, "*.*", enumOptions))
        {
            if (!AudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                continue;

            if (boundedAudio.Count < MaxFilesToVerify)
            {
                boundedAudio.Add(f);
            }
            else
            {
                omitidos++;
                var max = boundedAudio.Max;
                if (max != null && StringComparer.OrdinalIgnoreCase.Compare(f, max) < 0)
                {
                    boundedAudio.Remove(max);
                    boundedAudio.Add(f);
                }
            }
        }

        if (boundedAudio.Count == 0)
        {
            loggerCallback?.Invoke("[AVISO] No se encontraron archivos de audio soportados en la carpeta.");
            return new List<ResultadoArchivo>();
        }

        var archivosAudio = boundedAudio.ToList();
        if (omitidos > 0)
        {
            loggerCallback?.Invoke($"[AVISO] Se verificarán los primeros {MaxFilesToVerify} archivos ({omitidos} omitidos por límite de memoria).");
        }

        var total = archivosAudio.Count;
        loggerCallback?.Invoke($"[SISTEMA] Iniciando verificación {(deepVerify ? "profunda" : "rápida")} de {total} archivos con {maxWorkers} hilos...");

        var resultados = new List<ResultadoArchivo>();
        var lockObj = new object();
        var progressLock = new object();
        var completed = 0;
        var lastPublishedDone = 0;

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxWorkers,
            CancellationToken = cancellationToken
        };

        try
        {
            Parallel.ForEach(archivosAudio, options, fpath =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                ResultadoArchivo res;
                try
                {
                    res = VerificarArchivo(ffprobeExe, fpath, deepVerify);
                }
                catch (Exception e)
                {
                    res = new ResultadoArchivo(fpath);
                    res.Errores.Add($"Excepción durante verificación: {e.Message}");
                }

                int done;
                lock (lockObj)
                {
                    resultados.Add(res);
                    done = ++completed;
                }

                if (progressCallback != null)
                {
                    lock (progressLock)
                    {
                        if (done > lastPublishedDone)
                        {
                            lastPublishedDone = done;
                            var pct = (int)((done * 100.0) / total);
                            progressCallback(pct, $"{done}/{total}");
                        }
                    }
                }
            });
        }
        catch (OperationCanceledException)
        {
            loggerCallback?.Invoke("[AVISO] Verificación cancelada por el usuario.");
        }

        resultados.Sort((a, b) => string.Compare(a.Nombre, b.Nombre, StringComparison.Ordinal));

        var reporteContent = IntegrityReportFormatter.Build(resultados, carpeta);
        var reportePath = Path.Combine(carpeta, ReportFilename);
        try
        {
            File.WriteAllText(reportePath, reporteContent, Encoding.UTF8);
            loggerCallback?.Invoke($"[SISTEMA] Reporte de integridad guardado en: {reportePath}");
        }
        catch (Exception)
        {
            loggerCallback?.Invoke("[AVISO] No se pudo guardar el archivo de reporte.");
        }

        var (ok, warn, err) = Helpers.SummarizeResults(resultados);
        loggerCallback?.Invoke($"[SISTEMA] Verificación finalizada: {ok} OK, {warn} Avisos, {err} Errores.");

        return resultados;
    }

    public class VerificadorArchivos
    {
        private readonly string? _ffprobePath;

        public VerificadorArchivos(string? ffprobePath = null)
        {
            _ffprobePath = ffprobePath ?? BinaryManager.FindFfmpegPath();
        }

        public ResultadoArchivo VerificarArchivo(string filepath, bool deepVerify = false)
        {
            if (string.IsNullOrEmpty(_ffprobePath))
            {
                var r = new ResultadoArchivo(filepath);
                r.Errores.Add("ffprobe no encontrado");
                return r;
            }

            var ffprobeExe = Path.Combine(_ffprobePath, Environment.OSVersion.Platform == PlatformID.Win32NT ? "ffprobe.exe" : "ffprobe");
            return FileVerifier.VerificarArchivo(ffprobeExe, filepath, deepVerify);
        }

        public List<ResultadoArchivo> VerificarDirectorio(string carpeta, Action<string>? loggerCallback = null, Action<int, string>? progressCallback = null, bool deepVerify = false)
        {
            return FileVerifier.VerificarDirectorio(carpeta, loggerCallback, progressCallback, deepVerify);
        }
    }
}