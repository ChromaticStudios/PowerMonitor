using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PowerMonitor.Config;
using PowerMonitor.Helpers;
using Color = System.Windows.Media.Color;

namespace PowerMonitor;

public partial class TaskbarWidgetWindow : Window
{
    private readonly Action _openMainWindow;
    private readonly Action<bool> _setWidgetEnabled;
    private readonly MonitorConfig? _config;
    private readonly Action? _saveConfig;
    private System.Windows.Point _mouseDownPos;
    private string _currentTheme = ThemeManager.THEME_NEON;

    public TaskbarWidgetWindow(
        Action openMainWindow,
        Action<bool> setWidgetEnabled,
        MonitorConfig? config = null,
        Action? saveConfig = null)
    {
        InitializeComponent();
        _openMainWindow = openMainWindow;
        _setWidgetEnabled = setWidgetEnabled;
        _config = config;
        _saveConfig = saveConfig;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_config?.WidgetX.HasValue == true && _config.WidgetY.HasValue == true)
        {
            Left = _config.WidgetX.Value;
            Top = _config.WidgetY.Value;
        }
        else
        {
            ResetToDefaultPosition();
        }

        if (_config != null)
        {
            ApplyTheme(_config.Theme);
        }
    }

    public void ApplyTheme(string themeName)
    {
        _currentTheme = themeName;
        try
        {
            switch (themeName)
            {
                case ThemeManager.THEME_OLED:
                    PillBorder.Background = new SolidColorBrush(Color.FromArgb(235, 0, 0, 0));
                    PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(40, 40, 40));
                    IconBolt.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                    TxtWatts.Foreground = new SolidColorBrush(Color.FromRgb(245, 245, 245));
                    break;

                case ThemeManager.THEME_DARK:
                    PillBorder.Background = new SolidColorBrush(Color.FromArgb(235, 22, 27, 34));
                    PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(48, 54, 61));
                    IconBolt.Foreground = new SolidColorBrush(Color.FromRgb(88, 166, 255));
                    TxtWatts.Foreground = new SolidColorBrush(Color.FromRgb(230, 237, 243));
                    break;

                default: // ChromaticNeon oficial vibrante
                    PillBorder.Background = new SolidColorBrush(Color.FromArgb(240, 15, 11, 28)); // #0F0B1C
                    PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(124, 58, 237));   // #7C3AED (Borde violeta neón)
                    IconBolt.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));      // #38BDF8 (Cian neón eléctrico)
                    TxtWatts.Foreground = new SolidColorBrush(Color.FromRgb(255, 255, 255));
                    break;
            }
        }
        catch { }
    }

    public void UpdateWatts(float watts)
    {
        TxtWatts.Text = $"{watts:F1} W";

        // Cambio sutil de borde según nivel de consumo
        if (watts > 350)
        {
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Rojo
        }
        else if (watts > 180)
        {
            PillBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Ámbar
        }
        else
        {
            // Restaurar borde temático
            ApplyTheme(_currentTheme);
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
        else if (_config != null && _saveConfig != null)
        {
            // Guardar posición persistente en la configuración
            _config.WidgetX = Left;
            _config.WidgetY = Top;
            _saveConfig();
        }
    }

    public void ResetToDefaultPosition()
    {
        var screenH = SystemParameters.PrimaryScreenHeight;
        var screenW = SystemParameters.PrimaryScreenWidth;
        var workArea = SystemParameters.WorkArea;

        // Si la barra de tareas está en la parte inferior (estándar en Win 10/11)
        double taskbarH = screenH - workArea.Bottom;
        if (taskbarH > 20)
        {
            // Centrado verticalmente dentro de la barra de tareas
            Top = workArea.Bottom + (taskbarH - Height) / 2;
        }
        else
        {
            Top = screenH - Height - 4;
        }

        // Posicionado directamente en la barra de tareas a la izquierda del reloj y la bandeja
        Left = screenW - Width - 190;

        if (_config != null && _saveConfig != null)
        {
            _config.WidgetX = Left;
            _config.WidgetY = Top;
            _saveConfig();
        }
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
