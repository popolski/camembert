using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Camembert.App.Themes;
using Camembert.App.ViewModels;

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
        foreach (UIElement page in Pages.Children) page.IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) Enter(page); };
    }

    /// <summary>La page demandée apparaît en fondu, en montant un peu.</summary>
    void Enter(UIElement page)
    {
        if (DataContext is not MainViewModel { AnimationsEnabled: true } || !SystemParameters.ClientAreaAnimation) return;
        var time = TimeSpan.FromMilliseconds(220);
        var slide = new TranslateTransform();
        page.RenderTransform = slide;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { FillBehavior = FillBehavior.Stop });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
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
