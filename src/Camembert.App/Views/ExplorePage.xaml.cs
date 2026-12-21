using System.Windows;
using System.Windows.Controls;

namespace Camembert.App.Views;

public partial class ExplorePage : UserControl
{
    public ExplorePage() => InitializeComponent();

    void OnMore(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu!.PlacementTarget = button;
        button.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        button.ContextMenu.IsOpen = true;
    }

    /// <summary>Double-clic ou Entrée sur un type : lister tous ses fichiers dans l'onglet Recherche.</summary>
    void OnTypeDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (System.Windows.Controls.ItemsControl.ContainerFromElement(TypeList, (DependencyObject)e.OriginalSource) is System.Windows.Controls.ListViewItem) SearchSelectedType();
    }

    void OnTypeKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        SearchSelectedType();
        e.Handled = true;
    }

    void SearchSelectedType()
    {
        if (DataContext is ViewModels.MainViewModel { SelectedType: { } row } main && main.SearchTypeCommand.CanExecute(row))
            main.SearchTypeCommand.Execute(row);
    }
}
