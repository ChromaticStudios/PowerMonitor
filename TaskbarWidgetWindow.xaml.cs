using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace PowerMonitor;

public partial class TaskbarWidgetWindow : Window
{
    private readonly Action _openMainWindow;
    private readonly Action<bool> _setWidgetEnabled;
    private System.Windows.Point _mouseDownPos;

    public TaskbarWidgetWindow(Action openMainWindow, Action<bool> setWidgetEnabled)
    {
        InitializeComponent();
        _openMainWindow = openMainWindow;
        _setWidgetEnabled = setWidgetEnabled;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ResetToDefaultPosition();
    }

    public void UpdateWatts(float watts)
    {
        TxtWatts.Text = $"{watts:F1} W";

        // Cambio sutil de color según rango de consumo
        if (watts > 350)
        {
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Rojo
        }
        else if (watts > 180)
        {
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Naranja
        }
        else
        {
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromArgb(100, 59, 130, 246)); // Azul sutil
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            _openMainWindow();
            return;
        }

        _mouseDownPos = e.GetPosition(this);

        try
        {
            DragMove();
        }
        catch { }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var currentPos = e.GetPosition(this);
        var diff = currentPos - _mouseDownPos;
        // Si casi no se movió el mouse, fue un clic intencional para abrir
        if (Math.Abs(diff.X) < 4 && Math.Abs(diff.Y) < 4)
        {
            _openMainWindow();
        }
    }

    public void ResetToDefaultPosition()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 16;
        Top = workArea.Bottom - Height - 12;
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        _openMainWindow();
    }

    private void MenuHide_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _setWidgetEnabled(false);
    }

    private void MenuResetPos_Click(object sender, RoutedEventArgs e)
    {
        ResetToDefaultPosition();
    }
}
