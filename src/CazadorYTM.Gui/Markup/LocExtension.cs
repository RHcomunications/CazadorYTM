namespace CazadorYTM.Gui.Markup;

using System;
using System.Windows.Data;
using System.Windows.Markup;
using CazadorYTM.Core.Services;

/// <summary>
/// Enlaza textos XAML con <see cref="LocalizationService.Instance"/>.
/// Nota: <see cref="LocalizationService"/> no implementa <c>INotifyPropertyChanged</c> para <c>Item[]</c>,
/// por lo que el cambio de idioma requiere reiniciar la aplicación (como hace <c>PreferencesViewModel.Save()</c>).
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public class LocExtension : MarkupExtension
{
    public string Key { get; set; }

    public LocExtension()
    {
        Key = string.Empty;
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrEmpty(Key))
            return string.Empty;

        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationService.Instance,
            Mode = BindingMode.OneWay
        };

        return binding.ProvideValue(serviceProvider);
    }
}
