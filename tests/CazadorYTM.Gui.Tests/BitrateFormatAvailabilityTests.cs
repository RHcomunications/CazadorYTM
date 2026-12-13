namespace CazadorYTM.Gui.Tests;

using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CazadorYTM.Core.Services;
using CazadorYTM.Gui.ViewModels;
using CazadorYTM.Gui.Views;
using Xunit;

[Collection("WPF")]
public class BitrateFormatAvailabilityTests
{
    [Fact]
    public void DownloadViewModel_DisablesBitrateForLosslessAndVideo_WithReason_AndPreservesSelection()
    {
        var tempCfg = Path.Combine(Path.GetTempPath(), $"cazador_bitrate_vm_{Guid.NewGuid():N}.json");
        try
        {
            using var vm = new DownloadViewModel(tempCfg);
            var expectedReason = LocalizationService.Instance["BitrateNotApplicableReason"];

            vm.SelectedFormat = "mp3";
            vm.SelectedBitrate = "192K";
            Assert.True(vm.IsBitrateApplicable);
            Assert.Equal(string.Empty, vm.BitrateHelpText);

            foreach (var nonBitrateFormat in new[] { "flac", "wav", "mp4" })
            {
                vm.SelectedFormat = nonBitrateFormat;
                Assert.False(vm.IsBitrateApplicable, $"Bitrate should be disabled for {nonBitrateFormat}.");
                Assert.Equal(expectedReason, vm.BitrateHelpText);
                Assert.Equal("192K", vm.SelectedBitrate);
            }

            foreach (var lossyFormat in new[] { "mp3", "m4a", "opus" })
            {
                vm.SelectedFormat = lossyFormat;
                Assert.True(vm.IsBitrateApplicable, $"Bitrate should be enabled for {lossyFormat}.");
                Assert.Equal(string.Empty, vm.BitrateHelpText);
                Assert.Equal("192K", vm.SelectedBitrate);
            }
        }
        finally
        {
            try { if (File.Exists(tempCfg)) File.Delete(tempCfg); } catch { }
        }
    }

    [Fact]
    public void DownloadFormatDialog_DisablesBitrateForLossless_ExposesAccessibleReason_AndPreservesValue()
    {
        WpfTestHost.Run(() =>
        {
            var dialog = new DownloadFormatDialog("Test Track", "mp3", "256K");
            var rbCustom = Assert.IsType<RadioButton>(dialog.FindName("RbCustom"));
            var cmbFormat = Assert.IsType<ComboBox>(dialog.FindName("CmbFormat"));
            var cmbBitrate = Assert.IsType<ComboBox>(dialog.FindName("CmbBitrate"));
            var txtNotice = Assert.IsType<TextBlock>(dialog.FindName("TxtBitrateUnavailable"));
            var expectedReason = LocalizationService.Instance["BitrateNotApplicableReason"];

            rbCustom.IsChecked = true;
            Assert.True(cmbBitrate.IsEnabled);
            Assert.Equal("256K", cmbBitrate.SelectedItem);
            Assert.Equal(Visibility.Collapsed, txtNotice.Visibility);

            cmbFormat.SelectedItem = "flac";
            Assert.False(cmbBitrate.IsEnabled);
            Assert.Equal(expectedReason, AutomationProperties.GetHelpText(cmbBitrate));
            Assert.Equal(Visibility.Visible, txtNotice.Visibility);
            Assert.Equal(expectedReason, txtNotice.Text);
            Assert.Equal("256K", cmbBitrate.SelectedItem);

            cmbFormat.SelectedItem = "wav";
            Assert.False(cmbBitrate.IsEnabled);
            Assert.Equal("256K", cmbBitrate.SelectedItem);

            cmbFormat.SelectedItem = "mp3";
            Assert.True(cmbBitrate.IsEnabled);
            Assert.Equal(string.Empty, AutomationProperties.GetHelpText(cmbBitrate));
            Assert.Equal(Visibility.Collapsed, txtNotice.Visibility);
            Assert.Equal("256K", cmbBitrate.SelectedItem);
        });
    }
}
