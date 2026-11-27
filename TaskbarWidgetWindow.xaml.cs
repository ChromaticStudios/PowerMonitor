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
    private int _borderSeverity = -1; // 0 = tema normal, 1 = ámbar (>180W), 2 = rojo (>350W)

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private static readonly SolidColorBrush BrushAmberBorder = Freeze(Color.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush BrushRedBorder   = Freeze(Color.FromRgb(239, 68, 68));

    private static readonly SolidColorBrush BrushOledBg     = Freeze(Color.FromArgb(235, 0, 0, 0));
    private static readonly SolidColorBrush BrushOledBorder = Freeze(Color.FromRgb(40, 40, 40));
    private static readonly SolidColorBrush BrushOledBolt   = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushOledText   = Freeze(Color.FromRgb(245, 245, 245));

    private static readonly SolidColorBrush BrushDarkBg     = Freeze(Color.FromArgb(235, 22, 27, 34));
    private static readonly SolidColorBrush BrushDarkBorder = Freeze(Color.FromRgb(48, 54, 61));
    private static readonly SolidColorBrush BrushDarkBolt   = Freeze(Color.FromRgb(88, 166, 255));
    private static readonly SolidColorBrush BrushDarkText   = Freeze(Color.FromRgb(230, 237, 243));

    private static readonly SolidColorBrush BrushNeonBg     = Freeze(Color.FromArgb(240, 15, 11, 28));
    private static readonly SolidColorBrush BrushNeonBorder = Freeze(Color.FromRgb(124, 58, 237));
    private static readonly SolidColorBrush BrushNeonBolt   = Freeze(Color.FromRgb(56, 189, 248));
    private static readonly SolidColorBrush BrushNeonText   = Freeze(Color.FromRgb(255, 255, 255));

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
            double minL = SystemParameters.VirtualScreenLeft;
            double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60;
            double minT = SystemParameters.VirtualScreenTop;
            double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 24;
            Left = Math.Clamp(_config.WidgetX.Value, minL, Math.Max(minL, maxL));
            Top = Math.Clamp(_config.WidgetY.Value, minT, Math.Max(minT, maxT));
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
        _borderSeverity = 0;
        try
        {
            switch (themeName)
            {
                case ThemeManager.THEME_OLED:
                    PillBorder.Background = BrushOledBg;
                    PillBorder.BorderBrush = BrushOledBorder;
                    IconBolt.Foreground = BrushOledBolt;
                    TxtWatts.Foreground = BrushOledText;
                    break;

                case ThemeManager.THEME_DARK:
                    PillBorder.Background = BrushDarkBg;
                    PillBorder.BorderBrush = BrushDarkBorder;
                    IconBolt.Foreground = BrushDarkBolt;
                    TxtWatts.Foreground = BrushDarkText;
                    break;

                default: // ChromaticNeon oficial vibrante
                    PillBorder.Background = BrushNeonBg;
                    PillBorder.BorderBrush = BrushNeonBorder;
                    IconBolt.Foreground = BrushNeonBolt;
                    TxtWatts.Foreground = BrushNeonText;
                    break;
            }
        }
        catch { }
    }

    public void UpdateWatts(float watts)
    {
        TxtWatts.Text = $"{watts:F1} W";

        int nextSeverity = watts > 350f ? 2 : (watts > 180f ? 1 : 0);
        if (nextSeverity == _borderSeverity) return;

        _borderSeverity = nextSeverity;
        PillBorder.BorderBrush = nextSeverity switch
        {
            2 => BrushRedBorder,
            1 => BrushAmberBorder,
            _ => _currentTheme switch
            {
                ThemeManager.THEME_OLED => BrushOledBorder,
                ThemeManager.THEME_DARK => BrushDarkBorder,
                _ => BrushNeonBorder
            }
        };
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
