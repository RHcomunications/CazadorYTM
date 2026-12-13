namespace CazadorYTM.Gui.Views;

using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.ViewModels;

public partial class MainWindow : Window
{
    private IInputElement? _previousFocus;
    private IInputElement? _pendingMenuFocusRestore;
    private bool _altKeyDown;
    private bool _otherKeyPressedWhileAlt;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();

        Services.Win11ThemeHelper.ApplyWin11Backdrop(this);

        AccessibilityAnnouncer.AnnouncementRequested += OnAnnouncementRequested;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        PreviewKeyUp += MainWindow_PreviewKeyUp;
        MainMenu.LostFocus += MainMenu_LostFocus;
        MainMenu.PreviewKeyDown += MainMenu_PreviewKeyDown;
        MainMenu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, _) => HideMenuOnCommand()));
        Activated += (_, _) =>
        {
            if (_pendingMenuFocusRestore != null)
            {
                Dispatcher.InvokeAsync(TryRestorePendingMenuFocus, DispatcherPriority.Input);
            }
        };
        Deactivated += (_, _) =>
        {
            _altKeyDown = false;
            _otherKeyPressedWhileAlt = false;
        };
        Closing += MainWindow_Closing;
        Closed += (s, e) =>
        {
            AccessibilityAnnouncer.AnnouncementRequested -= OnAnnouncementRequested;
            (DataContext as IDisposable)?.Dispose();
        };

        Loaded += (s, e) =>
        {
            Dispatcher.InvokeAsync(FocusSelectedTab, DispatcherPriority.Input);
        };
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.DownloadVM.IsBusy)
        {
            var loc = LocalizationService.Instance;
            var confirm = Services.DialogService.Instance.ShowConfirmation(
                loc["MainMsgConfirmExitDownloading"],
                loc["MainTitleConfirmExit"]);
            if (!confirm)
            {
                e.Cancel = true;
            }
        }
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);

        // Immediate close on Alt+F4
        if (e.SystemKey == Key.F4 || (e.Key == Key.F4 && (modifiers & ModifierKeys.Alt) != 0))
        {
            _otherKeyPressedWhileAlt = true;
            e.Handled = true;
            Close();
            return;
        }

        // Ctrl+Tab / Ctrl+Shift+Tab switches open tabs circularly from anywhere in MainWindow
        if (e.Key == Key.Tab &&
            (modifiers & ModifierKeys.Control) != 0 &&
            (modifiers & ModifierKeys.Alt) == 0 &&
            MainMenu.Visibility == Visibility.Collapsed)
        {
            _suppressNextSelectionFocus = true;
            try
            {
                Accessibility.ListBoxNavigationHelper.CycleTabControl(MainTabs, backwards: (modifiers & ModifierKeys.Shift) != 0);
            }
            finally
            {
                _suppressNextSelectionFocus = false;
            }
            e.Handled = true;
            return;
        }

        // Ctrl+O in Player tab opens local audio even when focus is on the TabItem header
        if (e.Key == Key.O &&
            modifiers == ModifierKeys.Control &&
            DataContext is MainViewModel activeVm &&
            activeVm.SelectedTab?.TabType == MainTabType.Player)
        {
            activeVm.PlayerVM.OpenFileCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // F10 immediately toggles main menu
        if ((e.Key == Key.F10 || e.SystemKey == Key.F10) &&
            (modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == 0)
        {
            _otherKeyPressedWhileAlt = true;
            ToggleMenu();
            e.Handled = true;
            return;
        }

        // F6 (or Esc inside tab content when menu/dropdowns are closed) returns focus to the active tab header
        if (e.Key == Key.F6 && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) == 0)
        {
            e.Handled = true;
            if (MainMenu.Visibility == Visibility.Visible)
            {
                _previousFocus = null;
                MainMenu.Visibility = Visibility.Collapsed;
            }
            FocusSelectedTab();
            return;
        }

        if (e.Key == Key.Escape &&
            MainMenu.Visibility == Visibility.Collapsed &&
            Keyboard.FocusedElement is not TabItem &&
            !IsInsideOpenComboBox(Keyboard.FocusedElement as DependencyObject))
        {
            e.Handled = true;
            FocusSelectedTab();
            return;
        }

        // Track bare Alt key press
        if (e.SystemKey == Key.LeftAlt || e.SystemKey == Key.RightAlt)
        {
            _altKeyDown = true;
            _otherKeyPressedWhileAlt = false;
        }
        else if (_altKeyDown)
        {
            _otherKeyPressedWhileAlt = true;
        }
    }

    private void MainWindow_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        // Toggle menu only when standalone Alt key is released without combination
        if (e.SystemKey == Key.LeftAlt || e.SystemKey == Key.RightAlt)
        {
            if (_altKeyDown && !_otherKeyPressedWhileAlt)
            {
                ToggleMenu();
                e.Handled = true;
            }
            _altKeyDown = false;
            _otherKeyPressedWhileAlt = false;
        }
    }

    private void ToggleMenu()
    {
        if (MainMenu.Visibility == Visibility.Collapsed)
        {
            _previousFocus = Keyboard.FocusedElement;
            MainMenu.Visibility = Visibility.Visible;
            
            Dispatcher.InvokeAsync(() =>
            {
                MenuArchivo.Focus();
            }, DispatcherPriority.Input);
        }
        else
        {
            HideMenu();
        }
    }

    private void MainMenu_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideMenu();
            e.Handled = true;
        }
    }

    private void MainMenu_LostFocus(object sender, RoutedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!MainMenu.IsKeyboardFocusWithin)
            {
                HideMenu(restoreFocus: false);
            }
        }, DispatcherPriority.Background);
    }

    private void HideMenuOnCommand()
    {
        MainMenu.Visibility = Visibility.Collapsed;
        var prev = _previousFocus;
        _previousFocus = null;
        if (prev != null)
        {
            _pendingMenuFocusRestore = prev;
            Dispatcher.InvokeAsync(TryRestorePendingMenuFocus, DispatcherPriority.Background);
        }
    }

    public bool TryRestorePendingMenuFocus()
    {
        if (!IsActive || _pendingMenuFocusRestore == null)
        {
            return false;
        }

        var prev = _pendingMenuFocusRestore;
        _pendingMenuFocusRestore = null;

        if (Keyboard.FocusedElement != null &&
            !ReferenceEquals(Keyboard.FocusedElement, this) &&
            Keyboard.FocusedElement is not MenuItem)
        {
            return false;
        }

        if (prev is UIElement ui && (!ui.IsVisible || !ui.IsEnabled || !ui.Focusable))
        {
            FocusSelectedTab();
            return true;
        }

        if (!prev.Focus())
        {
            FocusSelectedTab();
        }
        return true;
    }

    private void HideMenu(bool restoreFocus = true)
    {
        MainMenu.Visibility = Visibility.Collapsed;
        var prev = _previousFocus;
        _previousFocus = null;
        if (!restoreFocus)
        {
            return;
        }

        if (prev is UIElement ui && (!ui.IsVisible || !ui.IsEnabled || !ui.Focusable))
        {
            FocusSelectedTab();
            return;
        }

        if (prev == null || !prev.Focus())
        {
            FocusSelectedTab();
        }
    }

    public static bool ShouldHandleTabSelectionChanged(bool isLoaded, object? originalSource, object mainTabs) =>
        isLoaded && ReferenceEquals(originalSource, mainTabs);

    private bool _suppressNextSelectionFocus;

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressNextSelectionFocus || !ShouldHandleTabSelectionChanged(IsLoaded, e.OriginalSource, MainTabs))
        {
            return;
        }

        Dispatcher.InvokeAsync(FocusSelectedTab, DispatcherPriority.Loaded);
    }

    private void MainTabs_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Return or Key.Enter)
        {
            if (Keyboard.FocusedElement is TabItem)
            {
                e.Handled = true;
                FocusActiveTabContent();
            }
        }
    }

    private void FocusActiveTabContent()
    {
        if (MainTabs.SelectedItem is not MainTabItem) return;

        Dispatcher.InvokeAsync(() =>
        {
            var contentPresenter = MainTabs.Template?.FindName("PART_SelectedContentHost", MainTabs) as ContentPresenter;
            if (contentPresenter == null) return;

            var historyView = FindVisualChild<HistoryView>(contentPresenter);
            if (historyView != null)
            {
                historyView.FocusListAndItem(null);
                return;
            }

            var radarView = FindVisualChild<RadarView>(contentPresenter);
            if (radarView != null)
            {
                radarView.FocusListAndItem(null);
                return;
            }

            var downloadView = FindVisualChild<DownloadView>(contentPresenter);
            if (downloadView != null)
            {
                var input = downloadView.FindName("TxtInput") as UIElement;
                input?.Focus();
                return;
            }

            var playerView = FindVisualChild<PlayerView>(contentPresenter);
            if (playerView != null)
            {
                playerView.FocusDefaultControl();
                return;
            }
        }, DispatcherPriority.Input);
    }

    private static bool IsInsideOpenComboBox(DependencyObject? element)
    {
        if (element is ComboBoxItem)
        {
            return true;
        }

        while (element != null)
        {
            if (element is ComboBox combo && combo.IsDropDownOpen)
            {
                return true;
            }
            element = System.Windows.Media.VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typedChild)
            {
                return typedChild;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant != null)
            {
                return descendant;
            }
        }
        return null;
    }

    private void FocusSelectedTab()
    {
        if (!IsLoaded || MainTabs.SelectedItem is not MainTabItem tab)
        {
            return;
        }

        if (MainTabs.ItemContainerGenerator.ContainerFromItem(tab) is not TabItem item)
        {
            AnnounceSelectedTab(tab);
            return;
        }

        var focused = item.Focus();
        var peer = UIElementAutomationPeer.FromElement(item)
                   ?? UIElementAutomationPeer.CreatePeerForElement(item);
        peer?.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);

        if (!focused)
        {
            AnnounceSelectedTab(tab);
        }
    }

    private void AnnounceSelectedTab(MainTabItem tab)
    {
        var index = MainTabs.Items.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        var text = LocalizationService.Instance["TabAnnouncement"]
            .Replace("{0}", tab.Header)
            .Replace("{1}", (index + 1).ToString())
            .Replace("{2}", MainTabs.Items.Count.ToString());

        AccessibilityAnnouncer.Announce(text);
    }

    private void OnAnnouncementRequested(string message)
    {
        AppLiveAnnouncer.Text = message;
        LiveRegion.Raise(AppLiveAnnouncer);
    }

    private void MainWindow_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void MainWindow_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm) return;

        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files == null || files.Length == 0) return;

                var txtFile = System.Linq.Enumerable.FirstOrDefault(files, f =>
                    f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase));

                if (txtFile != null)
                {
                    mainVm.NavigateToTabCommand.Execute("0");
                    await mainVm.DownloadVM.LoadListFileFromPath(txtFile);
                    return;
                }

                var audioFiles = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(files, f =>
                    f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".opus", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".webm", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)));

                if (audioFiles.Count > 0)
                {
                    mainVm.NavigateToTabCommand.Execute("2");
                    mainVm.PlayerVM.SetQueue(audioFiles, 0);
                    return;
                }
            }
            else if (e.Data.GetDataPresent(DataFormats.Text))
            {
                var text = (string)e.Data.GetData(DataFormats.Text);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    mainVm.NavigateToTabCommand.Execute("0");
                    mainVm.DownloadVM.InputText = text.Trim();
                }
            }
        }
        catch { }
    }

    private void ExitApp(object sender, RoutedEventArgs e)
    {
        Close();
    }
}