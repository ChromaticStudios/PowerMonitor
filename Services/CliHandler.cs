using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using PowerMonitor.Config;
using PowerMonitor.Hardware;

namespace PowerMonitor.Services;

public static class CliHandler
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    private const int ATTACH_PARENT_PROCESS = -1;
    private const int STD_OUTPUT_HANDLE = -11;
    private const int STD_ERROR_HANDLE = -12;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleOutputCP(uint wCodePageID);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCP(uint wCodePageID);

    public static bool TryHandleArgs(string[] args, MonitorConfig config)
    {
        // 1. Si no hay argumentos:
        if (args.Length == 0)
        {
            // Si fue invocado desde CMD o PowerShell, nos acoplamos y mostramos la ayuda
            if (AttachConsole(ATTACH_PARENT_PROCESS))
            {
                AttachToParentConsole();
                PrintHelp();
                try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
                Environment.Exit(0);
                return true;
            }
            return false; // Si se abrió por doble clic desde el Explorador de Windows, abre la GUI
        }

        AttachToParentConsole();

        string first = args[0].ToLowerInvariant().TrimStart('-', '/');

        if (first is "gui" or "app" or "window" or "run" or "tray" or "t" or "minimized")
        {
            return false;
        }

        if (first is "help" or "h" or "?")
        {
            PrintHelp();
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "exit" or "close" or "stop" or "kill" or "quit")
        {
            ExecuteCloseCommand();
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "listen" or "watch" or "stream" or "live")
        {
            ExecuteListenLoop(args, config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "obtain" or "get" or "status" or "read" or "w" or "dump")
        {
            // Soporte para: powermonitor obtain realtime / live
            if (args.Length > 1 && (args[1].Equals("realtime", StringComparison.OrdinalIgnoreCase) || args[1].Equals("live", StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteListenLoop(args, config);
                try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
                Environment.Exit(0);
                return true;
            }

            ExecuteQuery(args, config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        // Si se pasó cualquier argumento desconocido con --
        if (args[0].StartsWith('-'))
        {
            ExecuteQuery(args, config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        return false;
    }

    private static void AttachToParentConsole()
    {
        try
        {
            var hStdOut = GetStdHandle(STD_OUTPUT_HANDLE);
            if (hStdOut == IntPtr.Zero || hStdOut == new IntPtr(-1))
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                hStdOut = GetStdHandle(STD_OUTPUT_HANDLE);
            }

            try
            {
                SetConsoleOutputCP(65001); // UTF-8
                SetConsoleCP(65001);
                Console.OutputEncoding = System.Text.Encoding.UTF8;
            }
            catch { }

            if (hStdOut != IntPtr.Zero && hStdOut != new IntPtr(-1))
            {
                var safeOut = new SafeFileHandle(hStdOut, ownsHandle: false);
                var fsOut = new FileStream(safeOut, FileAccess.Write);
                var writer = new StreamWriter(fsOut, System.Text.Encoding.UTF8) { AutoFlush = true };
                Console.SetOut(writer);
            }

            var hStdErr = GetStdHandle(STD_ERROR_HANDLE);
            if (hStdErr != IntPtr.Zero && hStdErr != new IntPtr(-1))
            {
                var safeErr = new SafeFileHandle(hStdErr, ownsHandle: false);
                var fsErr = new FileStream(safeErr, FileAccess.Write);
                var errWriter = new StreamWriter(fsErr, System.Text.Encoding.UTF8) { AutoFlush = true };
                Console.SetError(errWriter);
            }
        }
        catch { }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"PowerMonitor CLI - Herramienta de telemetria de consumo electrico
Uso: powermonitor [comando] [opciones]

Comandos:
  powermonitor             Muestra esta ayuda
  obtain W                 Obtiene el consumo total en Watts (ej: 79,42 W)
  obtain W --cpu           Obtiene unicamente el consumo de CPU
  obtain W --gpu           Obtiene unicamente el consumo de GPU
  obtain W --basal         Obtiene unicamente el consumo basal (RAM, placa, fans, USB)
  obtain W --disk          Obtiene unicamente el consumo de discos de almacenamiento
  obtain W --temp          Muestra temperaturas actuales de CPU y GPU
  obtain W --json          Salida en formato JSON completo
  obtain --dump            Diagnostico profundo: lista todos los componentes y sensores
  status                   Muestra una tarjeta completa formateada con todos los datos
  listen [segundos]        Monitoreo en vivo continuo (headless). Ej: powermonitor listen 1
  close, exit              Cierra la instancia activa de PowerMonitor en segundo plano
  --help, -h               Muestra esta ayuda

Modificadores:
  --raw                    Devuelve solo el valor numerico sin unidades de texto
  --card, -c               En modo listen, actualiza la tarjeta fija en pantalla
");
    }

    private static void ExecuteQuery(string[] args, MonitorConfig config)
    {
        bool isDump = args.Any(a => a.Equals("--dump", StringComparison.OrdinalIgnoreCase) || a.Equals("dump", StringComparison.OrdinalIgnoreCase));
        if (isDump)
        {
            DumpAllSensors(config);
            return;
        }

        bool isJson = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase));
        bool isRaw = args.Any(a => a.Equals("--raw", StringComparison.OrdinalIgnoreCase));
        bool isCpu = args.Any(a => a.Equals("--cpu", StringComparison.OrdinalIgnoreCase));
        bool isGpu = args.Any(a => a.Equals("--gpu", StringComparison.OrdinalIgnoreCase));
        bool isBasal = args.Any(a => a.Equals("--basal", StringComparison.OrdinalIgnoreCase));
        bool isDisk = args.Any(a => a.Equals("--disk", StringComparison.OrdinalIgnoreCase));
        bool isTemp = args.Any(a => a.Equals("--temp", StringComparison.OrdinalIgnoreCase) || a.Equals("--temperature", StringComparison.OrdinalIgnoreCase));
        bool isStatus = args.Any(a => a.Equals("status", StringComparison.OrdinalIgnoreCase)) || (args.Length == 1 && args[0].Equals("obtain", StringComparison.OrdinalIgnoreCase));

        // 1. Intentar consultar la instancia activa vía Named Pipe (0-2 ms)
        HardwarePayload? payload = TryQueryNamedPipe();

        // 2. Si no hay instancia corriendo, leer directamente el hardware
        if (payload == null)
        {
            payload = ReadHardwareDirect(config);
        }

        if (payload == null)
        {
            Console.Error.WriteLine("Error: No se pudo obtener la telemetría de hardware.");
            return;
        }

        if (isJson)
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            Console.WriteLine(JsonSerializer.Serialize(payload, options));
            return;
        }

        if (isStatus)
        {
            PrintStatusCard(payload);
            return;
        }

        if (isTemp)
        {
            string cpuT = payload.CpuTempC.HasValue ? $"{payload.CpuTempC.Value:F1}°C" : "N/D";
            string gpuT = payload.GpuTempC.HasValue ? $"{payload.GpuTempC.Value:F1}°C" : "N/D";
            if (isRaw)
                Console.WriteLine($"{payload.CpuTempC ?? 0:F1} {payload.GpuTempC ?? 0:F1}");
            else
                Console.WriteLine($"CPU: {cpuT} | GPU: {gpuT}");
            return;
        }

        if (isCpu)
        {
            float val = payload.CpuWatts ?? 0f;
            Console.WriteLine(isRaw ? $"{val:F2}" : $"{val:F2} W");
            return;
        }

        if (isGpu)
        {
            float val = payload.GpuWatts ?? 0f;
            Console.WriteLine(isRaw ? $"{val:F2}" : $"{val:F2} W");
            return;
        }

        if (isBasal)
        {
            float val = payload.BasalWatts;
            Console.WriteLine(isRaw ? $"{val:F2}" : $"{val:F2} W");
            return;
        }

        if (isDisk)
        {
            float val = payload.DiskWatts;
            Console.WriteLine(isRaw ? $"{val:F2}" : $"{val:F2} W");
            return;
        }

        // Por defecto: Consumo total
        float total = payload.TotalWatts;
        Console.WriteLine(isRaw ? $"{total:F2}" : $"{total:F2} W");
    }

    private static HardwarePayload? TryQueryNamedPipe()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", HardwarePipeServer.PIPE_NAME, PipeDirection.InOut);
            client.Connect(250); // timeout 250ms
            using var reader = new StreamReader(client);
            using var writer = new StreamWriter(client) { AutoFlush = true };

            writer.WriteLine("GET");
            string? line = reader.ReadLine();
            if (!string.IsNullOrWhiteSpace(line))
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                return JsonSerializer.Deserialize<HardwarePayload>(line, options);
            }
        }
        catch { }

        return null;
    }

    private static HardwarePayload? ReadHardwareDirect(MonitorConfig config)
    {
        try
        {
            using var reader = new HardwareReader(config);
            var snap = reader.ReadCurrentWatts();
            return new HardwarePayload
            {
                Timestamp = DateTime.Now,
                CpuName = snap.CpuModelName,
                GpuName = snap.GpuModelName,
                CpuWatts = snap.CpuWatts,
                GpuWatts = snap.GpuWatts,
                DiskWatts = snap.DiskWatts,
                BasalWatts = snap.BasalWatts,
                DramWatts = snap.BasalDetail.DramWatts,
                MotherboardWatts = snap.BasalDetail.MotherboardWatts,
                FansWatts = snap.BasalDetail.FansWatts,
                UsbWatts = snap.BasalDetail.UsbWatts,
                MiscWatts = snap.BasalDetail.MiscWatts,
                TotalWatts = snap.TotalWatts,
                CpuTempC = snap.CpuTempC,
                GpuTempC = snap.GpuTempC,
                GpuIsIgpu = snap.GpuIncludedInCpu,
                Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\d\ hh\:mm\:ss"),
                TopProcess = "N/D"
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[PowerMonitor CLI] Error al leer hardware: {ex.Message}");
            return null;
        }
    }

    private static void ExecuteListenLoop(string[] args, MonitorConfig config)
    {
        int intervalSeconds = 2;
        foreach (var arg in args.Skip(1))
        {
            if (int.TryParse(arg, out int sec) && sec >= 1)
            {
                intervalSeconds = sec;
                break;
            }
        }

        bool cardMode = args.Any(a => a.Equals("--card", StringComparison.OrdinalIgnoreCase) || a.Equals("-c", StringComparison.OrdinalIgnoreCase));

        bool running = true;
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            running = false;
        };

        Console.WriteLine("=============================================================");
        Console.WriteLine($"  PowerMonitor Live Telemetry Stream [Intervalo: {intervalSeconds}s]");
        Console.WriteLine("  Presiona Ctrl+C para detener el monitoreo.");
        Console.WriteLine("=============================================================");

        HardwareReader? directReader = null;

        try
        {
            while (running)
            {
                HardwarePayload? payload = TryQueryNamedPipe();

                if (payload == null)
                {
                    directReader ??= new HardwareReader(config);
                    var snap = directReader.ReadCurrentWatts();
                    payload = new HardwarePayload
                    {
                        Timestamp = DateTime.Now,
                        CpuName = snap.CpuModelName,
                        GpuName = snap.GpuModelName,
                        CpuWatts = snap.CpuWatts,
                        GpuWatts = snap.GpuWatts,
                        DiskWatts = snap.DiskWatts,
                        BasalWatts = snap.BasalWatts,
                        DramWatts = snap.BasalDetail.DramWatts,
                        MotherboardWatts = snap.BasalDetail.MotherboardWatts,
                        FansWatts = snap.BasalDetail.FansWatts,
                        UsbWatts = snap.BasalDetail.UsbWatts,
                        MiscWatts = snap.BasalDetail.MiscWatts,
                        TotalWatts = snap.TotalWatts,
                        CpuTempC = snap.CpuTempC,
                        GpuTempC = snap.GpuTempC,
                        GpuIsIgpu = snap.GpuIncludedInCpu,
                        Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\d\ hh\:mm\:ss"),
                        TopProcess = "N/D"
                    };
                }

                if (cardMode)
                {
                    try { Console.Clear(); } catch { }
                    PrintStatusCard(payload);
                    Console.WriteLine($"[Actualizado: {DateTime.Now:HH:mm:ss} | Intervalo: {intervalSeconds}s | Ctrl+C para salir]");
                }
                else
                {
                    string time = DateTime.Now.ToString("HH:mm:ss");
                    string cpuStr = payload.CpuWatts.HasValue ? $"{payload.CpuWatts.Value,6:F2} W" : "  N/D   ";
                    string gpuStr = payload.GpuWatts.HasValue ? $"{payload.GpuWatts.Value,6:F2} W" : "  N/D   ";
                    string cpuT = payload.CpuTempC.HasValue ? $"{payload.CpuTempC.Value:F0} C" : "-- C";
                    string gpuT = payload.GpuTempC.HasValue ? $"{payload.GpuTempC.Value:F0} C" : "-- C";

                    Console.WriteLine($"[{time}] TOTAL: {payload.TotalWatts,6:F2} W | CPU: {cpuStr} ({cpuT,-4}) | GPU: {gpuStr} ({gpuT,-4}) | Basal: {payload.BasalWatts,5:F2} W | Discos: {payload.DiskWatts,4:F2} W");
                }

                try { Console.Out.Flush(); } catch { }

                for (int i = 0; i < intervalSeconds * 10 && running; i++)
                {
                    Thread.Sleep(100);
                }
            }
        }
        finally
        {
            directReader?.Dispose();
        }

        Console.WriteLine("\n[PowerMonitor] Monitoreo detenido.");
    }

    private static void PrintStatusCard(HardwarePayload p)
    {
        string cpuT = p.CpuTempC.HasValue ? $"{p.CpuTempC.Value:F1} C" : "N/D";
        string gpuT = p.GpuTempC.HasValue ? $"{p.GpuTempC.Value:F1} C" : "N/D";

        Console.WriteLine(@"+-----------------------------------------------------------+");
        Console.WriteLine(@"|              POWERMONITOR - ESTADO HARDWARE               |");
        Console.WriteLine(@"+-----------------------------------------------------------+");
        Console.WriteLine($"|  Consumo Total : {p.TotalWatts,7:F2} W                                |");
        Console.WriteLine(@"+-----------------------------------------------------------+");
        Console.WriteLine($"|  CPU           : {p.CpuWatts ?? 0,7:F2} W   ({cpuT,-7})   [{Truncate(p.CpuName, 18),-18}] |");
        Console.WriteLine($"|  GPU           : {p.GpuWatts ?? 0,7:F2} W   ({gpuT,-7})   [{Truncate(p.GpuName, 18),-18}] |");
        Console.WriteLine($"|  Discos        : {p.DiskWatts,7:F2} W                                |");
        Console.WriteLine($"|  Basal         : {p.BasalWatts,7:F2} W                                |");
        Console.WriteLine($"|    * RAM       : {p.DramWatts,7:F2} W                                |");
        Console.WriteLine($"|    * Mother/PCH: {p.MotherboardWatts,7:F2} W                                |");
        Console.WriteLine($"|    * Fans/AIO  : {p.FansWatts,7:F2} W                                |");
        Console.WriteLine($"|    * USB       : {p.UsbWatts,7:F2} W                                |");
        Console.WriteLine($"|    * I/O Red   : {p.MiscWatts,7:F2} W                                |");
        Console.WriteLine(@"+-----------------------------------------------------------+");
    }

    private static void DumpAllSensors(MonitorConfig config)
    {
        Console.WriteLine("=== DIAGNOSTICO PROFUNDO DE SENSORES HARDWARE ===");
        try
        {
            using var reader = new HardwareReader(config);
            reader.DumpHardwareTree();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error al explorar hardware: {ex.Message}");
        }
    }

    private static void ExecuteCloseCommand()
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", HardwarePipeServer.PIPE_NAME, PipeDirection.InOut);
            pipe.Connect(1500);
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            using var reader = new StreamReader(pipe);
            writer.WriteLine("EXIT");
            var resp = reader.ReadLine();
            if (resp == "OK")
            {
                Console.WriteLine("[PowerMonitor] Instancia detenida correctamente.");
                return;
            }
        }
        catch
        {
            Console.WriteLine("[PowerMonitor] No se encontró ninguna instancia activa.");
        }
    }

    private static string Truncate(string val, int max) =>
        string.IsNullOrEmpty(val) ? "" : val.Length <= max ? val : val[..(max - 3)] + "...";
}
