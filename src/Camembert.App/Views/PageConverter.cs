using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Camembert.App.Views;

/// <summary>Compare la page courante au paramètre : « coché » pour le menu, « visible » pour la page.</summary>
public sealed class PageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool same = value?.ToString() == (string)parameter;
        return targetType == typeof(Visibility) ? (same ? Visibility.Visible : Visibility.Collapsed) : same;
    }

    /// <summary>Une entrée du menu cochée (clic, flèches, lecteur d'écran) devient la page courante.</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Enum.Parse(targetType, (string)parameter) : Binding.DoNothing;
}
