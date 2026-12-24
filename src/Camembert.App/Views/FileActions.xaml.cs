using System.Windows.Controls;

namespace Camembert.App.Views;

public partial class FileActions : UserControl
{
    public FileActions() => InitializeComponent();

    /// <summary>Nom à gauche, boutons à droite, quand la place le permet.</summary>
    public bool Wide
    {
        set
        {
            if (!value) return;
            DockPanel.SetDock(Actions, Dock.Right);
            Actions.Margin = new(16, 0, 0, 0);
            Label.VerticalAlignment = System.Windows.VerticalAlignment.Center;
        }
    }
}
