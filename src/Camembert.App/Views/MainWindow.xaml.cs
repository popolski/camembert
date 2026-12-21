using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Camembert.App.Themes;

namespace Camembert.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.95);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.95);
        Loaded += (_, _) => ColorTitleBar();
        ThemeService.Changed += () => Dispatcher.BeginInvoke(ColorTitleBar);
    }

    /// <summary>Barre de titre de la couleur du fond (Windows 11 ; sans effet ailleurs).</summary>
    void ColorTitleBar()
    {
        const int captionColor = 35, backdropType = 38;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || TryFindResource("Canvas") is not SolidColorBrush { Color: var c }) return;
        int none = 1, color = c.R | c.G << 8 | c.B << 16;
        DwmSetWindowAttribute(handle, backdropType, ref none, sizeof(int));
        DwmSetWindowAttribute(handle, captionColor, ref color, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
