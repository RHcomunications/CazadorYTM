namespace CazadorYTM.Gui.ViewModels;

using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Services;

public partial class LogsViewModel : ObservableObject, IDisposable
{
    private const int MaxLogEntries = 500;
    private readonly DispatcherTimer _updateTimer;
    private readonly Action<string, string> _logHandler;
    private bool _isDirty = false;
    private bool _isDisplayPaused = false;
    private bool _disposed = false;

    public bool IsDisplayPaused
    {
        get => _isDisplayPaused;
        set
        {
            _isDisplayPaused = value;
            if (!value && _isDirty)
            {
                _isDirty = false;
                UpdateFilteredText();
            }
        }
    }

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    private string _selectedFilter = string.Empty;

    public ObservableCollection<string> FilterOptions { get; } = new();
    public ObservableCollection<string> Entries { get; } = new();

    public LogsViewModel()
    {
        PopulateFilterOptions();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        _updateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _updateTimer.Tick += (s, e) =>
        {
            if (_isDirty && !_isDisplayPaused)
            {
                _isDirty = false;
                UpdateFilteredText();
            }
        };
        _updateTimer.Start();

        _logHandler = (msg, lvl) =>
        {
            if (_disposed) return;
            var line = $"[{DateTime.Now:HH:mm:ss}] [{lvl.ToUpperInvariant()}] {msg}";
            
            Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                if (Entries.Count >= MaxLogEntries)
                {
                    Entries.RemoveAt(0);
                }
                Entries.Add(line);
                _isDirty = true;
            });
        };

        LogService.Instance.OnLogReceived += _logHandler;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LogService.Instance.OnLogReceived -= _logHandler;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        _updateTimer.Stop();
    }

    private void OnLanguageChanged()
    {
        var currentIndex = FilterOptions.IndexOf(SelectedFilter);
        PopulateFilterOptions();
        if (currentIndex >= 0 && currentIndex < FilterOptions.Count)
        {
            SelectedFilter = FilterOptions[currentIndex];
        }
        else
        {
            SelectedFilter = FilterOptions.FirstOrDefault() ?? string.Empty;
        }
    }

    private void PopulateFilterOptions()
    {
        FilterOptions.Clear();
        FilterOptions.Add(LocalizationService.Instance["LogFilterAll"]);
        FilterOptions.Add("INFO");
        FilterOptions.Add("WARN");
        FilterOptions.Add("ERROR");
        if (string.IsNullOrEmpty(SelectedFilter) || !FilterOptions.Contains(SelectedFilter))
        {
            SelectedFilter = FilterOptions[0];
        }
    }

    partial void OnSelectedFilterChanged(string value)
    {
        UpdateFilteredText();
    }

    private void UpdateFilteredText()
    {
        if (Entries.Count == 0)
        {
            LogText = string.Empty;
            return;
        }

        var allOption = FilterOptions.Count > 0 ? FilterOptions[0] : "Todos";
        if (SelectedFilter == allOption || SelectedFilter == "Todos" || SelectedFilter == "All")
        {
            LogText = string.Join(Environment.NewLine, Entries);
        }
        else
        {
            var levelTag = $"] [{SelectedFilter}] ";
            var filtered = Entries.Where(e => e.Contains(levelTag, StringComparison.OrdinalIgnoreCase));
            LogText = string.Join(Environment.NewLine, filtered);
        }
    }

    [RelayCommand]
    private void ClearLogs()
    {
        Entries.Clear();
        LogText = string.Empty;
        _isDirty = false;
    }

    [RelayCommand]
    private void CopyLogs()
    {
        if (!string.IsNullOrEmpty(LogText))
        {
            try
            {
                Clipboard.SetText(LogText);
                DialogService.Instance.ShowMessage(LocalizationService.Instance["LogsMsgCopied"], LocalizationService.Instance["TitleCopied"]);
            }
            catch (Exception ex)
            {
                LogService.Instance.Warn($"No se pudo copiar al portapapeles: {ex.Message}");
                DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["CookiesClipboardError"], ex.Message), LocalizationService.Instance["TitleError"], MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private void ExportLogs()
    {
        if (string.IsNullOrEmpty(LogText))
        {
            DialogService.Instance.ShowMessage(LocalizationService.Instance["LogsMsgNothingToExport"], LocalizationService.Instance["TitleWarning"]);
            return;
        }

        var path = DialogService.Instance.SaveFile($"cazador_logs_{DateTime.Now:yyyyMMdd_HHmmss}.txt", LocalizationService.Instance["FilterTextFiles"]);
        if (!string.IsNullOrEmpty(path))
        {
            try
            {
                var sanitized = DiagnosticReportService.SanitizeText(LogText);
                File.WriteAllText(path, sanitized, Encoding.UTF8);
                DialogService.Instance.ShowMessage(LocalizationService.Instance["LogsMsgExportDone"], LocalizationService.Instance["TitleSuccess"]);
            }
            catch (Exception ex)
            {
                DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["CommonMsgExportFailed"], ex.Message), LocalizationService.Instance["TitleError"], MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private async Task ExportDiagnosticsAsync()
    {
        var loc = LocalizationService.Instance;
        var path = DialogService.Instance.SaveFile(
            $"cazador_diagnostico_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
            loc["FilterTextFiles"]);

        if (string.IsNullOrEmpty(path)) return;

        try
        {
            var persistedLogs = LogService.Instance.GetAllLogsText();
            var combinedLogs = !string.IsNullOrWhiteSpace(persistedLogs) ? persistedLogs : LogText;
            var config = new AppConfig();
            var baseDir = Helpers.GetBaseDir();

            var report = await Task.Run(() =>
                DiagnosticReportService.BuildReport(config, baseDir, combinedLogs, maxLogLines: 250));

            await File.WriteAllTextAsync(path, report, Encoding.UTF8);
            DialogService.Instance.ShowMessage(
                loc["LogsMsgDiagnosticsExportDone"],
                loc["TitleSuccess"],
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            DialogService.Instance.ShowMessage(
                string.Format(loc["CommonMsgExportFailed"], ex.Message),
                loc["TitleError"],
                MessageBoxImage.Error);
        }
    }
}
