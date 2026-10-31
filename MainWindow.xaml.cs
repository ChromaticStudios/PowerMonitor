using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using PowerMonitor.Config;
using PowerMonitor.Helpers;
using PowerMonitor.Services;
using PowerMonitor.ViewModels;

namespace PowerMonitor;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2; // Bordes redondeados modernos estilo Windows 11
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int HOTKEY_ID = 9001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_P = 0x50;
    private const int WM_HOTKEY = 0x0312;

    private readonly MainViewModel _vm;
    private readonly NotifyIcon _tray;
    private MiniOverlayWindow? _overlay;
    private TaskbarWidgetWindow? _widgetWindow;
    private bool _isForceClosing = false;
    private IntPtr _windowHandle = IntPtr.Zero;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        vm.AlwaysOnTopChanged += (_, v) => Topmost = v;
        Topmost = vm.Config.AlwaysOnTop;

        _tray = new NotifyIcon { Visible = true };
        _tray.Text = "PowerMonitor";
        _tray.MouseClick += TrayIcon_MouseClick;
        BuildTrayMenu();

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.TotalWatts))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        var tip = _vm.GetTrayTooltip();
                        if (tip.Length > 63) tip = tip[..63];
                        _tray.Text = tip;

                        // Micro pulso dinámico en dígitos de consumo (solo cuando LowResourceMode está OFF)
                        if (!_vm.LowResourceMode && TxtTotalWatts?.RenderTransform is ScaleTransform st && TabDash.IsChecked == true)
                        {
                            var anim = new DoubleAnimation(1.018, 1.0, TimeSpan.FromMilliseconds(220))
                            {
                                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                            };
                            st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                            st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
                        }
                    }
                    catch { }
                });
            }
            else if (e.PropertyName == nameof(MainViewModel.IsSuspended))
            {
                Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        var tip = _vm.GetTrayTooltip();
                        if (tip.Length > 63) tip = tip[..63];
                        _tray.Text = tip;
                    }
                    catch { }
                });
            }
        };

        _vm.RequestToggleOverlay = ToggleOverlay;
        _vm.ShowNotificationRequested += (_, notif) =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                _tray.ShowBalloonTip(3500, notif.Title, notif.Message, notif.IsWarning ? ToolTipIcon.Warning : ToolTipIcon.Info);
            });
        };

        StateChanged += MainWindow_StateChanged;

        HardwarePipeServer.ShowWindowRequested += OnExternalShowRequested;
        HardwarePipeServer.CloseRequested += OnExternalCloseRequested;

        _widgetWindow = new TaskbarWidgetWindow(
            openMainWindow: () => Dispatcher.Invoke(ShowWindow),
            setWidgetEnabled: enabled => _vm.TaskbarWidgetEnabled = enabled,
            config: _vm.Config,
            saveConfig: () => _vm.SaveSettingsCommand.Execute(null)
        );

        _vm.WattsUpdated += watts => Dispatcher.InvokeAsync(() => _widgetWindow?.UpdateWatts(watts));
        _vm.TaskbarWidgetToggled += enabled => Dispatcher.InvokeAsync(() =>
        {
            if (enabled) _widgetWindow?.Show();
            else _widgetWindow?.Hide();
        });
        _vm.ThemeChanged += theme => Dispatcher.InvokeAsync(() =>
        {
            ThemeManager.ApplyTheme(theme, this);
            _widgetWindow?.ApplyTheme(theme);
            _overlay?.ApplyTheme(theme);
        });
    }

    private void OnExternalCloseRequested()
    {
        Dispatcher.Invoke(ForceClose);
    }

    private void OnExternalShowRequested()
    {
        Dispatcher.InvokeAsync(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            _vm.SetWindowVisibility(true);
            Activate();
            Focus();
            Topmost = true;
            Topmost = _vm.Config.AlwaysOnTop;
        });
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Restaurar posición, tamaño y pestaña persistentes de la ventana
        try
        {
            if (_vm.Config.WindowX.HasValue && _vm.Config.WindowY.HasValue &&
                _vm.Config.WindowWidth.HasValue && _vm.Config.WindowHeight.HasValue)
            {
                double left = _vm.Config.WindowX.Value;
                double top = _vm.Config.WindowY.Value;
                double width = Math.Max(MinWidth, _vm.Config.WindowWidth.Value);
                double height = Math.Max(MinHeight, _vm.Config.WindowHeight.Value);

                if (left >= SystemParameters.VirtualScreenLeft - 100 &&
                    left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
                    top >= SystemParameters.VirtualScreenTop - 100 &&
                    top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
                {
                    Left = left;
                    Top = top;
                    Width = width;
                    Height = height;
                }
            }

            if (_vm.Config.WindowMaximized)
            {
                WindowState = WindowState.Maximized;
            }

            // Pestaña inicial: Siempre Dashboard al iniciar para ver métricas y consumo en vivo de inmediato
            TabDash.IsChecked = true;
        }
        catch { }

        // Aplicar Tema Visual Configurado
        try
        {
            ThemeManager.ApplyTheme(_vm.CurrentTheme, this);
        }
        catch { }

        // Sincronizar autostart con Windows si está habilitado en la configuración
        try
        {
            if (_vm.AutoStartEnabled)
            {
                SystemHelper.SetAutoStart(true);
            }
        }
        catch { }

        // Mostrar Widget en barra de tareas si está habilitado
        try
        {
            if (_vm.TaskbarWidgetEnabled)
            {
                _widgetWindow?.Show();
            }
        }
        catch { }

        // Obtener HWND nativo de la ventana
        _windowHandle = new WindowInteropHelper(this).EnsureHandle();

        // Aplicar esquinas redondeadas nativas de Windows 11
        try
        {
            int preference = DWMWCP_ROUND;
            DwmSetWindowAttribute(_windowHandle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
        }
        catch { }

        // Registrar Atajo Global de Teclado (Ctrl + Shift + P) para alternar Mini-HUD
        try
        {
            var source = HwndSource.FromHwnd(_windowHandle);
            source?.AddHook(HwndHook);
            ComponentDispatcher.ThreadFilterMessage += ComponentDispatcher_ThreadFilterMessage;
            RegisterHotKey(_windowHandle, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, VK_P);
        }
        catch { }

        var exeDir = AppContext.BaseDirectory;

        // Buscar primero el icono oficial de la app (Power-Monitor.ico)
        var icoCandidates = new[]
        {
            Path.Combine(exeDir, "Power-Monitor.ico"),
            Path.Combine(exeDir, "Power_Monitor.ico"),
            Path.Combine(exeDir, "Power-Monitor-by-Chromatic.ico"),
            Path.GetFullPath(Path.Combine(exeDir, "..", "..", "..", "Power-Monitor.ico")),
            Path.Combine(exeDir, "Chromatic-Studios-Emblem.ico"),
            Path.Combine(exeDir, "Assets", "Chromatic-Emblem.png"),
            Path.Combine(exeDir, "Chromatic-Studios-Black.ico"),
            Path.Combine(exeDir, "Power-Monitor.jpg"),
            Path.Combine(exeDir, "Chromatic-Studios-Black.jpg")
        };

        string? foundFile = icoCandidates.FirstOrDefault(File.Exists);

        try
        {
            if (foundFile is not null)
            {
                if (foundFile.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                {
                    _tray.Icon = new System.Drawing.Icon(foundFile);
                    using var stream = File.OpenRead(foundFile);
                    var decoder = new IconBitmapDecoder(
                        stream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);
                    this.Icon = decoder.Frames
                        .OrderByDescending(f => f.PixelWidth)
                        .First();
                }
                else
                {
                    using var bmp = new System.Drawing.Bitmap(foundFile);
                    _tray.Icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
                    this.Icon = new BitmapImage(new Uri(foundFile, UriKind.Absolute));
                }
            }
            else
            {
                _tray.Icon = System.Drawing.SystemIcons.Application;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[IconError] {ex.Message}");
            _tray.Icon = System.Drawing.SystemIcons.Application;
        }
    }

    // ── Overlay / HUD Flotante ────────────────────────────────────────────────

    private void ToggleOverlay()
    {
        if (_overlay is null)
        {
            _overlay = new MiniOverlayWindow(_vm);
            _overlay.Show();
            _vm.IsOverlayVisible = true;
        }
        else if (_overlay.IsVisible)
        {
            _overlay.Hide();
            _vm.IsOverlayVisible = false;
        }
        else
        {
            _overlay.Show();
            _vm.IsOverlayVisible = true;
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

        menu.Items.Add(new ToolStripMenuItem("📂 Abrir PowerMonitor", null, (_, _) => ShowWindow()));
        menu.Items.Add(new ToolStripMenuItem("📌 Alternar Mini HUD Gamer", null, (_, _) => ToggleOverlay()));

        var widgetItem = new ToolStripMenuItem("⚡ Widget en Barra de Tareas", null, (_, _) =>
        {
            _vm.TaskbarWidgetEnabled = !_vm.TaskbarWidgetEnabled;
        });

        var rtssItem = new ToolStripMenuItem("🎮 Telemetría en Juegos (RTSS)", null, (_, _) =>
        {
            _vm.RtssOsdEnabled = !_vm.RtssOsdEnabled;
        });

        var ecoItem = new ToolStripMenuItem("🌿 Modo Eco Solar (Ahorro)", null, (_, _) =>
        {
            _vm.ToggleEcoModeCommand.Execute(null);
        });

        menu.Items.Add(widgetItem);
        menu.Items.Add(rtssItem);
        menu.Items.Add(ecoItem);
        menu.Items.Add(new ToolStripSeparator());

        var precisionMenu = new ToolStripMenuItem("🎯 Cambiar Precisión de Polling");
        var precisiones = new[] {
            ("Bajo",      AccuracyMode.Baja),
            ("Medio",     AccuracyMode.Media),
            ("Alto",      AccuracyMode.Alta),
            ("Muy Alto",  AccuracyMode.MuyAlta),
            ("Ultra (3x)", AccuracyMode.UltraAlta)
        };
        foreach (var (nombre, modo) in precisiones)
        {
            precisionMenu.DropDownItems.Add(nombre, null, (_, _) =>
            {
                _vm.SelectedAccuracy = modo;
                _vm.SaveSettingsCommand.Execute(null);
            });
        }
        menu.Items.Add(precisionMenu);

        var suspendMenu = new ToolStripMenuItem("⏸️  Suspender monitoreo");
        foreach (var mins in new[] { 5, 15, 30 })
        {
            int m = mins;
            suspendMenu.DropDownItems.Add($"{m} minutos", null,
                (_, _) => _vm.SuspendCommand.Execute(m.ToString()));
        }
        suspendMenu.DropDownItems.Add("Manual (hasta reanudar)", null,
            (_, _) => _vm.SuspendCommand.Execute("0"));
        suspendMenu.DropDownItems.Add(new ToolStripSeparator());
        suspendMenu.DropDownItems.Add("▶ Reanudar", null,
            (_, _) => _vm.ResumeCommand.Execute(null));
        menu.Items.Add(suspendMenu);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("❌ Cerrar PowerMonitor", null, (_, _) => ForceClose()));

        _tray.ContextMenuStrip = menu;

        menu.Opening += (_, _) =>
        {
            widgetItem.Checked = _vm.TaskbarWidgetEnabled;
            rtssItem.Checked = _vm.RtssOsdEnabled;
            ecoItem.Checked = _vm.IsEcoModeActive;
            var tooltip = _vm.GetTrayTooltip();
            _tray.Text = tooltip[..Math.Min(tooltip.Length, 63)];
        };
    }

    private void TrayIcon_MouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) ShowWindow();
    }

    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _vm.SetWindowVisibility(true);
    }

    [DllImport("psapi.dll")]
    private static extern int EmptyWorkingSet(IntPtr hwProc);

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            _vm.SetWindowVisibility(false);
            if (_vm.Config.MinimizeToTray)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    Hide();
                    try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }
                }, System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        else
        {
            _vm.SetWindowVisibility(true);
        }
    }

    // ── Botones titlebar ──────────────────────────────────────────────────────

    private void EnterBackgroundMode(string? message = null)
    {
        Hide();
        _vm.SetWindowVisibility(false);

        // Liberación agresiva de memoria de SkiaSharp, LiveCharts y WPF visual trees
        Task.Run(async () =>
        {
            await Task.Delay(150);
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            try
            {
                EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle);
            }
            catch { }
        });

        if (!string.IsNullOrEmpty(message))
        {
            _tray.ShowBalloonTip(2000, "PowerMonitor", message, ToolTipIcon.Info);
        }
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveWindowBounds();
        if (_vm.Config.MinimizeToTray)
        {
            EnterBackgroundMode("La app sigue corriendo en la bandeja del sistema.");
        }
        else
        {
            WindowState = WindowState.Minimized;
            _vm.SetWindowVisibility(false);
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveWindowBounds();
        if (_vm.Config.MinimizeToTray)
        {
            EnterBackgroundMode("El monitoreo continúa en segundo plano.\nHacé clic en el ícono para volver a abrirlo.");
        }
        else
        {
            ForceClose();
        }
    }

    // ── Cierre limpio ─────────────────────────────────────────────────────────

    private void SaveWindowBounds()
    {
        try
        {
            if (WindowState == WindowState.Normal)
            {
                _vm.Config.WindowX = Left;
                _vm.Config.WindowY = Top;
                _vm.Config.WindowWidth = Width;
                _vm.Config.WindowHeight = Height;
                _vm.Config.WindowMaximized = false;
            }
            else if (WindowState == WindowState.Maximized)
            {
                _vm.Config.WindowMaximized = true;
            }
            _vm.SaveSettingsCommand.Execute(null);
        }
        catch { }
    }

    public void ForceClose()
    {
        SaveWindowBounds();
        _isForceClosing = true;
        HardwarePipeServer.ShowWindowRequested -= OnExternalShowRequested;
        HardwarePipeServer.CloseRequested -= OnExternalCloseRequested;
        if (_windowHandle != IntPtr.Zero)
        {
            try { UnregisterHotKey(_windowHandle, HOTKEY_ID); } catch { }
        }
        try { ComponentDispatcher.ThreadFilterMessage -= ComponentDispatcher_ThreadFilterMessage; } catch { }
        _widgetWindow?.Close();
        _overlay?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        _vm.Dispose();
        Close();
        try { System.Windows.Application.Current?.Shutdown(0); } catch { }
        try { Environment.Exit(0); } catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveWindowBounds();
        if (!_isForceClosing && _vm.Config.MinimizeToTray)
        {
            e.Cancel = true;
            EnterBackgroundMode("El monitoreo continúa en segundo plano.\nHacé clic en el ícono para volver a abrirlo.");
            return;
        }

        base.OnClosing(e);

        if (!_isForceClosing)
        {
            HardwarePipeServer.ShowWindowRequested -= OnExternalShowRequested;
            HardwarePipeServer.CloseRequested -= OnExternalCloseRequested;
            if (_windowHandle != IntPtr.Zero)
            {
                try { UnregisterHotKey(_windowHandle, HOTKEY_ID); } catch { }
            }
            try { ComponentDispatcher.ThreadFilterMessage -= ComponentDispatcher_ThreadFilterMessage; } catch { }
            _widgetWindow?.Close();
            _overlay?.Close();
            _tray.Visible = false;
            _tray.Dispose();
            _vm.Dispose();
        }
    }

    private void ComponentDispatcher_ThreadFilterMessage(ref MSG msg, ref bool handled)
    {
        if (msg.message == WM_HOTKEY && (int)msg.wParam == HOTKEY_ID)
        {
            ToggleOverlay();
            handled = true;
        }
    }

    private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            ToggleOverlay();
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ── Tabs ──────────────────────────────────────────────────────────────────

    private void AnimatePanel(UIElement panel)
    {
        panel.Visibility = Visibility.Visible;
        if (_vm.LowResourceMode)
        {
            panel.Opacity = 1;
            if (panel.RenderTransform is TranslateTransform tt) tt.Y = 0;
            return;
        }

        // Modo animado fluido (WinUI 3 / Fluent slide + fade)
        var translate = new TranslateTransform(0, 16);
        panel.RenderTransform = translate;
        panel.Opacity = 0;

        var animOpacity = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        var animTranslate = new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
        };

        panel.BeginAnimation(OpacityProperty, animOpacity);
        translate.BeginAnimation(TranslateTransform.YProperty, animTranslate);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelDash is null) return;

        PanelDash.Visibility = Visibility.Collapsed;
        PanelCharts.Visibility = Visibility.Collapsed;
        PanelHistory.Visibility = Visibility.Collapsed;
        PanelConfig.Visibility = Visibility.Collapsed;

        string tabName = "Dashboard";
        if (TabDash.IsChecked == true) { AnimatePanel(PanelDash); tabName = "Dashboard"; }
        else if (TabCharts.IsChecked == true) { AnimatePanel(PanelCharts); tabName = "Tiempo Real"; }
        else if (TabHistory.IsChecked == true) { AnimatePanel(PanelHistory); tabName = "Histórico"; }
        else if (TabConfig.IsChecked == true) { AnimatePanel(PanelConfig); tabName = "Configuración"; }

        _vm.CurrentTab = tabName;
    }
}