namespace CazadorYTM.Gui.Views;

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CazadorYTM.Gui.Accessibility;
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
            if (e.Key is Key.Down or Key.Enter && Keyboard.FocusedElement is TabItem)
            {
                if (FocusFirstControlInSelectedTab())
                {
                    e.Handled = true;
                }
            }
        };

        TxtPrefLogs.GotKeyboardFocus += (s, e) => vm.LogsVM.IsDisplayPaused = true;
        TxtPrefLogs.LostKeyboardFocus += (s, e) => vm.LogsVM.IsDisplayPaused = false;

        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = ListBoxNavigationHelper.GetEffectiveModifiers(e);

        if (e.Key == Key.Tab && (modifiers & ModifierKeys.Control) != 0 && (modifiers & ModifierKeys.Alt) == 0)
        {
            if (ListBoxNavigationHelper.CycleTabControl(PrefTabs, backwards: (modifiers & ModifierKeys.Shift) != 0))
            {
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Tab && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0)
        {
            var nextTarget = ComputeNextTabTarget(Keyboard.FocusedElement as DependencyObject, modifiers);
            if (nextTarget != null)
            {
                e.Handled = true;
                nextTarget.Focus();
                Keyboard.Focus(nextTarget);
                return;
            }
        }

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
    }

    public UIElement? ComputeNextTabTarget(DependencyObject? currentFocus, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return null;
        }

        var isShift = (modifiers & ModifierKeys.Shift) != 0;
        var activeTabItem = PrefTabs.SelectedItem as TabItem;
        var tabControls = GetTabStopControlsInSelectedTab();

        if (!isShift)
        {
            if (currentFocus is TabItem)
            {
                return tabControls.Count > 0 ? tabControls[0] : BtnSave;
            }

            if (IsSameOrVisualDescendant(BtnSave, currentFocus))
            {
                return BtnCancel;
            }

            if (IsSameOrVisualDescendant(BtnCancel, currentFocus))
            {
                return activeTabItem;
            }

            if (tabControls.Count > 0 && IsSameOrVisualDescendant(tabControls[^1], currentFocus))
            {
                return BtnSave;
            }

            return null;
        }
        else
        {
            if (currentFocus is TabItem)
            {
                return BtnCancel;
            }

            if (IsSameOrVisualDescendant(BtnCancel, currentFocus))
            {
                return BtnSave;
            }

            if (IsSameOrVisualDescendant(BtnSave, currentFocus))
            {
                return tabControls.Count > 0 ? tabControls[^1] : activeTabItem;
            }

            if (tabControls.Count > 0 && IsSameOrVisualDescendant(tabControls[0], currentFocus))
            {
                return activeTabItem;
            }

            return null;
        }
    }

    public List<Control> GetTabStopControlsInSelectedTab()
    {
        var result = new List<Control>();
        if (PrefTabs.SelectedContent is DependencyObject content)
        {
            CollectTabStopControls(content, result);
        }
        return result;
    }

    private static void CollectTabStopControls(DependencyObject node, List<Control> result)
    {
        if (node is UIElement ui && (ui.Visibility != Visibility.Visible || !ui.IsEnabled))
        {
            return;
        }

        if (node is Control ctrl &&
            ctrl is not ScrollViewer &&
            ctrl is not GroupBox &&
            ctrl is not Label &&
            ctrl.Focusable &&
            ctrl.IsTabStop)
        {
            result.Add(ctrl);
            return;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject dep)
            {
                CollectTabStopControls(dep, result);
            }
        }
    }

    private static bool IsSameOrVisualDescendant(DependencyObject? ancestor, DependencyObject? current)
    {
        if (ancestor == null || current == null) return false;
        if (ReferenceEquals(ancestor, current)) return true;

        var walk = current;
        while (walk != null)
        {
            if (ReferenceEquals(walk, ancestor)) return true;
            walk = walk is Visual
                ? VisualTreeHelper.GetParent(walk) ?? LogicalTreeHelper.GetParent(walk)
                : LogicalTreeHelper.GetParent(walk);
        }
        return false;
    }

    public bool FocusFirstControlInSelectedTab()
    {
        var controls = GetTabStopControlsInSelectedTab();
        if (controls.Count > 0)
        {
            controls[0].Focus();
            Keyboard.Focus(controls[0]);
            return true;
        }

        return PrefTabs.SelectedContent is UIElement content &&
               content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    public bool FocusLastControlInSelectedTab()
    {
        var controls = GetTabStopControlsInSelectedTab();
        if (controls.Count > 0)
        {
            controls[^1].Focus();
            Keyboard.Focus(controls[^1]);
            return true;
        }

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
