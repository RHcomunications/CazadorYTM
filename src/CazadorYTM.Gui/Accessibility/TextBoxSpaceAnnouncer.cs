namespace CazadorYTM.Gui.Accessibility;

using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CazadorYTM.Core.Services;

/// <summary>
/// Anuncia la barra espaciadora vía <see cref="AccessibilityAnnouncer"/> cuando el usuario escribe
/// en campos de texto WPF (<see cref="TextBoxBase"/> y <see cref="PasswordBox"/>), compensando
/// la limitación conocida de WPF + NVDA (nvaccess/nvda#16952) en la que no se emite WM_CHAR(0x20).
/// </summary>
public static class TextBoxSpaceAnnouncer
{
    /// <summary>
    /// Bandera única para controlar el anuncio propio de la barra espaciadora en campos de texto.
    /// Cambiar a <see langword="false"/> el día en que NVDA corrija el eco de espacio en WPF (nvaccess/nvda#16952).
    /// </summary>
    public static bool Enabled { get; set; } = true;

    private static int _registered;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        EventManager.RegisterClassHandler(
            typeof(TextBoxBase),
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(OnPreviewKeyDown));

        EventManager.RegisterClassHandler(
            typeof(PasswordBox),
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(OnPreviewKeyDown));
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!Enabled || e.Handled || e.Key != Key.Space)
        {
            return;
        }

        var modifiers = ListBoxNavigationHelper.GetEffectiveModifiers(e);
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            return;
        }

        if (sender is TextBoxBase textBoxBase)
        {
            if (!textBoxBase.IsEnabled || textBoxBase.IsReadOnly)
            {
                return;
            }
        }
        else if (sender is PasswordBox passwordBox)
        {
            if (!passwordBox.IsEnabled)
            {
                return;
            }
        }
        else
        {
            return;
        }

        // Nunca marcamos e.Handled para que el espacio se inserte normalmente en el control.
        AccessibilityAnnouncer.Announce(LocalizationService.Instance["A11ySpace"]);
    }
}
