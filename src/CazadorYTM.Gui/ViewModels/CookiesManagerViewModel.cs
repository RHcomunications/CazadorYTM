namespace CazadorYTM.Gui.ViewModels;

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Services;

public partial class CookiesManagerViewModel : ObservableObject
{
    private readonly AppConfig _config;
    private readonly SessionHealthService _sessionHealth;
    private long _checkSequence;

    public event Action? RequestClose;

    public ObservableCollection<string> Browsers { get; } = new()
    {
        "Chrome", "Firefox", "Edge", "Brave", "Opera", "Vivaldi", "Chromium"
    };

    [ObservableProperty]
    private string _selectedBrowser = "Chrome";

    [ObservableProperty]
    private bool _saveAsJson = false;

    [ObservableProperty]
    private bool _isExtracting = false;

    [ObservableProperty]
    private bool _isCheckingSession = false;

    [ObservableProperty]
    private string _connectedAccountName = string.Empty;

    [ObservableProperty]
    private string _autoExtractStatus = string.Empty;

    [ObservableProperty]
    private string _manualCookiesText = string.Empty;

    [ObservableProperty]
    private string _manualStatus = string.Empty;

    [ObservableProperty]
    private string _currentCookiesPath = string.Empty;

    [ObservableProperty]
    private string _statusSummary = string.Empty;

    [ObservableProperty]
    private bool _hasActiveCookies = false;

    public CookiesManagerViewModel()
        : this(null, null)
    {
    }

    public CookiesManagerViewModel(AppConfig? config, SessionHealthService? sessionHealth = null)
    {
        _config = config ?? new AppConfig();
        _sessionHealth = sessionHealth ?? SessionHealthService.Instance;
        var loc = LocalizationService.Instance;
        _autoExtractStatus = loc["CookiesAutoExtractPrompt"];
        _manualStatus = loc["CookiesManualPrompt"];
        _statusSummary = loc["CookiesCheckingStatus"];

        var savedBrowser = _config.Get("cookies_browser", "Chrome");
        if (Browsers.Contains(savedBrowser))
        {
            _selectedBrowser = savedBrowser;
        }

        RefreshStatus();
    }

    public void RefreshStatus()
    {
        CurrentCookiesPath = _config.Get("cookies_path", Helpers.GetDefaultCookiesPath());
        var status = CookieService.GetCookiesStatus(CurrentCookiesPath);
        HasActiveCookies = status.Exists;

        var localResult = _sessionHealth.CheckLocal(CurrentCookiesPath);
        var cachedResult = status.Exists && localResult.Status == SessionHealthStatus.ConnectedOffline
            ? _sessionHealth.GetCachedResult(CurrentCookiesPath)
            : null;
        ApplySessionStatus(status, cachedResult ?? localResult);

        if (status.Exists && localResult.Status == SessionHealthStatus.ConnectedOffline && cachedResult == null)
        {
            _ = CheckSessionAsync(forceRefresh: false, showCheckingPlaceholder: false);
        }
    }

    [RelayCommand]
    public Task CheckSession() => CheckSessionAsync(forceRefresh: true, showCheckingPlaceholder: true);

    public async Task CheckSessionAsync(bool forceRefresh = true, bool showCheckingPlaceholder = true)
    {
        var seq = ++_checkSequence;
        var loc = LocalizationService.Instance;
        CurrentCookiesPath = _config.Get("cookies_path", Helpers.GetDefaultCookiesPath());
        var status = CookieService.GetCookiesStatus(CurrentCookiesPath);
        HasActiveCookies = status.Exists;

        IsCheckingSession = true;
        if (showCheckingPlaceholder)
        {
            // Garantiza un cambio de texto para que LiveRegion reanuncie al finalizar aunque el resultado no cambie.
            StatusSummary = loc["CookiesCheckingStatus"];
        }

        try
        {
            var result = await _sessionHealth.CheckAsync(CurrentCookiesPath, forceRefresh: forceRefresh);
            if (seq != _checkSequence)
            {
                return;
            }

            ApplySessionStatus(status, result);
        }
        catch (Exception ex)
        {
            LogService.Instance.Warn($"Error al comprobar la sesión de YouTube Music: {ex.Message}");
        }
        finally
        {
            if (seq == _checkSequence)
            {
                IsCheckingSession = false;
            }
        }
    }

