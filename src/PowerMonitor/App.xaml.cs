using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using PowerMonitor.Config;
using PowerMonitor.Data;
using PowerMonitor.Services;
using PowerMonitor.ViewModels;

namespace PowerMonitor;

public partial class App : System.Windows.Application
{
    private static Mutex? _singleInstanceMutex;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    private const int SW_RESTORE = 9;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        void LogCrash(string error)
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.log"), error); } catch { }
            try
            {
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PowerMonitor");
                Directory.CreateDirectory(local);
                File.WriteAllText(Path.Combine(local, "crash.log"), error);
            }
            catch { }
        }

        AppDomain.CurrentDomain.UnhandledException += (s, ev) =>
        {
            var ex = ev.ExceptionObject as Exception;
            LogCrash(ex?.ToString() ?? "Unknown crash");
        };
        DispatcherUnhandledException += (s, ev) =>
        {
            LogCrash(ev.Exception.ToString());
        };

        // 🇦🇷 Configurar Cultura Argentina para decimales con coma y moneda ARS
        var culture = new CultureInfo("es-AR");
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        // Asegurar que los DataBindings de WPF respeten la cultura del hilo
        try
        {
            FrameworkElement.LanguageProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));
        }
        catch { }

        // 💾 Inicializar rutas centralizadas y migrar datos previos si existen
        AppPaths.EnsureInitialized();
        var configPath = AppPaths.ConfigPath;
        var config = MonitorConfig.Load(configPath);

        // Si se invocó por línea de comandos (ej: PowerMonitor obtain W), procesar de inmediato y salir
        if (CliHandler.TryHandleArgs(e.Args, config))
        {
            Shutdown(0);
            return;
        }

        // Si se abre la GUI, ocultar la consola de inmediato para que no parpadee
        CliHandler.HideConsoleWindow();

        // ── Single Instance: Primero verificar si una instancia sana ya está corriendo ──
        if (TryRestoreExistingInstance())
        {
            Shutdown(0);
            return;
        }

        // ── Elevación a Administrador ──
        // Si no tiene privilegios de Administrador, solicitar elevación de inmediato.
        // IMPORTANTE: Se ejecuta ANTES de crear o adquirir ningún Mutex para evitar
        // condiciones de carrera entre el proceso lanzador y el proceso elevado hijo.
        if (!IsAdministrator())
        {
            try
            {
                var proc = new System.Diagnostics.ProcessStartInfo
                {
                    UseShellExecute = true,
                    WorkingDirectory = Environment.CurrentDirectory,
                    FileName = Environment.ProcessPath ?? "PowerMonitor.exe",
                    Verb = "runas",
                    Arguments = string.Join(" ", e.Args.Select(a => $"\"{a}\""))
                };
                System.Diagnostics.Process.Start(proc);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                bool isSilentStartup = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) 
                                                    || a.Equals("-t", StringComparison.OrdinalIgnoreCase)
                                                    || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
                if (!isSilentStartup)
                {
                    // El usuario canceló la elevación en el cuadro de UAC al abrir manualmente
                    System.Windows.MessageBox.Show(
                        "PowerMonitor requiere privilegios de Administrador para comunicarse con el controlador a nivel de kernel (WinRing0) y leer los sensores de consumo de hardware (Intel RAPL, AMD SMU, GPU y placa madre).\n\nSin permisos de administrador, Windows bloquea el acceso a estos registros por seguridad.",
                        "PowerMonitor - Permisos de Administrador Requeridos",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch { }
            Shutdown(0);
            return;
        }

        // Si somos el proceso elevado: limpiar cualquier proceso zombie colgado previo
        CleanupZombieProcesses();

        // Adquirir el Mutex Global de Instancia Única
        try
        {
            _singleInstanceMutex = new Mutex(true, @"Global\PowerMonitor_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                if (TryRestoreExistingInstance())
                {
                    Shutdown(0);
                    return;
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            if (TryRestoreExistingInstance())
            {
                Shutdown(0);
                return;
            }
        }
        catch { }

        // Tema oscuro para LiveCharts2
        LiveCharts.Configure(cfg => cfg.AddDarkTheme());

        // Optimizar proceso (prioridad, afinidad, EcoQoS en Win11)
        AppOptimizer.Apply(config.ProgressiveWarmupEnabled);

        var dbPath = AppPaths.DatabasePath;
        var db = new DatabaseService(dbPath);
        var vm = new MainViewModel(config, db, configPath);

        var win = new MainWindow(vm);

        // Prevenir bloqueo del apagado de Windows (Shutdown Hang < 50ms)
        SessionEnding += (s, se) =>
        {
            try { win.ForceClose(isSystemShutdown: true); } catch { }
        };

        bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) 
                                        || a.Equals("-t", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (startInTray)
        {
            win.WindowState = WindowState.Minimized;
            win.Hide();
            vm.SetWindowVisibility(false);
            win.NotifyStartedInTray();
        }
        else
        {
            win.Show();
        }
    }

    private static bool TryRestoreExistingInstance()
    {
        try
        {
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", HardwarePipeServer.PIPE_NAME, System.IO.Pipes.PipeDirection.InOut);
            client.Connect(250);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            using var reader = new StreamReader(client);
            writer.WriteLine("SHOW");
            var response = reader.ReadLine();
            if (response == "OK")
            {
                return true;
            }
        }
        catch { }

        // Fallback por Win32 si la ventana existe
        try
        {
            var hWnd = FindWindow(null, "PowerMonitor");
            if (hWnd != IntPtr.Zero)
            {
                ShowWindow(hWnd, SW_RESTORE);
                SetForegroundWindow(hWnd);
                return true;
            }
        }
        catch { }

        return false;
    }

    private static void CleanupZombieProcesses()
    {
        try
        {
            var currentPid = Environment.ProcessId;
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("PowerMonitor"))
            {
                if (proc.Id != currentPid)
                {
                    try
                    {
                        proc.Kill();
                        proc.WaitForExit(1000);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }
        base.OnExit(e);
    }
}