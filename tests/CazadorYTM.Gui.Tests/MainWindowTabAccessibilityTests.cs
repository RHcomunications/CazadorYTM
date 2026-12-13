namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using CazadorYTM.Gui.ViewModels;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class MainWindowTabAccessibilityTests
{
    [Fact]
    public void MainTabs_AnnounceTabHeader_NotTheViewModelTypeName()
    {
        var peerNames = new List<string>();
        var headers = new List<string>();
        Exception? error = null;

        WpfTestHost.Run(() =>
        {
            try
            {
                var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_tab_a11y_{Guid.NewGuid():N}.json");
                using var viewModel = new MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);
                try
                {
                    var window = new MainWindow { DataContext = viewModel };
                    viewModel.OpenOrFocusTab(MainTabType.History);
                    viewModel.OpenOrFocusTab(MainTabType.Player);
                    viewModel.OpenOrFocusTab(MainTabType.Radar);

                    var root = (FrameworkElement)window.Content;
                    root.Measure(new Size(1080, 780));
                    root.Arrange(new Rect(0, 0, 1080, 780));
                    root.UpdateLayout();

                    var tabControl = FindChild<TabControl>(root)
                        ?? throw new InvalidOperationException("MainWindow no contiene un TabControl.");
                    var tabItems = FindAll<TabItem>(tabControl);

                    headers.AddRange(viewModel.OpenTabs.Select(tab => tab.Header));
                    peerNames.AddRange(tabItems.Select(item =>
                        UIElementAutomationPeer.CreatePeerForElement(item)?.GetName() ?? string.Empty));
                }
                finally
                {
                    try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        Assert.Null(error);
        Assert.Equal(4, headers.Count);
        Assert.True(headers.SequenceEqual(peerNames),
            "El nombre accesible de las pestañas debe ser su encabezado.\n" +
            "encabezados=" + string.Join("|", headers) + "\n" +
            "anunciado=" + string.Join("|", peerNames));
        Assert.All(peerNames, name => Assert.DoesNotContain("MainTabItem", name));
        Assert.All(peerNames, name => Assert.False(string.IsNullOrWhiteSpace(name)));
    }

    [Fact]
    public void MainTabs_CanReceiveKeyboardFocus_AndHaveAccessibleNames()
    {
        Exception? error = null;

        WpfTestHost.Run(() =>
        {
            try
            {
                var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_tab_focus_{Guid.NewGuid():N}.json");
                using var viewModel = new MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);
                try
                {
                    var window = new MainWindow { DataContext = viewModel };
                    var root = (FrameworkElement)window.Content;
                    root.Measure(new Size(1080, 780));
                    root.Arrange(new Rect(0, 0, 1080, 780));
                    root.UpdateLayout();

                    var tabControl = FindChild<TabControl>(root)
                        ?? throw new InvalidOperationException("MainWindow no contiene un TabControl.");

                    Assert.True(tabControl.Focusable, "El TabControl principal debe poder recibir el foco.");
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(tabControl)),
                        "El TabControl principal debe tener un nombre accesible.");

                    var tabItems = FindAll<TabItem>(tabControl);
                    Assert.NotEmpty(tabItems);
                    Assert.All(tabItems, item => Assert.True(item.Focusable,
                        "Cada pestaña debe poder recibir el foco para que el lector de pantalla anuncie el cambio."));

                    var announcer = window.FindName("AppLiveAnnouncer") as TextBlock
                        ?? throw new InvalidOperationException("No se encontró la región de anuncios.");
                    Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(announcer));
                }
                finally
                {
                    try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });

        Assert.Null(error);
    }

    [Fact]
    public void ShouldHandleTabSelectionChanged_IgnoresChildSelectorEvents()
    {
        var mainTabs = new object();
        var childListBox = new object();

        Assert.False(MainWindow.ShouldHandleTabSelectionChanged(isLoaded: false, originalSource: mainTabs, mainTabs));
        Assert.False(MainWindow.ShouldHandleTabSelectionChanged(isLoaded: true, originalSource: childListBox, mainTabs));
        Assert.False(MainWindow.ShouldHandleTabSelectionChanged(isLoaded: true, originalSource: null, mainTabs));
        Assert.True(MainWindow.ShouldHandleTabSelectionChanged(isLoaded: true, originalSource: mainTabs, mainTabs));
    }

    [Fact]
    public void MainViewModel_CloseTab_PreservesLastRemainingTab()
    {
        WpfTestHost.Run(() =>
        {
            var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_close_tab_{Guid.NewGuid():N}.json");
            using var vm = new MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);
            try
            {
                Assert.NotEmpty(vm.OpenTabs);

                while (vm.OpenTabs.Count > 1)
                {
                    vm.CloseTabCommand.Execute(vm.OpenTabs[^1]);
                }

                Assert.Single(vm.OpenTabs);
                var lastTab = vm.OpenTabs[0];
                vm.CloseTabCommand.Execute(lastTab);
                Assert.Single(vm.OpenTabs);
            }
            finally
            {
                try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
            }
        });
    }

    [Fact]
    public void HideMenuOnCommand_PreservesPendingFocusRestore_WhileWindowIsInactive()
    {
        WpfTestHost.Run(() =>
        {
            var tempCfg = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"cazador_menu_focus_{Guid.NewGuid():N}.json");
            using var vm = new MainViewModel(configPath: tempCfg, enableAutoUpdateCheck: false);
            try
            {
                var window = new MainWindow { DataContext = vm };
                var button = new Button();

                var prevField = typeof(MainWindow).GetField("_previousFocus", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var pendingField = typeof(MainWindow).GetField("_pendingMenuFocusRestore", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var hideMethod = typeof(MainWindow).GetMethod("HideMenuOnCommand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                Assert.NotNull(prevField);
                Assert.NotNull(pendingField);
                Assert.NotNull(hideMethod);

                prevField!.SetValue(window, button);
                hideMethod!.Invoke(window, null);

                Assert.Null(prevField.GetValue(window));
                Assert.Same(button, pendingField!.GetValue(window));
                // Headless window is not active (simulating a modal dialog open): pending target must stay preserved until Activated
                Assert.False(window.TryRestorePendingMenuFocus());
                Assert.Same(button, pendingField.GetValue(window));
            }
            finally
            {
                try { if (System.IO.File.Exists(tempCfg)) System.IO.File.Delete(tempCfg); } catch { }
            }
        });
    }

    private static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) return typed;
            var found = FindChild<T>(child);
            if (found is not null) return found;
        }
        return null;
    }

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) list.Add(typed);
            list.AddRange(FindAll<T>(child));
        }
        return list;
    }
}
