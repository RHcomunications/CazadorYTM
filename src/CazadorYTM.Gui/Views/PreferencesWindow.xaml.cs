namespace CazadorYTM.Gui.Views;

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CazadorYTM.Gui.ViewModels;

public partial class PreferencesWindow : Window
{
    private Button? _lastActionButton;

    public PreferencesWindow()
    {
        InitializeComponent();
        Services.Win11ThemeHelper.ApplyWin11Backdrop(this, isDialog: true);
        var vm = new PreferencesViewModel();
        DataContext = vm;
        vm.RequestClose += () => Close();
        vm.PropertyChanged += OnViewModelPropertyChanged;

        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, args) =>
        {
            if (args.NewFocus is Button btn)
            {
                _lastActionButton = btn;
            }
        }));

        Closed += (s, e) =>
        {
            vm.PropertyChanged -= OnViewModelPropertyChanged;
            vm.Dispose();
        };

        Loaded += (s, e) => Dispatcher.InvokeAsync(() =>
        {
            if (PrefTabs.SelectedItem is TabItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);

        PrefTabs.PreviewKeyDown += (s, e) =>
        {
            var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);
            var isForwardTab = e.Key == Key.Tab && (modifiers & ModifierKeys.Shift) == 0;
            if ((e.Key is Key.Down or Key.Enter || isForwardTab) && Keyboard.FocusedElement is TabItem)
            {
                if (FocusFirstControlInSelectedTab())
                {
                    e.Handled = true;
                }
            }
        };

        BtnSave.PreviewKeyDown += (s, e) =>
        {
            var modifiers = Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e);
            if (e.Key == Key.Tab && (modifiers & ModifierKeys.Shift) != 0)
            {
                if (FocusLastControlInSelectedTab())
                {
                    e.Handled = true;
                }
            }
        };

        BtnCancel.PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Tab && (Accessibility.ListBoxNavigationHelper.GetEffectiveModifiers(e) & ModifierKeys.Shift) == 0)
            {
                if (PrefTabs.SelectedItem is TabItem item)
                {
                    e.Handled = true;
                    item.Focus();
                }
            }
        };

        TxtPrefLogs.GotKeyboardFocus += (s, e) => vm.LogsVM.IsDisplayPaused = true;
        TxtPrefLogs.LostKeyboardFocus += (s, e) => vm.LogsVM.IsDisplayPaused = false;

        PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true } ||
                    Keyboard.FocusedElement is ComboBoxItem)
                {
                    return;
                }

                Close();
                e.Handled = true;
            }
        };
    }

    public bool FocusFirstControlInSelectedTab()
    {
        return PrefTabs.SelectedContent is UIElement content &&
               content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    public bool FocusLastControlInSelectedTab()
    {
        return PrefTabs.SelectedContent is UIElement content &&
               content.MoveFocus(new TraversalRequest(FocusNavigationDirection.Last));
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PreferencesViewModel.IsCheckingUpdates)
            or nameof(PreferencesViewModel.IsVerifying)))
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
            else if (PrefTabs.SelectedItem is TabItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);
    }
}
