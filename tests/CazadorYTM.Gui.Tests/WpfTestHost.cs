namespace CazadorYTM.Gui.Tests;

using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CazadorYTM.Gui.Services;

internal static class WpfTestHost
{
    private static readonly object StartLock = new();
    private static Dispatcher? _dispatcher;
    private static HwndSource? _presentationSource;

    public static PresentationSource PresentationSource
    {
        get
        {
            EnsureStarted();
            return _presentationSource!;
        }
    }

    public static void Run(Action action)
    {
        EnsureStarted();
        _dispatcher!.Invoke(() =>
        {
            try
            {
                action();
            }
            finally
            {
                CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride =
                    () => System.Windows.Input.ModifierKeys.None;
            }
        });
    }

    private static void EnsureStarted()
    {
        if (_dispatcher is not null) return;

        lock (StartLock)
        {
            if (_dispatcher is not null) return;

            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                try
                {
                    RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                }
                catch { }

                var application = Application.Current as CazadorYTM.Gui.App;
                if (application is null)
                {
                    application = new CazadorYTM.Gui.App();
                    application.InitializeComponent();
                }

                DialogService.Instance.MessageHandler = (_, _, _) => { };
                DialogService.Instance.ConfirmationHandler = (_, _) => true;
                CazadorYTM.Gui.Accessibility.ListBoxNavigationHelper.ModifiersOverride = () => System.Windows.Input.ModifierKeys.None;
                _presentationSource = new HwndSource(0, 0, 0, 0, 0, "", IntPtr.Zero);

                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "WpfTestHost"
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    if (_dispatcher != null && !_dispatcher.HasShutdownStarted)
                    {
                        _dispatcher.Invoke(() => _presentationSource?.Dispose());
                        _dispatcher.InvokeShutdown();
                    }
                }
                catch { }
            };
        }
    }
}
