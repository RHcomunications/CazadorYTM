namespace CazadorYTM.Gui.Views;

using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.Accessibility;
using CazadorYTM.Gui.ViewModels;

public partial class RadarView : UserControl
{
    private RadarViewModel? _subscribedVm;

    public RadarView()
    {
        InitializeComponent();
        DataContextChanged += RadarView_DataContextChanged;
        Loaded += RadarView_Loaded;
        Unloaded += RadarView_Unloaded;
        ListRadar.IsVisibleChanged += ListRadar_IsVisibleChanged;
    }

    private void ListRadar_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && IsLoaded)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded) return;
                if (Keyboard.FocusedElement == null || ListRadar.IsKeyboardFocusWithin)
                {
                    FocusVisibleFallbackControl();
                }
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void RadarView_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is RadarViewModel vm)
        {
            Subscribe(vm);
        }
    }

    private void RadarView_Unloaded(object sender, RoutedEventArgs e)
    {
        Unsubscribe();
    }

    private void RadarView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        Unsubscribe();
        if (IsLoaded && e.NewValue is RadarViewModel newVm)
        {
            Subscribe(newVm);
        }
    }

    private void Subscribe(RadarViewModel vm)
    {
        if (ReferenceEquals(_subscribedVm, vm)) return;
        Unsubscribe();
        _subscribedVm = vm;
        vm.RequestOpenCookiesManager += OpenCookiesDialog;
        vm.RequestFocusItem += OnRequestFocusItem;
    }

    private void Unsubscribe()
    {
        if (_subscribedVm == null) return;
        _subscribedVm.RequestOpenCookiesManager -= OpenCookiesDialog;
        _subscribedVm.RequestFocusItem -= OnRequestFocusItem;
        _subscribedVm = null;
    }

    private void OnRequestFocusItem(RadarItem? item)
    {
        if (TxtRadarFilter.IsKeyboardFocusWithin)
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (TxtRadarFilter.IsKeyboardFocusWithin) return;
            if (Keyboard.FocusedElement is MenuItem || Keyboard.FocusedElement is Menu)
            {
                return;
            }

            FocusListAndItem(item);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public void FocusListAndItem(RadarItem? item = null) =>
        ListBoxNavigationHelper.FocusListAndItem(ListRadar, item, () => FocusVisibleFallbackControl());

    public UIElement? FocusVisibleFallbackControl()
    {
        FrameworkElement[] candidates =
        {
            BtnRadarUpdateCookies,
            BtnRadarConnect,
            BtnRadarRetryError,
            BtnRadarRefreshEmpty,
            TxtRadarFilter
        };

        foreach (var candidate in candidates)
        {
            if (candidate.IsEnabled && candidate.Focusable && IsEffectivelyVisible(candidate))
            {
                candidate.Focus();
                Keyboard.Focus(candidate);
                return candidate;
            }
        }

        return null;
    }

    private bool IsEffectivelyVisible(FrameworkElement element)
    {
        if (IsLoaded)
        {
            return element.IsVisible;
        }

        DependencyObject? current = element;
        while (current != null && !ReferenceEquals(current, this))
        {
            if (current is UIElement ui && ui.Visibility != Visibility.Visible)
            {
                return false;
            }
            current = System.Windows.Media.VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        return Visibility == Visibility.Visible;
    }

    private void OpenCookiesDialog()
    {
        var win = new CookiesManagerWindow
        {
            Owner = Window.GetWindow(this)
        };
        win.ShowDialog();
    }

    private void TxtRadarFilter_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Enter)
        {
            e.Handled = true;
            FocusListAndItem(null);
        }
    }

    private void Category_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (sender is RadioButton rb)
            {
                rb.IsChecked = true;
                e.Handled = true;
                FocusListAndItem(null);
            }
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            FocusListAndItem(null);
        }
    }

    private void RadarContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is ContextMenu menu)
        {
            ListBoxNavigationHelper.FocusFirstEnabledMenuItem(menu);
        }
    }

    private void RadarContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsLoaded) return;
            var focused = Keyboard.FocusedElement;
            if (focused == null || focused is MenuItem || focused is ContextMenu || focused is Window || ReferenceEquals(focused, ListRadar))
            {
                FocusListAndItem(null);
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ListRadar_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(ListRadar, source) is not ListBoxItem)
        {
            return;
        }

        if (DataContext is not RadarViewModel vm || vm.SelectedItem == null) return;

        if (vm.SelectedItem.IsPlaylist)
        {
            if (vm.OpenPlaylistCommand.CanExecute(vm.SelectedItem))
            {
                vm.OpenPlaylistCommand.Execute(vm.SelectedItem);
            }
        }
        else if (vm.PlayItemCommand.CanExecute(vm.SelectedItem))
        {
            vm.PlayItemCommand.Execute(vm.SelectedItem);
        }
    }

    private void ListRadar_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is RadarViewModel vm && ListRadar.SelectedItem is RadarItem item && !ReferenceEquals(vm.SelectedItem, item))
        {
            vm.SelectedItem = item;
        }

        ListBoxNavigationHelper.SyncSelectionFocus(ListRadar);
    }

    private void ListRadar_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not RadarViewModel vm) return;

        if (ListBoxNavigationHelper.HandleUpDownKey(ListRadar, e)) return;

        var modifiers = ListBoxNavigationHelper.GetEffectiveModifiers(e);
        var hasNavigationModifier =
            (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)) != 0;

        if (!hasNavigationModifier && e.Key == Key.Right)
        {
            // Flecha Derecha en lista: abre y carga el contenido de la lista.
            // Fuera de una lista, se consume para evitar que el foco salga de la lista.
            e.Handled = true;
            if (vm.SelectedItem?.IsPlaylist == true)
            {
                vm.OpenPlaylistCommand.Execute(vm.SelectedItem);
            }
            return;
        }

        if (!hasNavigationModifier && (e.Key == Key.Left || e.Key == Key.Back))
        {
            // Flecha Izquierda o Backspace: vuelve a la vista de listas si se está dentro de una.
            // En la vista principal se consume para mantener el foco en la lista.
            e.Handled = true;
            if (vm.IsViewingPlaylistDetails)
            {
                vm.BackToPlaylistsCommand.Execute(null);
            }
            return;
        }

        if (e.Key == Key.Enter)
        {
            // Las listas se reproducirán con enter, las canciones se reproducen con enter
            if (vm.SelectedItem != null)
            {
                e.Handled = true;
                if (vm.SelectedItem.IsPlaylist)
                {
                    vm.PlayPlaylistCommand.Execute(vm.SelectedItem);
                }
                else
                {
                    vm.PlayItemCommand.Execute(vm.SelectedItem);
                }
            }
            return;
        }

        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) ==
            (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (e.Key == Key.L)
            {
                e.Handled = true;
                vm.LikeSelectedCommand.Execute(null);
            }
            else if (e.Key == Key.D)
            {
                e.Handled = true;
                vm.DislikeSelectedCommand.Execute(null);
            }
            else if (e.Key == Key.A)
            {
                e.Handled = true;
                vm.AddToPlaylistCommand.Execute(null);
            }
        }
        else if (e.Key == Key.D &&
                 (modifiers & ModifierKeys.Control) != 0 &&
                 (modifiers & ModifierKeys.Shift) == 0)
        {
            if (vm.SelectedItem != null)
            {
                e.Handled = true;
                vm.SendToDownloadCommand.Execute(vm.SelectedItem);
            }
        }
    }
}
