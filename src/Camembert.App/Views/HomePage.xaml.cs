using System.Windows;
using System.Windows.Controls;

namespace Camembert.App.Views;

public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    /// <summary>Autant de cartes de 350 au moins que la ligne en contient, élargies pour finir au même bord que le reste.</summary>
    void FillRow(object sender, SizeChangedEventArgs e) =>
        ((WrapPanel)sender).ItemWidth = Math.Floor(e.NewSize.Width / Math.Max((int)(e.NewSize.Width / 350), 1));
}
