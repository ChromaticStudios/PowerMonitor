using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PowerMonitor.Helpers;
using PowerMonitor.ViewModels;
using Color = System.Windows.Media.Color;

namespace PowerMonitor;

public partial class MiniOverlayWindow : Window
{
    private readonly MainViewModel _vm;

    public MiniOverlayWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Ubicar en coordenadas guardadas o en esquina superior derecha de la pantalla
        if (vm.Config.OverlayX.HasValue && vm.Config.OverlayY.HasValue)
        {
            Left = vm.Config.OverlayX.Value;
            Top = vm.Config.OverlayY.Value;
        }
        else
        {
            Left = SystemParameters.WorkArea.Right - Width - 30;
            Top = SystemParameters.WorkArea.Top + 30;
        }

        ApplyTheme(vm.CurrentTheme);
    }

    public void ApplyTheme(string themeName)
    {
        try
        {
            switch (themeName)
            {
                case ThemeManager.THEME_OLED:
                    OverlayBorder.Background = new SolidColorBrush(Color.FromArgb(235, 0, 0, 0));
                    OverlayBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(40, 40, 40));
                    break;
                case ThemeManager.THEME_DARK:
                    OverlayBorder.Background = new SolidColorBrush(Color.FromArgb(235, 22, 27, 34));
                    OverlayBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(48, 54, 61));
                    break;
                default: // ChromaticNeon
                    OverlayBorder.Background = new SolidColorBrush(Color.FromArgb(238, 10, 13, 24));
                    OverlayBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(45, 35, 80));
                    break;
            }
        }
        catch { }
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try
            {
                DragMove();
                _vm.Config.OverlayX = Left;
                _vm.Config.OverlayY = Top;
                _vm.SaveSettingsCommand.Execute(null);
            }
            catch { }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _vm.IsOverlayVisible = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _vm.IsOverlayVisible = false;
    }
}
