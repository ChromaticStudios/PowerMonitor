using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Forms;   // NotifyIcon — UseWindowsForms=true en .csproj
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

        var exeDir = AppContext.BaseDirectory;
        var ico = Path.Combine(exeDir, "logo.ico");
        var png = Path.Combine(exeDir, "logo.png");

        if (File.Exists(ico))
            _tray.Icon = new System.Drawing.Icon(ico);
        else if (File.Exists(png))
            _tray.Icon = System.Drawing.Icon.FromHandle(
                new System.Drawing.Bitmap(png).GetHicon());
        else
            _tray.Icon = System.Drawing.SystemIcons.Application;

        _tray.MouseClick += TrayIcon_MouseClick;
        BuildTrayMenu();
    }

    // ── Tray ──────────────────────────────────────────────────────────────────

    private void BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();

        // Mostrar ventana
        menu.Items.Add("Abrir PowerMonitor", null, (_, _) => ShowWindow());

        menu.Items.Add(new ToolStripSeparator());

        // Polling submenu
        var pollingMenu = new ToolStripMenuItem("Cambiar Polling");
        foreach (var mins in new[] { 1, 3, 5, 10, 30 })
        {
            int m = mins;
            pollingMenu.DropDownItems.Add($"{m} minuto(s)", null, (_, _) =>
            {
                _vm.PollingInterval = m;
                _vm.SaveSettingsCommand.Execute(null);
            });
        }
        menu.Items.Add(pollingMenu);

        // Suspender submenu
        var suspendMenu = new ToolStripMenuItem("Suspender monitoreo");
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
        menu.Items.Add("Cerrar PowerMonitor", null, (_, _) => ForceClose());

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
    }

    // ── Botones del titlebar ──────────────────────────────────────────────────

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Config.MinimizeToTray)
        {
            Hide();
            _tray.ShowBalloonTip(
                timeout: 2000,
                tipTitle: "PowerMonitor",
                tipText: "La app sigue corriendo en la bandeja del sistema.",
                tipIcon: ToolTipIcon.Info);
        }
        else
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Config.MinimizeToTray)
        {
            Hide();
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

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelDash is null) return; // guard: antes de InitializeComponent

        PanelDash.Visibility = Visibility.Collapsed;
        PanelCharts.Visibility = Visibility.Collapsed;
        PanelHistory.Visibility = Visibility.Collapsed;
        PanelConfig.Visibility = Visibility.Collapsed;

        if (TabDash.IsChecked == true) PanelDash.Visibility = Visibility.Visible;
        else if (TabCharts.IsChecked == true) PanelCharts.Visibility = Visibility.Visible;
        else if (TabHistory.IsChecked == true) PanelHistory.Visibility = Visibility.Visible;
        else if (TabConfig.IsChecked == true) PanelConfig.Visibility = Visibility.Visible;
    }
}