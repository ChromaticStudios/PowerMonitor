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

        // 🇦🇷 Configurar Cultura Argentina para decimales con coma y moneda ARS
        var culture = new CultureInfo("es-AR");
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        var exeDir = AppContext.BaseDirectory;
        var configPath = Path.Combine(exeDir, "config.json");
        var config = MonitorConfig.Load(configPath);

        // Si se invocó por línea de comandos (ej: PowerMonitor obtain W), procesar de inmediato y salir
        if (CliHandler.TryHandleArgs(e.Args, config))
        {
            Shutdown(0);
            return;
        }

        // ── Single Instance Check ──
        // Evita abrir dos ventanas de la aplicación al mismo tiempo
        bool isAnotherInstanceRunning = false;
        try
        {
            _singleInstanceMutex = new Mutex(true, @"Global\PowerMonitor_SingleInstance_Mutex", out bool createdNew);
            isAnotherInstanceRunning = !createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            // El mutex ya existe y fue creado por un proceso elevado
            isAnotherInstanceRunning = true;
        }
        catch { }

        if (isAnotherInstanceRunning)
        {
            // Notificar a la instancia existente para que restaure su ventana
            try
            {
                using var client = new System.IO.Pipes.NamedPipeClientStream(".", HardwarePipeServer.PIPE_NAME, System.IO.Pipes.PipeDirection.InOut);
                client.Connect(300);
                using var writer = new StreamWriter(client) { AutoFlush = true };
                writer.WriteLine("SHOW");
            }
            catch
            {
                BringExistingWindowToFront();
            }

            Shutdown(0);
            return;
        }

        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        // Tema oscuro para LiveCharts2
        LiveCharts.Configure(cfg => cfg.AddDarkTheme());

        // Optimizar proceso (prioridad, afinidad, EcoQoS en Win11)
        AppOptimizer.Apply();

        // Si se abre la GUI completa y no tiene privilegios de Administrador, solicitar elevación
        if (!IsAdministrator())
        {
            try
            {
                var proc = new System.Diagnostics.ProcessStartInfo
                {
                    UseShellExecute = true,
                    WorkingDirectory = Environment.CurrentDirectory,
                    FileName = Environment.ProcessPath ?? "PowerMonitor.exe",
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(proc);
            }
            catch { }
            Shutdown(0);
            return;
        }

        var dbPath = Path.IsPathRooted(config.DatabasePath)
            ? config.DatabasePath
            : Path.Combine(exeDir, config.DatabasePath);

        var db = new DatabaseService(dbPath);
        var vm = new MainViewModel(config, db, configPath);

        var win = new MainWindow(vm);
        bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase) 
                                        || a.Equals("-t", StringComparison.OrdinalIgnoreCase)
                                        || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (startInTray)
        {
            win.WindowState = WindowState.Minimized;
            win.Hide();
            vm.SetWindowVisibility(false);
        }
        else
        {
            win.Show();
        }
    }

    private static void BringExistingWindowToFront()
    {
        try
        {
            var hWnd = FindWindow(null, "PowerMonitor");
            if (hWnd != IntPtr.Zero)
            {
                ShowWindow(hWnd, SW_RESTORE);
                SetForegroundWindow(hWnd);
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