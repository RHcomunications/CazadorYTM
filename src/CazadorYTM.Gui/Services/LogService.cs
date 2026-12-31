namespace CazadorYTM.Gui.Services;

using System;
using System.IO;
using System.Text;
using System.Windows;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;

public class LogService
{
    private static readonly Lazy<LogService> _instance = new(() => new LogService());
    public static LogService Instance => _instance.Value;

    private const long MaxLogBytes = 5 * 1024 * 1024;
    private const int MaxMessageLength = 8192;
    private readonly object _lock = new();
    private string _logFilePath;
    private readonly string _fallbackLogFilePath;
    private readonly Action<string>? _fallbackWarningCallback;
    private StreamWriter? _writer;
    private long _currentLogBytes;
    private bool _fallbackNotified;
    private readonly System.Threading.Timer _flushTimer;

    public bool UsingFallbackLog { get; private set; }
    public string? LastWriteError { get; private set; }

    public event Action<string, string>? OnLogReceived;
    public event Action<string>? OnLogWriteWarning;

    public LogService()
        : this(
            Path.Combine(Helpers.GetBaseDir(), "casador.log"),
            Path.Combine(DiagnosticReportService.GetDefaultFallbackLogDirectory(), "casador.log"),
            null)
    {
    }

    internal LogService(string primaryLogPath, string fallbackLogPath, Action<string>? fallbackWarningCallback = null)
    {
        _logFilePath = primaryLogPath;
        _fallbackLogFilePath = fallbackLogPath;
        _fallbackWarningCallback = fallbackWarningCallback;
        try
        {
            if (File.Exists(_logFilePath))
            {
                _currentLogBytes = new FileInfo(_logFilePath).Length;
            }
        }
        catch { }

        _flushTimer = new System.Threading.Timer(_ => Flush(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
    }

    private void EnsureWriterLocked()
    {
        if (_writer != null) return;
        var dir = Path.GetDirectoryName(_logFilePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var fs = new FileStream(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(fs, Encoding.UTF8) { AutoFlush = false };
    }

    private string? TrySwitchToFallbackLocked(Exception ex)
    {
        LastWriteError = ex.Message;
        try { _writer?.Dispose(); } catch { }
        _writer = null;

        if (!UsingFallbackLog && !string.Equals(_logFilePath, _fallbackLogFilePath, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var fbDir = Path.GetDirectoryName(_fallbackLogFilePath);
                if (!string.IsNullOrEmpty(fbDir) && !Directory.Exists(fbDir))
                {
                    Directory.CreateDirectory(fbDir);
                }

                _logFilePath = _fallbackLogFilePath;
                _currentLogBytes = File.Exists(_logFilePath) ? new FileInfo(_logFilePath).Length : 0;
                UsingFallbackLog = true;
                EnsureWriterLocked();
            }
            catch (Exception fbEx)
            {
                LastWriteError = $"{ex.Message}; fallback: {fbEx.Message}";
                _writer = null;
            }
        }

        if (_fallbackNotified)
        {
            return null;
        }

        _fallbackNotified = true;
        var loc = LocalizationService.Instance;
        return string.Format(
            loc.Get("LogFallbackWarningMessage", "No se pudo escribir el archivo de registro en la carpeta principal ({0}). Se usará una ubicación alternativa o solo en memoria."),
            Helpers.SanitizeLogMessage(ex.Message));
    }

    public void Flush()
    {
        lock (_lock)
        {
            try
            {
                _writer?.Flush();
            }
            catch (Exception ex)
            {
                LastWriteError = ex.Message;
            }
        }
    }

    public void Log(string message, string level = "INFO")
    {
        message = Helpers.SanitizeLogMessage(message ?? string.Empty);
        if (message.Length > MaxMessageLength)
        {
            message = message[..MaxMessageLength] + "…";
        }

        var normalizedLevel = level.ToUpperInvariant();
        var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var line = $"[{timestamp}] [{normalizedLevel}] {message}";
        string? warningToRaise = null;

        lock (_lock)
        {
            try
            {
                var lineBytes = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                if (_currentLogBytes + lineBytes >= MaxLogBytes)
                {
                    RotateLogLocked();
                }

                EnsureWriterLocked();
                _writer!.WriteLine(line);
                _currentLogBytes += lineBytes;
                if (normalizedLevel == "ERROR")
                {
                    _writer.Flush();
                }
                else
                {
                    _flushTimer.Change(200, System.Threading.Timeout.Infinite);
                }
            }
            catch (Exception ex)
            {
                warningToRaise = TrySwitchToFallbackLocked(ex);
                if (_writer != null)
                {
                    try
                    {
                        _writer.WriteLine(line);
                        _currentLogBytes += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                        _writer.Flush();
                    }
                    catch (Exception retryEx)
                    {
                        LastWriteError = retryEx.Message;
                    }
                }
            }
        }

        if (warningToRaise != null)
        {
            _fallbackWarningCallback?.Invoke(warningToRaise);
            OnLogWriteWarning?.Invoke(warningToRaise);
            if (_fallbackWarningCallback == null && Application.Current?.Dispatcher != null)
            {
                var loc = LocalizationService.Instance;
                NotificationService.Instance.NotifyError(
                    loc.Get("LogFallbackWarningTitle", "Aviso de registro"),
                    warningToRaise);
            }
        }

        if (Application.Current?.Dispatcher != null)
        {
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                OnLogReceived?.Invoke(message, level);
            });
        }
        else
        {
            OnLogReceived?.Invoke(message, level);
        }
    }

    private void RotateLogLocked()
    {
        if (_writer != null)
        {
            try { _writer.Flush(); } catch { }
            finally
            {
                try { _writer.Dispose(); } catch { }
                _writer = null;
            }
        }

        var backupPath = _logFilePath + ".1";
        try
        {
            if (File.Exists(backupPath))
            {
                File.Delete(backupPath);
            }

            if (File.Exists(_logFilePath))
            {
                File.Move(_logFilePath, backupPath);
            }
        }
        catch
        {
            try
            {
                File.WriteAllText(_logFilePath, string.Empty, Encoding.UTF8);
            }
            catch { }
        }

        _currentLogBytes = 0;
    }

    public void Info(string message) => Log(message, "INFO");
    public void Warn(string message) => Log(message, "WARN");
    public void Error(string message) => Log(message, "ERROR");

    public string GetLogFilePath() => _logFilePath;

    public string GetAllLogsText()
    {
        lock (_lock)
        {
            try { _writer?.Flush(); } catch { }
            try
            {
                if (File.Exists(_logFilePath))
                {
                    using var fs = new FileStream(_logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var sr = new StreamReader(fs, Encoding.UTF8);
                    return sr.ReadToEnd();
                }
            }
            catch { }
            return string.Empty;
        }
    }

    public bool ExportLogs(string destinationPath)
    {
        try
        {
            var content = CazadorYTM.Core.Services.DiagnosticReportService.SanitizeText(GetAllLogsText());
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(destinationPath, content, Encoding.UTF8);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
