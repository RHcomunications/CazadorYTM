namespace CazadorYTM.Gui.Accessibility;

using System.Threading;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;

/// <summary>
/// Evita que WPF consuma la barra espaciadora durante WM_KEYDOWN vía EditingCommands.Space / ShiftSpace,
/// permitiendo que Windows emita WM_CHAR(0x20) para que NVDA verbalice "espacio" al escribir en TextBox.
/// </summary>
public static class TextBoxSpaceAccessibilityFix
{
    private static int _registered;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        EventManager.RegisterClassHandler(
            typeof(TextBoxBase),
            CommandManager.PreviewCanExecuteEvent,
            new CanExecuteRoutedEventHandler(OnPreviewCanExecute));
    }

    public static bool IsSpaceEditingCommand(ICommand? command) =>
        command is RoutedCommand routedCommand &&
        routedCommand.OwnerType == typeof(EditingCommands) &&
        routedCommand.Name is "Space" or "ShiftSpace";

    private static void OnPreviewCanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        if (IsSpaceEditingCommand(e.Command))
        {
            e.CanExecute = false;
            e.Handled = true;
        }
    }
}
