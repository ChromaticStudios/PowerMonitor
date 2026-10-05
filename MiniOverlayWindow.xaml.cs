using System.Windows;
using System.Windows.Input;
using PowerMonitor.ViewModels;

namespace PowerMonitor;

public partial class MiniOverlayWindow : Window
{
    public MiniOverlayWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;

        // Ubicar en esquina superior derecha de la pantalla
        Left = SystemParameters.WorkArea.Right - Width - 30;
        Top = SystemParameters.WorkArea.Top + 30;
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}
