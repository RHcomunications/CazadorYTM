namespace CazadorYTM.Gui.Tests;

using System;
using System.Windows.Automation;
using System.Windows.Controls;
using CazadorYTM.Gui.ViewModels;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class Phase3GuiRegressionTests
{
    [Fact]
    public void LogsViewModel_FilterMatchesHeaderLevelNotMessageSubstring()
    {
        WpfTestHost.Run(() =>
        {
            using var vm = new LogsViewModel();
            vm.Entries.Add("[10:00:00] [ERROR] Failed parsing [INFO] block");
            vm.Entries.Add("[10:00:01] [INFO] Normal info line");

            vm.SelectedFilter = "INFO";

            Assert.Contains("Normal info line", vm.LogText);
            Assert.DoesNotContain("Failed parsing", vm.LogText);
        });
    }

    [Fact]
    public void PreferencesWindow_LogsTextBoxHasAccessibleName()
    {
        WpfTestHost.Run(() =>
        {
            var win = new PreferencesWindow();
            try
            {
                var txt = win.FindName("TxtPrefLogs") as TextBox;
                Assert.NotNull(txt);
                var name = AutomationProperties.GetName(txt!);
                Assert.False(string.IsNullOrWhiteSpace(name));
            }
            finally
            {
                if (win.DataContext is IDisposable d) d.Dispose();
            }
        });
    }
}
