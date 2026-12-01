namespace CazadorYTM.Gui.Views;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CazadorYTM.Gui.ViewModels;

public partial class CookiesManagerWindow : Window
{
    public CookiesManagerWindow()
    {
        InitializeComponent();
        var vm = new CookiesManagerViewModel();
        vm.RequestClose += () => Close();
        DataContext = vm;

        CookiesTabs.PreviewKeyDown += CookiesTabs_PreviewKeyDown;

        Loaded += (s, e) => Dispatcher.InvokeAsync(() =>
        {
            if (CookiesTabs.SelectedItem is TabItem item)
            {
                item.Focus();
            }
        }, DispatcherPriority.Input);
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