    private void ApplySessionStatus(CookiesStatusInfo status, SessionHealthResult health)
    {
        var loc = LocalizationService.Instance;
        var browser = _config.Get("cookies_browser", "Ninguno");
        ConnectedAccountName = health.AccountName ?? string.Empty;

        var healthText = SessionHealthTextFormatter.Format(health, browser);
        if (status.Exists)
        {
            StatusSummary = string.Format(
                loc["CookiesStatusSummary"],
                Path.GetFileName(CurrentCookiesPath),
                status.FormattedSize,
                status.EstimatedCookieCount,
                healthText);
        }
        else
        {
            StatusSummary = healthText;
        }
    }

    private string ResolveTargetCookiesPath()
    {
        var configured = _config.Get("cookies_path", string.Empty);
        return string.IsNullOrWhiteSpace(configured) ? Helpers.GetDefaultCookiesPath() : configured;
    }

    [RelayCommand]
    public async Task ExtractFromBrowser()
    {
        var loc = LocalizationService.Instance;
        IsExtracting = true;
        AutoExtractStatus = string.Format(loc["CookiesExtracting"], SelectedBrowser);

        try
        {
            var targetPath = ResolveTargetCookiesPath();
            var result = await CookieService.ExtractCookiesFromBrowserAsync(
                SelectedBrowser,
                targetPath,
                SaveAsJson,
                msg => LogService.Instance.Info(msg));

            AutoExtractStatus = result.Message;

            if (result.Success)
            {
                _config.Set("cookies_browser", SelectedBrowser);
                _config.Set("cookies_path", targetPath);
                _config.Save();
                _sessionHealth.Invalidate();
                RefreshStatus();
                NotificationService.Instance.Notify(loc["CookiesWindowTitle"], loc["CookiesExtractSuccess"], NotificationType.Success, announceToScreenReader: false);
            }
            else
            {
                NotificationService.Instance.Notify(loc["CookiesWindowTitle"], loc["CookiesExtractFailed"], NotificationType.Warning, announceToScreenReader: false);
            }
        }
        catch (Exception ex)
        {
            AutoExtractStatus = $"Error: {ex.Message}";
        }
        finally
        {
            IsExtracting = false;
        }
    }

