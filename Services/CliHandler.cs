using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using PowerMonitor.Config;
using PowerMonitor.Hardware;
using PowerMonitor.Services.Enterprise;

namespace PowerMonitor.Services;

public static class CliHandler
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetConsoleWindow();

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetConsoleProcessList(uint[] processList, uint processCount);

    private const int SW_HIDE = 0;

    public static void HideConsoleWindow()
    {
        try
        {
            IntPtr hWnd = GetConsoleWindow();
            if (hWnd != IntPtr.Zero)
            {
                ShowWindow(hWnd, SW_HIDE);
            }
        }
        catch { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleOutputCP(uint wCodePageID);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleCP(uint wCodePageID);

    public static bool TryHandleArgs(string[] args, MonitorConfig config)
    {
        try
        {
            SetConsoleOutputCP(65001); // UTF-8
            SetConsoleCP(65001);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch { }

        // 1. Si no hay argumentos:
        if (args.Length == 0)
        {
            uint[] procs = new uint[2];
            uint count = 0;
            try { count = GetConsoleProcessList(procs, 2); } catch { }

            // Si está corriendo dentro de una consola existente (CMD / PowerShell) o stdout está redirigido:
            if (count > 1 || Console.IsOutputRedirected)
            {
                PrintHelp();
                try { Console.Out.Flush(); } catch { }
                Environment.Exit(0);
                return true;
            }

            // Invocado por doble clic desde el Explorador de Windows:
            // Ocultamos de inmediato la consola que crea Windows para un Exe y abrimos la GUI
            HideConsoleWindow();
            return false;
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

        if (first is "client" or "agent")
        {
            ExecuteEnterpriseClient(args, config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "server" or "hub")
        {
            ExecuteEnterpriseServer(args, config);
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
            SetConsoleOutputCP(65001); // UTF-8
            SetConsoleCP(65001);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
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
  client                   Agente headless sin GUI para enviar telemetria de esta PC al servidor
                           Opciones: --server <ip:puerto> --dept <nombre> --tag <nombre> --interval <seg>
  server                   Hub central para recolectar telemetria de toda la flota en red local
                           Opciones: --port <puerto>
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

    private static void ExecuteEnterpriseClient(string[] args, MonitorConfig config)
    {
        try
        {
            string? serverHost = null;
            int? serverPort = null;
            string? dept = null;
            string? tag = null;
            int? interval = null;

            for (int i = 1; i < args.Length; i++)
            {
                var arg = args[i];
                if ((arg.Equals("--server", StringComparison.OrdinalIgnoreCase) || arg.Equals("-s", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    var val = args[++i];
                    if (val.Contains(':'))
                    {
                        var parts = val.Split(':');
                        serverHost = parts[0];
                        if (int.TryParse(parts[1], out int p)) serverPort = p;
                    }
                    else
                    {
                        serverHost = val;
                    }
                }
                else if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out int p)) serverPort = p;
                }
                else if ((arg.Equals("--dept", StringComparison.OrdinalIgnoreCase) || arg.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    dept = args[++i];
                }
                else if ((arg.Equals("--tag", StringComparison.OrdinalIgnoreCase) || arg.Equals("-t", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    tag = args[++i];
                }
                else if ((arg.Equals("--interval", StringComparison.OrdinalIgnoreCase) || arg.Equals("-i", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out int sec)) interval = sec;
                }
            }

            using var client = new EnterpriseClient(config, serverHost, serverPort, dept, tag, interval);
            
            bool running = true;
            try
            {
                Console.CancelKeyPress += (_, e) =>
                {
                    e.Cancel = true;
                    running = false;
                };
            }
            catch { }

            client.LogMessage += msg =>
            {
                Console.WriteLine(msg);
                try { Console.Out.Flush(); } catch { }
            };
            client.TelemetrySent += p =>
            {
                string time = DateTime.Now.ToString("HH:mm:ss");
                string cpuStr = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1}W" : "N/D";
                string gpuStr = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1}W" : "N/D";
                Console.WriteLine($"[{time}] [TX] {p.TotalWatts,6:F1} W (CPU: {cpuStr} | GPU: {gpuStr}) -> {p.Department}/{p.ClientTag}");
                try { Console.Out.Flush(); } catch { }
            };

            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR ENTERPRISE CLIENT - MODO AGENTE HEADLESS (0.3.0)");
            Console.WriteLine($"  Nodo: {tag ?? Environment.MachineName} | Depto: {dept ?? config.EnterpriseDepartment}");
            Console.WriteLine("  Presiona Ctrl+C para detener el agente.");
            Console.WriteLine("==========================================================================");
            try { Console.Out.Flush(); } catch { }

            client.Start();

            while (running)
            {
                Thread.Sleep(200);
            }

            client.Stop();
            Console.WriteLine("[EnterpriseClient] Agente finalizado limpiamente.");
            try { Console.Out.Flush(); } catch { }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[EnterpriseClient] Error: {ex.Message}");
            try { Console.Error.Flush(); } catch { }
        }
    }

    private static void ExecuteEnterpriseServer(string[] args, MonitorConfig config)
    {
        try
        {
            int port = config.EnterpriseServerPort;
            for (int i = 1; i < args.Length; i++)
            {
                var arg = args[i];
                if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out int p)) port = p;
                }
            }

            using var server = new EnterpriseServer(port);

            bool running = true;
            try
            {
                Console.CancelKeyPress += (_, e) =>
                {
                    e.Cancel = true;
                    running = false;
                };
            }
            catch { }

            Console.WriteLine("==========================================================================");
            Console.WriteLine($"  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA (0.3.0)");
            Console.WriteLine($"  Escuchando en TCP 0.0.0.0:{port}");
            Console.WriteLine("  Presiona Ctrl+C para detener el servidor.");
            Console.WriteLine("==========================================================================");
            try { Console.Out.Flush(); } catch { }

            server.Start();

            while (running)
            {
                try
                {
                    var nodes = server.GetNodes();
                    float totalW = server.GetTotalFleetWatts();
                    float totalKw = server.GetTotalFleetKw();
                    int onlineCount = server.GetOnlineNodesCount();
                    float costPerKwh = config.GetCurrentPrice();
                    float estCostMonth = (totalW / 1000f * 24f * 30f) * costPerKwh;

                    try { Console.Clear(); } catch { }

                    Console.WriteLine("==========================================================================");
                    Console.WriteLine($"  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA [Puerto: {port}]");
                    Console.WriteLine($"  PCs Conectadas: {onlineCount}/{nodes.Count} activas | Flota: {totalKw:F2} kW | Costo Est: ${estCostMonth:N0} ARS/mes");
                    Console.WriteLine("==========================================================================");
                    Console.WriteLine(string.Format("{0,-18} {1,-14} {2,10} {3,10} {4,10}  {5,-10}", "NODO", "DEPTO", "CPU (W)", "GPU (W)", "TOTAL (W)", "ESTADO"));
                    Console.WriteLine("--------------------------------------------------------------------------");

                    if (nodes.Count == 0)
                    {
                        Console.WriteLine("  (Esperando conexión de clientes 'powermonitor client'...)");
                    }
                    else
                    {
                        foreach (var n in nodes.OrderByDescending(x => x.IsOnline).ThenByDescending(x => x.LatestPacket.TotalWatts))
                        {
                            var p = n.LatestPacket;
                            string cpu = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1} W" : "N/D";
                            string gpu = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1} W" : "N/D";
                            string status = n.IsOnline ? "ONLINE" : "OFFLINE";
                            Console.WriteLine(string.Format("{0,-18} {1,-14} {2,10} {3,10} {4,10}  {5,-10}",
                                Truncate(n.Id, 18),
                                Truncate(p.Department, 14),
                                cpu,
                                gpu,
                                $"{p.TotalWatts:F1} W",
                                status));
                        }
                    }
                    Console.WriteLine("==========================================================================");
                    Console.WriteLine($"[Actualizado: {DateTime.Now:HH:mm:ss} | Ctrl+C para salir]");
                    try { Console.Out.Flush(); } catch { }

                    for (int i = 0; i < 15 && running; i++)
                    {
                        Thread.Sleep(100);
                    }
                }
                catch { }
            }

            server.Stop();
            Console.WriteLine("[EnterpriseServer] Servidor central detenido limpiamente.");
            try { Console.Out.Flush(); } catch { }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[EnterpriseServer] Error: {ex.Message}");
            try { Console.Error.Flush(); } catch { }
        }
    }

    private static string Truncate(string val, int max) =>
        string.IsNullOrEmpty(val) ? "" : val.Length <= max ? val : val[..(max - 3)] + "...";
}
