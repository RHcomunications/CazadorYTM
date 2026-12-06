namespace CazadorYTM.Gui.Views;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

public partial class DownloadView : UserControl
{
    public DownloadView()
    {
        InitializeComponent();

        BtnDownload.IsEnabledChanged += OnPrimaryActionDisabled;
        BtnSearch.IsEnabledChanged += OnPrimaryActionDisabled;
        BtnLoadList.IsEnabledChanged += OnPrimaryActionDisabled;
        BtnCancel.IsVisibleChanged += OnTransientButtonVisibilityChanged;
        BtnErrorDetails.IsVisibleChanged += OnTransientButtonVisibilityChanged;
    }

    private void OnPrimaryActionDisabled(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded || Keyboard.FocusedElement != null) return;
                if (BtnCancel.IsVisible && BtnCancel.IsEnabled)
                {
                    BtnCancel.Focus();
                }
                else if (TxtInput.IsVisible && TxtInput.IsEnabled)
                {
                    TxtInput.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }

    private void OnTransientButtonVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!IsLoaded || Keyboard.FocusedElement != null) return;
                if (BtnDownload.IsVisible && BtnDownload.IsEnabled)
                {
                    BtnDownload.Focus();
                }
                else if (TxtInput.IsVisible && TxtInput.IsEnabled)
                {
                    TxtInput.Focus();
                }
            }, DispatcherPriority.Input);
        }
    }
}
