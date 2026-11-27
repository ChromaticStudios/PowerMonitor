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







    private const int WM_POWERBROADCAST = 0x0218;



    private const int PBT_POWERSETTINGCHANGE = 0x8013;



    private static Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6fe69556-963a-49ba-ad3e-c107031405e5");



    private static Guid GUID_MONITOR_POWER_ON = new Guid("02731015-4510-4526-99e6-9598fe1b32d0");

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT Point);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    private const uint GA_ROOT = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private const int DWMWA_CLOAKED = 14;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
        public POINT(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }








    [DllImport("user32.dll", SetLastError = true)]



    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, uint Flags);







    [StructLayout(LayoutKind.Sequential)]



    private struct POWERBROADCAST_SETTING



    {



        public Guid PowerSetting;



        public uint DataLength;



        public byte Data;



    }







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
    private readonly System.Windows.Threading.DispatcherTimer _autoHideTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private DateTime _unseenSince = DateTime.MinValue;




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



        _tray.DoubleClick += (_, _) => ShowWindow();



        _tray.BalloonTipClicked += (_, _) => ShowWindow();



        BuildTrayMenu();







        // 1. Cargar icono oficial de la app tanto en la ventana como en el NotifyIcon de la bandeja



        LoadAppAndTrayIcons();







        // 2. Aplicar Tema Visual Configurado



        try



        {



            ThemeManager.ApplyTheme(_vm.CurrentTheme, this);



        }



        catch { }







        // 3. Sincronizar autostart con Windows si está habilitado en la configuración



        try



        {



            if (_vm.AutoStartEnabled)



            {



                SystemHelper.SetAutoStart(true, _vm.StartMinimized, _vm.StartupDelaySeconds);



            }



        }



        catch { }







        // 4. Mostrar Widget en barra de tareas si está habilitado



        try



        {



            if (_vm.TaskbarWidgetEnabled)



            {



                _widgetWindow?.Show();



            }



        }



        catch { }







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







    protected override void OnSourceInitialized(EventArgs e)



    {



        base.OnSourceInitialized(e);







        _windowHandle = new WindowInteropHelper(this).Handle;



        if (_windowHandle != IntPtr.Zero)



        {



            // 1. Aplicar esquinas redondeadas nativas de Windows 11



            try



            {



                int preference = DWMWCP_ROUND;



                DwmSetWindowAttribute(_windowHandle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));



            }



            catch { }







            // 2. Registrar Atajo Global de Teclado (Ctrl + Shift + P) para alternar Mini-HUD y notificaciones de pantalla



            try



            {



                var source = HwndSource.FromHwnd(_windowHandle);



                source?.AddHook(HwndHook);



                ComponentDispatcher.ThreadFilterMessage += ComponentDispatcher_ThreadFilterMessage;



                RegisterHotKey(_windowHandle, HOTKEY_ID, MOD_CONTROL | MOD_SHIFT, VK_P);



                RegisterPowerSettingNotification(_windowHandle, ref GUID_CONSOLE_DISPLAY_STATE, 0);



                RegisterPowerSettingNotification(_windowHandle, ref GUID_MONITOR_POWER_ON, 0);



            }



            catch { }



        }



    }







    private void OnExternalShowRequested()



    {



        Dispatcher.InvokeAsync(() =>



        {



            ShowWindow();



            Topmost = true;



            Topmost = _vm.Config.AlwaysOnTop;



        });



    }







    private void MainWindow_Loaded(object sender, RoutedEventArgs e)



    {



        // Restaurar posición, tamaño y pestaña persistentes de la ventana al mostrarla



        try



        {



            if (_vm.Config.WindowX.HasValue && _vm.Config.WindowY.HasValue &&



                _vm.Config.WindowWidth.HasValue && _vm.Config.WindowHeight.HasValue)



            {



                double left = _vm.Config.WindowX.Value;



                double top = _vm.Config.WindowY.Value;



                double width = Math.Max(MinWidth, _vm.Config.WindowWidth.Value);
                double height = Math.Max(MinHeight, _vm.Config.WindowHeight.Value);

                double minLeft = SystemParameters.VirtualScreenLeft;
                double maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Math.Min(width, 200);
                double minTop = SystemParameters.VirtualScreenTop;
                double maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Math.Min(height, 120);

                Left = Math.Clamp(left, minLeft, Math.Max(minLeft, maxLeft));
                Top = Math.Clamp(top, minTop, Math.Max(minTop, maxTop));
                Width = Math.Min(width, SystemParameters.VirtualScreenWidth);
                Height = Math.Min(height, SystemParameters.VirtualScreenHeight);



            }







            if (_vm.Config.WindowMaximized)



            {



                WindowState = WindowState.Maximized;



            }







            // Pestaña inicial: Siempre Dashboard al iniciar para ver métricas y consumo en vivo de inmediato



            TabDash.IsChecked = true;



            EnsureGuiRendered();
            Activated += (_, _) => { _unseenSince = DateTime.MinValue; };
            _autoHideTimer.Tick += (_, _) => CheckAutoMinimizeWhenUnseen();
            _autoHideTimer.Start();



        }



        catch { }



    }







    private void ShowWindow()



    {
        _unseenSince = DateTime.MinValue;




        if (WindowState == WindowState.Minimized)



            WindowState = WindowState.Normal;



        Show();



        Activate();



        Focus();



        _vm.SetWindowVisibility(true);



        EnsureGuiRendered();



    }







    private void EnsureGuiRendered()



    {



        try



        {



            if (PanelDash != null && TabDash.IsChecked == true)



            {



                PanelDash.Visibility = Visibility.Visible;



            }



            ThemeManager.ApplyTheme(_vm.CurrentTheme, this);



            InvalidateVisual();



            UpdateLayout();



        }



        catch { }



    }







    private void LoadAppAndTrayIcons()



    {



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



            _tray.Visible = true;



        }



        catch (Exception ex)



        {



            System.Diagnostics.Debug.WriteLine($"[IconError] {ex.Message}");



            _tray.Icon = System.Drawing.SystemIcons.Application;



            _tray.Visible = true;



        }



    }







    public void NotifyStartedInTray()



    {



        try



        {



            _tray.ShowBalloonTip(



                3500,



                "PowerMonitor",



                "PowerMonitor está activo en segundo plano. Haz clic para abrir la ventana.",



                ToolTipIcon.Info);



        }



        catch { }



    }







    // ── Overlay / HUD Flotante ────────────────────────────────────────────────







    private void ToggleOverlay()
    {
        try
        {
            if (_overlay is null || !_overlay.IsLoaded)
            {
                _overlay = new MiniOverlayWindow(_vm);
                _overlay.Closed += (_, _) =>
                {
                    _overlay = null;
                    _vm.IsOverlayVisible = false;
                };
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
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MiniOverlay] {ex.Message}");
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







        var bgTaskItem = new ToolStripMenuItem("🤖 Modo Tarea de Fondo (Flujo Agéntico)", null, (_, _) =>



        {



            _vm.ToggleBackgroundTaskModeCommand.Execute(null);



        });







        menu.Items.Add(widgetItem);



        menu.Items.Add(rtssItem);



        menu.Items.Add(ecoItem);



        menu.Items.Add(bgTaskItem);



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



                CommitFocusedElement();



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



            bgTaskItem.Checked = _vm.IsBackgroundTaskModeActive;



            var tooltip = _vm.GetTrayTooltip();



            _tray.Text = tooltip[..Math.Min(tooltip.Length, 63)];



        };



    }







    private void TrayIcon_MouseClick(object? sender, MouseEventArgs e)



    {



        if (e.Button == MouseButtons.Left) ShowWindow();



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







        private bool IsWindowHiddenFromUser()
    {
        try
        {
            if (_windowHandle == IntPtr.Zero || !IsVisible || WindowState == WindowState.Minimized)
                return true;

            // 1. Pantalla apagada o en suspension
            if (PowerMonitor.Services.DisplayRefreshService.IsScreenOff)
                return true;

            // 2. Si la ventana esta activa / en primer plano, el usuario la esta viendo
            if (IsActive || GetForegroundWindow() == _windowHandle)
                return false;

            // 3. Ventana cloaked por virtual desktop o Windows DWM
            if (DwmGetWindowAttribute(_windowHandle, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            // 4. Test de oclusion por ventanas superpuestas (WindowFromPoint)
            if (!GetWindowRect(_windowHandle, out RECT rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                return true;

            // Probar 5 puntos estrategicos en la ventana (4 esquinas con margen de 24px y centro)
            int inset = 24;
            POINT[] testPoints =
            [
                new(rect.Left + inset, rect.Top + inset),
                new(rect.Right - inset, rect.Top + inset),
                new(rect.Left + inset, rect.Bottom - inset),
                new(rect.Right - inset, rect.Bottom - inset),
                new((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2)
            ];

            foreach (var pt in testPoints)
            {
                IntPtr hit = WindowFromPoint(pt);
                if (hit != IntPtr.Zero)
                {
                    IntPtr rootHit = GetAncestor(hit, GA_ROOT);
                    if (hit == _windowHandle || rootHit == _windowHandle)
                    {
                        // Al menos una parte de la ventana es directamente visible en el monitor del usuario
                        return false;
                    }
                }
            }

            // Todos los puntos estan cubiertos por otras ventanas
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void CheckAutoMinimizeWhenUnseen()
    {
        try
        {
            if (!_vm.Config.AutoMinimizeWhenHidden) return;

            // Solo evaluar si la ventana esta abierta y visible
            if (!IsVisible || WindowState == WindowState.Minimized || _windowHandle == IntPtr.Zero)
            {
                _unseenSince = DateTime.MinValue;
                return;
            }

            bool isHidden = IsWindowHiddenFromUser();
            if (isHidden)
            {
                if (_unseenSince == DateTime.MinValue)
                {
                    _unseenSince = DateTime.UtcNow;
                }
                else
                {
                    double thresholdMins = _vm.Config.AutoMinimizeMinutes > 0 ? _vm.Config.AutoMinimizeMinutes : 5.0;
                    if ((DateTime.UtcNow - _unseenSince).TotalMinutes >= thresholdMins)
                    {
                        _unseenSince = DateTime.MinValue;
                        EnterBackgroundMode("PowerMonitor se minimizo al area de notificacion para ahorrar memoria y CPU tras 5 minutos sin estar visible.");
                    }
                }
            }
            else
            {
                _unseenSince = DateTime.MinValue;
            }
        }
        catch { }
    }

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







    private void CommitFocusedElement()



    {



        try



        {



            var focused = System.Windows.Input.Keyboard.FocusedElement as System.Windows.UIElement;



            focused?.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));



        }



        catch { }



    }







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



            CommitFocusedElement();



            _vm.SaveSettingsCommand.Execute(null);



        }



        catch { }



    }







    public void ForceClose() => ForceClose(isSystemShutdown: false);

    public void ForceClose(bool isSystemShutdown)
    {
        if (!isSystemShutdown)
        {
            SaveWindowBounds();
        }

        _isForceClosing = true;

        HardwarePipeServer.ShowWindowRequested -= OnExternalShowRequested;
        HardwarePipeServer.CloseRequested -= OnExternalCloseRequested;

        if (_windowHandle != IntPtr.Zero)
        {
            try { UnregisterHotKey(_windowHandle, HOTKEY_ID); } catch { }
        }

        try { ComponentDispatcher.ThreadFilterMessage -= ComponentDispatcher_ThreadFilterMessage; } catch { }

        try { _widgetWindow?.Close(); } catch { }
        try { _overlay?.Close(); } catch { }

        try
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        catch { }

        _vm.Dispose(isSystemShutdown);

        if (!isSystemShutdown)
        {
            try { Close(); } catch { }
            try { System.Windows.Application.Current?.Shutdown(0); } catch { }
            try { Environment.Exit(0); } catch { }
        }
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



        else if (msg == WM_POWERBROADCAST && wParam.ToInt32() == PBT_POWERSETTINGCHANGE)



        {



            try



            {



                var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);



                if (setting.PowerSetting == GUID_CONSOLE_DISPLAY_STATE || setting.PowerSetting == GUID_MONITOR_POWER_ON)



                {



                    // 0 = Apagada/Suspension, 1 = Encendida, 2 = Atenuada



                    PowerMonitor.Services.DisplayRefreshService.DisplayPowerState = setting.Data;



                    PowerMonitor.Services.DisplayRefreshService.IsScreenOff = (setting.Data == 0);



                }



            }



            catch { }



        }



        return IntPtr.Zero;



    }







    private void ScrollViewer_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)

    {

        if (sender is System.Windows.Controls.ScrollViewer scroller)

        {

            // Scroll suave y continuo: evita que controles hijos bloqueen el desplazamiento de la página

            scroller.ScrollToVerticalOffset(scroller.VerticalOffset - (e.Delta * 0.85));

            e.Handled = true;

        }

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