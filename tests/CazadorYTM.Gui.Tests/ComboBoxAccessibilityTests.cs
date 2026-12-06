namespace CazadorYTM.Gui.Tests;

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using CazadorYTM.Gui.ViewModels;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class ComboBoxAccessibilityTests
{
    [Fact]
    public void StartupTabOption_ToString_ReturnsReadableLabelWithoutBracesOrKey()
    {
        var option = new PreferencesViewModel.StartupTabOption("Descarga", "Descargas");

        Assert.Equal("Descargas", option.ToString());
        Assert.DoesNotContain("{", option.ToString());
        Assert.DoesNotContain("}", option.ToString());
        Assert.DoesNotContain("Key =", option.ToString());
    }

    [Fact]
    public void AllAppComboBoxes_ExposeReadableItemNames_WithoutRecordBracesOrKeyEquals()
    {
        var violations = new List<string>();
        var checkedComboCount = 0;

        WpfTestHost.Run(() =>
        {
            // 1. PreferencesWindow (all 4 tabs)
            var prefWindow = new PreferencesWindow();
            try
            {
                var prefTabs = Assert.IsType<TabControl>(prefWindow.FindName("PrefTabs"));
                for (var i = 0; i < prefTabs.Items.Count; i++)
                {
                    prefTabs.SelectedIndex = i;
                    MeasureAndArrange(prefWindow);
                    if (prefTabs.SelectedContent is DependencyObject tabContent)
                    {
                        if (tabContent is FrameworkElement fe)
                        {
                            fe.DataContext ??= prefWindow.DataContext;
                            MeasureAndArrange(fe);
                        }
                        CheckComboBoxesInTree(tabContent, $"PreferencesWindow[Tab {i}]", violations, ref checkedComboCount);
                    }
                }
            }
            finally
            {
                (prefWindow.DataContext as IDisposable)?.Dispose();
            }

            // 2. DownloadView
            var downloadVm = new DownloadViewModel();
            try
            {
                var downloadView = new DownloadView { DataContext = downloadVm };
                MeasureAndArrange(downloadView);
                CheckComboBoxesInTree(downloadView, "DownloadView", violations, ref checkedComboCount);
            }
            finally
            {
                downloadVm.Dispose();
            }

            // 3. CookiesManagerWindow
            var cookiesWindow = new CookiesManagerWindow();
            var cookiesTabs = Assert.IsType<TabControl>(cookiesWindow.FindName("CookiesTabs"));
            if (cookiesTabs.SelectedContent is FrameworkElement cookiesTabContent)
            {
                cookiesTabContent.DataContext ??= cookiesWindow.DataContext;
                MeasureAndArrange(cookiesTabContent);
                CheckComboBoxesInTree(cookiesTabContent, "CookiesManagerWindow", violations, ref checkedComboCount);
            }

            // 4. DownloadFormatDialog
            var formatDialog = new DownloadFormatDialog("Track Demo", "MP3", "320K");
            MeasureAndArrange(formatDialog);
            CheckComboBoxesInTree(formatDialog, "DownloadFormatDialog", violations, ref checkedComboCount);

            // 5. LogsView
            var logsVm = new LogsViewModel();
            try
            {
                var logsView = new LogsView { DataContext = logsVm };
                MeasureAndArrange(logsView);
                CheckComboBoxesInTree(logsView, "LogsView", violations, ref checkedComboCount);
            }
            finally
            {
                logsVm.Dispose();
            }
        });

        Assert.True(checkedComboCount >= 10, $"Expected to audit at least 10 ComboBoxes, found {checkedComboCount}.");
        Assert.True(violations.Count == 0,
            "ComboBox items with raw record/object text detected:\n" + string.Join("\n", violations));
    }

    private static void MeasureAndArrange(FrameworkElement element)
    {
        element.Measure(new Size(900, 700));
        element.Arrange(new Rect(0, 0, 900, 700));
        element.UpdateLayout();
    }

    private static void CheckComboBoxesInTree(DependencyObject root, string scope, List<string> violations, ref int checkedComboCount)
    {
        foreach (var combo in FindAll<ComboBox>(root))
        {
            checkedComboCount++;
            var comboName = string.IsNullOrWhiteSpace(combo.Name) ? "<unnamed>" : combo.Name;
            Assert.NotEmpty(combo.Items);

            foreach (var item in combo.Items)
            {
                var text = item?.ToString() ?? string.Empty;
                if (LooksLikeRawObjectDump(text))
                {
                    violations.Add($"{scope}.{comboName} ToString(): '{text}'");
                }

                // Also verify ComboBoxItem container with ItemContainerStyle applied
                var container = new ComboBoxItem { Content = item, DataContext = item };
                if (combo.ItemContainerStyle != null)
                {
                    container.Style = combo.ItemContainerStyle;
                }

                var autoName = AutomationProperties.GetName(container);
                var peerName = UIElementAutomationPeer.CreatePeerForElement(container)?.GetName() ?? string.Empty;
                var effective = !string.IsNullOrWhiteSpace(autoName) ? autoName : peerName;

                if (LooksLikeRawObjectDump(effective))
                {
                    violations.Add($"{scope}.{comboName} ComboBoxItem AutomationName: '{effective}'");
                }
            }
        }
    }

    private static bool LooksLikeRawObjectDump(string value) =>
        value.Contains('{', StringComparison.Ordinal) ||
        value.Contains('}', StringComparison.Ordinal) ||
        value.Contains("Key =", StringComparison.OrdinalIgnoreCase);

    private static List<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        var list = new List<T>();
        if (root is ContentControl cc && cc.Content is DependencyObject contentDep && VisualTreeHelper.GetChildrenCount(root) == 0)
        {
            if (contentDep is T typedContent) list.Add(typedContent);
            list.AddRange(FindAll<T>(contentDep));
            return list;
        }

        if (root is Visual)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T typed && !list.Contains(typed)) list.Add(typed);
                foreach (var nested in FindAll<T>(child))
                {
                    if (!list.Contains(nested)) list.Add(nested);
                }
            }
        }

        foreach (var logicalChild in LogicalTreeHelper.GetChildren(root))
        {
            if (logicalChild is DependencyObject dep)
            {
                if (dep is T typed && !list.Contains(typed)) list.Add(typed);
                foreach (var nested in FindAll<T>(dep))
                {
                    if (!list.Contains(nested)) list.Add(nested);
                }
            }
        }

        return list;
    }
}
