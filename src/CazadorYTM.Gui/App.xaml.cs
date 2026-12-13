namespace CazadorYTM.Gui;

using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using ModernWpf;
using CazadorYTM.Core;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.Services;

using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

public partial class App : Application
{
    static App()
    {
        TextBoxSpaceAccessibilityFix.Register();
    }

    private static Mutex? _singleInstanceMutex;
    private static int _showingUiErrorDialog;
    private const string MutexName = "Local\\CazadorYTM_SingleInstance_Mutex_2026";

    public static void ReleaseSingleInstanceMutex()
    {
        if (_singleInstanceMutex == null) return;
        try { _singleInstanceMutex.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex.Dispose(); } catch { }
        _singleInstanceMutex = null;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    protected override void OnStartup(StartupEventArgs e)
    {
        var isRestarted = e.Args.Any(a => a.Equals("--restarted", StringComparison.OrdinalIgnoreCase));
        var createdNew = false;
        var maxAttempts = isRestarted ? 25 : 1;

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
            if (createdNew) break;

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            if (attempt < maxAttempts - 1)
            {
                Thread.Sleep(200);
            }
        }

        if (!createdNew)
        {
            // Activate existing instance window
            try
            {
                var current = Process.GetCurrentProcess();
                var other = Process.GetProcessesByName(current.ProcessName)
                    .FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero);

                if (other != null)
                {
                    ShowWindow(other.MainWindowHandle, SW_RESTORE);
                    SetForegroundWindow(other.MainWindowHandle);
                }
            }
            catch { }

            Shutdown();
            return;
        }

        base.OnStartup(e);

        // Global unhandled exception handlers for rock-solid stability
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LogService.Instance.Error($"[CRÍTICO] Excepción no controlada en AppDomain: {ex}");
            }
        };

        DispatcherUnhandledException += (s, args) =>
        {
            if (args.Exception is OutOfMemoryException or StackOverflowException)
            {
                return;
            }

            try { LogService.Instance.Error($"[ERROR] Excepción no controlada en Dispatcher UI: {args.Exception}"); } catch { }
            args.Handled = true; // Prevent abrupt app crash
            if (Interlocked.CompareExchange(ref _showingUiErrorDialog, 1, 0) == 0)
            {
                try
                {
                    DialogService.Instance.ShowMessage(string.Format(LocalizationService.Instance["AppMsgUiError"], args.Exception.Message), LocalizationService.Instance["AppTitleUiError"], MessageBoxImage.Error);
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _showingUiErrorDialog, 0);
                }
            }
        };

        TaskScheduler.UnobservedTaskException += (s, args) =>
        {
            LogService.Instance.Error($"[ERROR] Excepción no observada en Tarea Asíncrona: {args.Exception}");
            args.SetObserved();
        };

        var config = new AppConfig();
        CookieService.RepairBomIfNeeded(config.Get("cookies_path", Helpers.GetDefaultCookiesPath()));
        var lang = config.Get("language", "es");
        LocalizationService.Instance.SetLanguage(lang);

        var theme = config.Get("theme", "Automático");
        if (theme.Equals("Oscuro", StringComparison.OrdinalIgnoreCase))
        {
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Dark;
        }
        else if (theme.Equals("Claro", StringComparison.OrdinalIgnoreCase))
        {
            ThemeManager.Current.ApplicationTheme = ApplicationTheme.Light;
        }
        else
        {
            ThemeManager.Current.ApplicationTheme = null; // Auto / System
        }

        // Clean up stale temporary binaries (.old, .download), transcode cache, temp cookies, and update folders in background
        Task.Run(() =>
        {
            BinaryManager.CleanOldBinaryBackups();
            AppUpdaterService.CleanStaleUpdateArtifacts();
            AudioTranscodeCache.PurgeStaleTempFiles();
            CookieService.PurgeStaleTempCookieFiles();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        static void RunSafe(Action step)
        {
            try { step(); } catch { }
        }

        RunSafe(() => ProcessTracker.KillAll(TimeSpan.FromSeconds(5)));
        RunSafe(() => NotificationService.Instance.Cleanup());
        RunSafe(() => AudioPlayerService.Instance.Stop());
        RunSafe(() => AudioPlayerService.Instance.CleanupAllTempCache());
        RunSafe(HistoryManager.FlushAll);
        RunSafe(ReleaseSingleInstanceMutex);

        base.OnExit(e);
    }
}