namespace CazadorYTM.Gui.Views;

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CazadorYTM.Gui.ViewModels;

public partial class CookiesManagerWindow : Window
{
    private Button? _lastActionButton;

    public CookiesManagerWindow()
    {
        InitializeComponent();
        Services.Win11ThemeHelper.ApplyWin11Backdrop(this, isDialog: true);
        var vm = new CookiesManagerViewModel();
        vm.RequestClose += () => Close();
        vm.PropertyChanged += OnViewModelPropertyChanged;
        DataContext = vm;

        Closed += (_, _) => vm.PropertyChanged -= OnViewModelPropertyChanged;
        CookiesTabs.PreviewKeyDown += CookiesTabs_PreviewKeyDown;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, args) =>
        {
            if (args.NewFocus is Button btn)
            {
                _lastActionButton = btn;
            }
        }));

        Loaded += (s, e) => Dispatcher.InvokeAsync(() =>
        {
            if (CookiesTabs.SelectedItem is TabItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(CookiesManagerViewModel.IsCheckingSession)
            or nameof(CookiesManagerViewModel.IsExtracting)
            or nameof(CookiesManagerViewModel.HasActiveCookies)))
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            if (Keyboard.FocusedElement != null && !ReferenceEquals(Keyboard.FocusedElement, this))
            {
                return;
            }

            if (_lastActionButton != null && _lastActionButton.IsVisible && _lastActionButton.IsEnabled)
            {
                _lastActionButton.Focus();
            }
            else if (CookiesTabs.SelectedItem is TabItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);
        if (e.Key == Key.Tab && (modifiers & ModifierKeys.Control) != 0 && (modifiers & ModifierKeys.Alt) == 0)
        {
            if (Accessibility.ListBoxNavigationHelper.CycleTabControl(CookiesTabs, backwards: (modifiers & ModifierKeys.Shift) != 0))
            {
                e.Handled = true;
            }
        }
    }

    private void CookiesTabs_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.Down || e.Key == Key.Enter) && Keyboard.FocusedElement is TabItem)
        {
            e.Handled = true;
            if (CookiesTabs.SelectedContent is UIElement content)
            {
                content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }
    }
}
