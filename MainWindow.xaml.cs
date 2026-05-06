﻿﻿using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Forms;   // NotifyIcon — UseWindowsForms=true en .csproj
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PowerMonitor.Config;
using PowerMonitor.ViewModels;

namespace PowerMonitor;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly NotifyIcon _tray;
    private bool _isForceClosing = false;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Topmost reactivo
        vm.AlwaysOnTopChanged += (_, v) => Topmost = v;
        Topmost = vm.Config.AlwaysOnTop;

        // Icono: busca logo.ico junto al exe, si no encuentra usa logo.png,
        // y si tampoco existe usa el recurso embebido por defecto.
        _tray = new NotifyIcon { Visible = true };
        _tray.Text = "PowerMonitor";

        _tray.MouseClick += TrayIcon_MouseClick;
        BuildTrayMenu();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var exeDir = AppContext.BaseDirectory;
        var ico = Path.Combine(exeDir, "Power-Monitor.ico");
        var devIco = Path.Combine(exeDir, "..", "..", "..", "Power-Monitor.ico");
        var png = Path.Combine(exeDir, "Chromatic-Studios-Black.png");

        try
        {
            if (File.Exists(ico))
            {
                _tray.Icon = new System.Drawing.Icon(ico);
                this.Icon = BitmapFrame.Create(new Uri(ico, UriKind.Absolute));
                this.Icon = new BitmapImage(new Uri(ico)); // Más fiable para Taskbar
            }
            else if (File.Exists(devIco))
            {
                _tray.Icon = new System.Drawing.Icon(devIco);
                this.Icon = BitmapFrame.Create(new Uri(devIco, UriKind.Absolute));
                this.Icon = new BitmapImage(new Uri(devIco));
            }
            else if (File.Exists(png))
            {
                using var bmp = new System.Drawing.Bitmap(png);
                var hIcon = bmp.GetHicon();
                _tray.Icon = System.Drawing.Icon.FromHandle(hIcon);
                this.Icon = BitmapFrame.Create(new Uri(png, UriKind.Absolute)); // También establecer el icono de la ventana desde PNG
            }
            else
            {
                _tray.Icon = System.Drawing.SystemIcons.Application;
                this.Icon = System.Windows.Application.Current.MainWindow?.Icon; // Fallback al icono de la app si está configurado en XAML
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[IconError] {ex.Message}");
            _tray.Icon = System.Drawing.SystemIcons.Application;
            this.Icon = System.Windows.Application.Current.MainWindow?.Icon;
        }
    }

    // ── Tray ──────────────────────────────────────────────────────────────────

    private void BuildTrayMenu()
    {

        var menu = new ContextMenuStrip
        {
            AutoClose = true,
            ShowCheckMargin = true,
            ShowImageMargin = true,
            RenderMode = ToolStripRenderMode.System
        };

        // Mostrar ventana
        var openItem = new ToolStripMenuItem("📂 Abrir PowerMonitor", null, (_, _) => ShowWindow());
        menu.Items.Add(openItem);

        menu.Items.Add(new ToolStripSeparator());

        // Precisión submenu
        var precisionMenu = new ToolStripMenuItem("🎯 Cambiar Precisión de Polling");
        var precisiones = new[] { ("Bajo", AccuracyMode.Baja), ("Medio", AccuracyMode.Media), ("Alto", AccuracyMode.Alta), ("Muy Alto", AccuracyMode.MuyAlta) };
        foreach (var (nombre, modo) in precisiones)
        {
            precisionMenu.DropDownItems.Add(nombre, null, (_, _) =>
            {
                _vm.SelectedAccuracy = modo;
                _vm.SaveSettingsCommand.Execute(null);
            });
        }
        menu.Items.Add(precisionMenu);

        // Suspender submenu
        var suspendMenu = new ToolStripMenuItem("⏸️  Suspender monitoreo");
        foreach (var mins in new[] { 5, 15, 30 })
        {
            int m = mins;
            suspendMenu.DropDownItems.Add($"{m} minutos", null, (_, _) =>
                _vm.SuspendCommand.Execute(m.ToString()));
        }
        suspendMenu.DropDownItems.Add("Manual (hasta reanudar)", null, (_, _) =>
            _vm.SuspendCommand.Execute("0"));
        suspendMenu.DropDownItems.Add(new ToolStripSeparator());
        suspendMenu.DropDownItems.Add("▶ Reanudar", null, (_, _) =>
            _vm.ResumeCommand.Execute(null));
        menu.Items.Add(suspendMenu);

        menu.Items.Add(new ToolStripSeparator());

        var closeItem = new ToolStripMenuItem("❌ Cerrar PowerMonitor", null, (_, _) => ForceClose());
        menu.Items.Add(closeItem);

        _tray.ContextMenuStrip = menu;

        // Actualizar tooltip con watts actuales cada vez que se abre
        menu.Opening += (_, _) =>
            _tray.Text = _vm.GetTrayTooltip()[..Math.Min(_vm.GetTrayTooltip().Length, 63)];
    }

    private void TrayIcon_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
            ShowWindow();
    }

    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();

        // ⚡ OPTIMIZACIÓN: Notificar al VM que la ventana es visible (reanudar charts)
        _vm.SetWindowVisibility(true);
    }

    // ── Botones del titlebar ──────────────────────────────────────────────────

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Config.MinimizeToTray)
        {
            Hide();
            // ⚡ OPTIMIZACIÓN: Notificar que la ventana no es visible (pausar charts)
            _vm.SetWindowVisibility(false);
            _tray.ShowBalloonTip(
                timeout: 2000,
                tipTitle: "PowerMonitor",
                tipText: "La app sigue corriendo en la bandeja del sistema.",
                tipIcon: ToolTipIcon.Info);
        }
        else
        {
            WindowState = WindowState.Minimized;
            _vm.SetWindowVisibility(false);
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Config.MinimizeToTray)
        {
            Hide();
            _vm.SetWindowVisibility(false);
            _tray.ShowBalloonTip(
                timeout: 3000,
                tipTitle: "PowerMonitor sigue activo",
                tipText: "El monitoreo continúa en segundo plano.\nHacé clic en el ícono para volver a abrirlo.",
                tipIcon: ToolTipIcon.Info);
        }
        else
        {
            ForceClose();
        }
    }

    // ── Cerrar limpiamente ────────────────────────────────────────────────────

    /// <summary>Cierre real: destruye el tray, libera recursos y mata el proceso.</summary>
    public void ForceClose()
    {
        _isForceClosing = true;
        _tray.Visible = false;
        _tray.Dispose();
        _vm.Dispose();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Si el cierre viene del sistema (Alt+F4) y MinimizeToTray está activo,
        // interceptamos y mandamos a la bandeja en lugar de cerrar.
        if (!_isForceClosing && _vm.Config.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(
                2000, "PowerMonitor sigue activo",
                "Hacé clic en el ícono de la bandeja para volver a abrirlo.",
                ToolTipIcon.Info);
            return;
        }

        base.OnClosing(e);

        if (!_isForceClosing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _vm.Dispose();
        }
    }

    // ── Tabs ──────────────────────────────────────────────────────────────────

    private void AnimatePanel(UIElement panel)
    {
        panel.Visibility = Visibility.Visible;
        if (_vm.LowResourceMode) { panel.Opacity = 1; return; }

        // Animación combinada: fade + slide horizontal suave
        panel.Opacity = 0;
        var transform = panel.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform();
            panel.RenderTransform = transform;
        }
        transform.X = 24;

        var sb = new Storyboard();
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, panel);
        Storyboard.SetTargetProperty(fade, new PropertyPath(UIElement.OpacityProperty));
        sb.Children.Add(fade);

        var slide = new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(280))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(slide, panel);
        Storyboard.SetTargetProperty(slide, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
        sb.Children.Add(slide);
        sb.Begin();
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelDash is null) return; // guard: antes de InitializeComponent

        PanelDash.Visibility = Visibility.Collapsed;
        PanelCharts.Visibility = Visibility.Collapsed;
        PanelHistory.Visibility = Visibility.Collapsed;
        PanelConfig.Visibility = Visibility.Collapsed;

        string tabName = "Dashboard";
        if (TabDash.IsChecked == true)
        {
            AnimatePanel(PanelDash);
            tabName = "Dashboard";
        }
        else if (TabCharts.IsChecked == true)
        {
            AnimatePanel(PanelCharts);
            tabName = "Tiempo Real";
        }
        else if (TabHistory.IsChecked == true)
        {
            AnimatePanel(PanelHistory);
            tabName = "Histórico";
        }
        else if (TabConfig.IsChecked == true)
        {
            AnimatePanel(PanelConfig);
            tabName = "Configuración";
        }

        // ⚡ OPTIMIZACIÓN: Notificar al VM sobre tab actual para lazy rendering
        _vm.CurrentTab = tabName;
    }
}