    [RelayCommand]
    public void OpenRobotsUrl()
    {
        var loc = LocalizationService.Instance;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://www.youtube.com/robots.txt",
                UseShellExecute = true
            });
            ManualStatus = loc["CookiesOpeningRobots"];
        }
        catch (Exception ex)
        {
            ManualStatus = string.Format(loc["CookiesOpenBrowserError"], ex.Message);
        }
    }

    [RelayCommand]
    public void OpenCookiesExtensionChrome()
    {
        OpenExternalUrl(Constants.CookiesExtensionChromeUrl);
    }

    [RelayCommand]
    public void OpenCookiesExtensionFirefox()
    {
        OpenExternalUrl(Constants.CookiesExtensionFirefoxUrl);
    }

    private static void OpenExternalUrl(string url)
    {
        var loc = LocalizationService.Instance;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            NotificationService.Instance.NotifyError(loc["CookiesWindowTitle"], string.Format(loc["CookiesOpenBrowserError"], ex.Message));
        }
    }

    [RelayCommand]
    public void PasteClipboard()
    {
        var loc = LocalizationService.Instance;
        try
        {
            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                ManualCookiesText = text;
                ManualStatus = string.Format(loc["CookiesClipboardPasted"], text.Length);
            }
            else
            {
                ManualStatus = loc["CookiesClipboardEmpty"];
            }
        }
        catch (Exception ex)
        {
            ManualStatus = string.Format(loc["CookiesClipboardError"], ex.Message);
        }
    }

    [RelayCommand]
    public void ClearManualText()
    {
        var loc = LocalizationService.Instance;
        ManualCookiesText = string.Empty;
        ManualStatus = loc["CookiesTextCleared"];
    }

    [RelayCommand]
    public async Task SaveManualCookies()
    {
        var loc = LocalizationService.Instance;
        if (string.IsNullOrWhiteSpace(ManualCookiesText))
        {
            ManualStatus = loc["CookiesPasteRequired"];
            return;
        }

        ManualStatus = loc["CookiesValidating"];
        var targetPath = ResolveTargetCookiesPath();

        try
        {
            var result = await CookieService.SaveCookiesFromTextAsync(
                ManualCookiesText,
                targetPath,
                SaveAsJson);

            ManualStatus = result.Message;

            if (result.Success)
            {
                ManualCookiesText = string.Empty;
                _config.Set("cookies_path", targetPath);
                _config.Save();
                _sessionHealth.Invalidate();
                RefreshStatus();
                NotificationService.Instance.Notify(loc["CookiesWindowTitle"], loc["CookiesSavedSuccess"], NotificationType.Success, announceToScreenReader: false);
            }
            else
            {
                NotificationService.Instance.NotifyError(loc["CookiesWindowTitle"], result.Message, announceToScreenReader: false);
            }
        }
        catch (Exception ex)
        {
            ManualStatus = ex.Message;
            NotificationService.Instance.NotifyError(loc["CookiesWindowTitle"], ex.Message, announceToScreenReader: false);
        }
    }

    [RelayCommand]
    public async Task ExportCookies()
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(CurrentCookiesPath))
        {
            NotificationService.Instance.NotifyWarning(loc["CookiesExportGroup"], loc["CookiesNoneToExport"]);
            return;
        }

        var selectedPath = DialogService.Instance.SaveFile(
            "cazador_cookies.txt",
            "Archivo Netscape (*.txt)|*.txt|Archivo JSON (*.json)|*.json|Todos los archivos (*.*)|*.*",
            "Exportar archivo de cookies de Cazador YTM");

        if (!string.IsNullOrEmpty(selectedPath))
        {
            var asJson = selectedPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            var result = await CookieService.ExportCookiesAsync(CurrentCookiesPath, selectedPath, asJson);

            if (result.Success)
            {
                NotificationService.Instance.Notify(loc["CookiesExportGroup"], loc["CookiesExportSuccess"], NotificationType.Success);
            }
            else
            {
                NotificationService.Instance.NotifyError(loc["CookiesExportGroup"], result.Message);
            }
        }
    }

    [RelayCommand]
    public async Task ImportCookies()
    {
        var loc = LocalizationService.Instance;
        var selectedPath = DialogService.Instance.SelectFile(
            "Archivos de Cookies (*.txt;*.json)|*.txt;*.json|Todos los archivos (*.*)|*.*",
            title: "Importar archivo de cookies existente");

        if (!string.IsNullOrEmpty(selectedPath))
        {
            var targetPath = ResolveTargetCookiesPath();
            var result = await CookieService.ImportCookiesAsync(selectedPath, targetPath);

            if (result.Success)
            {
                _config.Set("cookies_path", targetPath);
                _config.Save();
                _sessionHealth.Invalidate();
                RefreshStatus();
                NotificationService.Instance.Notify(loc["CookiesImportGroup"], result.Message, NotificationType.Success);
            }
            else
            {
                NotificationService.Instance.NotifyError(loc["CookiesImportGroup"], result.Message);
            }
        }
    }

    [RelayCommand]
    public void OpenCookiesFolder()
    {
        try
        {
            var dir = !string.IsNullOrWhiteSpace(CurrentCookiesPath)
                ? Path.GetDirectoryName(CurrentCookiesPath)
                : null;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                dir = Helpers.GetAppDataDir();
            }
            if (Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Error($"No se pudo abrir la carpeta de cookies: {ex.Message}");
        }
    }

    [RelayCommand]
    public void DeleteCookies()
    {
        if (!File.Exists(CurrentCookiesPath)) return;
        var loc = LocalizationService.Instance;

        var confirmed = DialogService.Instance.ShowConfirmation(
            loc["CookiesDeleteConfirmMsg"],
            loc["CookiesDeleteConfirmTitle"]);

        if (confirmed)
        {
            try
            {
                File.Delete(CurrentCookiesPath);
                var jsonPath = Path.ChangeExtension(CurrentCookiesPath, ".json");
                if (File.Exists(jsonPath)) File.Delete(jsonPath);

                _config.Set("cookies_browser", "Ninguno");
                _config.Save();
                _sessionHealth.Invalidate();
                RefreshStatus();
                NotificationService.Instance.Notify(loc["CookiesWindowTitle"], loc["CookiesDeleteSuccess"], NotificationType.Info);
            }
            catch (Exception ex)
            {
                NotificationService.Instance.NotifyError(loc["TitleError"], string.Format(loc["CookiesDeleteError"], ex.Message));
            }
        }
    }

    [RelayCommand]
    public void ExportLogs() => AppActionsHelper.ExportLogs("cazador_registro_cookies");

    [RelayCommand]
    public void ContactSupport() => AppActionsHelper.ContactSupport();

    [RelayCommand]
    public void Close()
    {
        RequestClose?.Invoke();
    }
}
