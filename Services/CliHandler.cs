using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    private const int ATTACH_PARENT_PROCESS = -1;
    private const int STD_OUTPUT_HANDLE = -11;
    private const int STD_ERROR_HANDLE = -12;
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
        // 1. Si no hay argumentos: abrir la GUI de escritorio directamente (0 parpadeos, 0 consolas)
        if (args.Length == 0)
        {
            return false;
        }

        try
        {
            SetConsoleOutputCP(65001); // UTF-8
            SetConsoleCP(65001);
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch { }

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

        if (first is "settings" or "setup" or "options")
        {
            OpenSettingsGui(config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "config" or "cfg" or "preferences")
        {
            ExecuteConfigCommand(args, config);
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

        if (first is "rtss" or "osd")
        {
            ExecuteRtssCommand(args, config);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "update" or "upgrade" or "actualizar")
        {
            ExecuteUpdateCommand(args);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "uninstall" or "desinstalar")
        {
            ExecuteUninstallCommand(args);
            try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
            Environment.Exit(0);
            return true;
        }

        if (first is "obtain" or "get" or "get_watts" or "get-watts" or "watts" or "all" or "info" or "summary" or "status" or "read" or "w" or "dump" or "battery" or "bat" or "bateria" or "solar" or "sol")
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

        if (first is "weather" or "clima")
        {
            ExecuteWeatherCommand(args, config);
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
            // Si stdout está redirigido (pipes, IA sandbox, PowerShell Out-String, > archivo),
            // NO invocar AttachConsole porque sobreescribiría el handle del pipe conectado.
            if (Console.IsOutputRedirected)
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
                return;
            }

            if (AttachConsole(ATTACH_PARENT_PROCESS))
            {
                SetConsoleOutputCP(65001); // UTF-8
                SetConsoleCP(65001);
                Console.OutputEncoding = System.Text.Encoding.UTF8;

                IntPtr stdOut = GetStdHandle(STD_OUTPUT_HANDLE);
                if (stdOut != IntPtr.Zero && stdOut != new IntPtr(-1))
                {
                    var safeOut = new SafeFileHandle(stdOut, false);
                    var fsOut = new FileStream(safeOut, FileAccess.Write);
                    var writer = new StreamWriter(fsOut, System.Text.Encoding.UTF8) { AutoFlush = true };
                    Console.SetOut(writer);
                }

                IntPtr stdErr = GetStdHandle(STD_ERROR_HANDLE);
                if (stdErr != IntPtr.Zero && stdErr != new IntPtr(-1))
                {
                    var safeErr = new SafeFileHandle(stdErr, false);
                    var fsErr = new FileStream(safeErr, FileAccess.Write);
                    var writerErr = new StreamWriter(fsErr, System.Text.Encoding.UTF8) { AutoFlush = true };
                    Console.SetError(writerErr);
                }
            }
        }
        catch { }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"PowerMonitor CLI - Herramienta de telemetria electrica, solar y bateria
Uso: powermonitor-cli [comando] [opciones]

Comandos basicos:
  powermonitor-cli         Muestra esta ayuda (sin requerir UAC / Admin)
  obtain W                 Obtiene el consumo total en Watts (ej: 79,42 W)
  obtain W --cpu           Obtiene unicamente el consumo de CPU
  obtain W --gpu           Obtiene unicamente el consumo de GPU
  obtain W --basal         Obtiene unicamente el consumo basal (RAM, placa, fans, USB)
  obtain W --disk          Obtiene unicamente el consumo de discos de almacenamiento
  obtain W --temp          Muestra temperaturas actuales de CPU y GPU
  battery                  Muestra cuanta bateria queda (%, Wh) y tiempo aprox restante
  solar                    Muestra estado solar, generacion (W), clima y autonomia
  battery --json           JSON enfocado en bateria restante, tiempo aprox y modo solar
  obtain W --json          Salida en formato JSON completo (hardware + solar + bateria)
  obtain --dump            Diagnostico profundo: lista todos los componentes y sensores
  status                   Muestra una tarjeta completa formateada (hardware + solar + bateria)
  weather [modo]           Consulta o fija clima manual: auto | clear | cloudy | rain | storm
  listen [segundos]        Monitoreo en vivo continuo (headless). Ej: powermonitor-cli listen 1
  close, exit              Cierra la instancia activa de PowerMonitor en segundo plano
  --help, -h               Muestra esta ayuda

API Local para IA, Sandboxes y Scripts (sin permisos de Administrador):
  HTTP REST API            http://127.0.0.1:52415/api/battery  (Solo bateria y tiempo aprox)
                           http://127.0.0.1:52415/api/solar    (Generacion solar y clima)
                           http://127.0.0.1:52415/api/status   (Telemetria JSON completa)
  Named Pipe Windows       \\.\pipe\PowerMonitor-Hardware      (Enviar 'GET\n' o 'BATTERY\n')

Configuracion y Preferencias:
  settings, setup          Abre la interfaz visual (GUI) para configurar tarifas, horas y CLI
  config [opciones]        Muestra o modifica la configuracion actual en config.json
                           Ej: powermonitor-cli config --price 120 --hours 8 --view compact
  update [ruta_msi]        Aplica una actualizacion silenciosa o interactiva desde .msi
  uninstall [--purge-data] Abre el desinstalador o desinstala silenciosamente con purga de datos

Modificadores:
  --json                   Devuelve la salida estructurada en JSON
  --raw                    Devuelve solo valores numericos limpios (sin unidades)
  --battery, --solar       Filtra salida solo a estado solar y autonomia de bateria
  --card, -c               En modo listen, actualiza la tarjeta fija en pantalla
");
    }

    private static void ExecuteWeatherCommand(string[] args, MonitorConfig config)
    {
        if (args.Length > 1)
        {
            string rawMode = args[1].Trim().ToLowerInvariant();
            string? mapped = rawMode switch
            {
                "auto" or "automatico" => "Auto",
                "clear" or "sol" or "despejado" or "sunny" => "Clear",
                "partly" or "partlycloudy" or "parcial" => "PartlyCloudy",
                "cloudy" or "nublado" or "clouds" => "Cloudy",
                "rain" or "lluvia" or "lloviendo" => "Rain",
                "storm" or "tormenta" => "Storm",
                _ => null
            };
            if (mapped != null)
            {
                config.ManualWeatherCondition = mapped;
                config.Save(AppPaths.ConfigPath);
                var eff = WeatherAlertService.GetEffectiveWeather(config, null);
                Console.WriteLine($"[PowerMonitor] Clima solar fijado en: {eff.BadgeText} (Factor solar: {eff.SolarGenerationFactor:P0})");
                return;
            }
        }

        var payload = TryQueryNamedPipe();
        if (payload != null && !string.IsNullOrEmpty(payload.WeatherCondition))
        {
            Console.WriteLine($"Clima actual: {payload.WeatherCondition} | Factor solar: {payload.WeatherSolarFactor:P0}");
        }
        else
        {
            var eff = WeatherAlertService.GetEffectiveWeather(config, null);
            Console.WriteLine($"Clima configurado: {eff.BadgeText} ({eff.Description}) | Factor solar: {eff.SolarGenerationFactor:P0}");
        }
    }

    public static void ExecuteQuery(string[] args, MonitorConfig config)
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
        bool isBatteryOrSolar = args.Any(a =>
            a.Equals("battery", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("bat", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("bateria", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("solar", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("sol", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--battery", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--bat", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--solar", StringComparison.OrdinalIgnoreCase));
        bool isStatus = args.Any(a =>
            a.Equals("status", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("get_watts", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("get-watts", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("watts", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("all", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("info", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("summary", StringComparison.OrdinalIgnoreCase)) || (args.Length == 1 && args[0].Equals("obtain", StringComparison.OrdinalIgnoreCase));

        // 1. Intentar consultar la instancia activa vía Named Pipe (0-2 ms, funciona sin permisos de Administrador)
        HardwarePayload? payload = TryQueryNamedPipe();

        // 2. Si no hay instancia GUI corriendo, intentar leer hardware directo (o fallback solar desde config si no es Admin)
        if (payload == null)
        {
            payload = ReadHardwareDirect(config) ?? BuildSolarFallbackPayload(config);
        }

        if (payload == null)
        {
            Console.Error.WriteLine("Error: No se pudo obtener la telemetría de hardware.");
            return;
        }

        if (isBatteryOrSolar)
        {
            if (isJson)
            {
                var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                Console.WriteLine(JsonSerializer.Serialize(BatteryStatusPayload.FromHardware(payload), options));
                return;
            }

            if (!payload.SolarEnabled)
            {
                if (isRaw) Console.WriteLine("0 -1");
                else Console.WriteLine("Modo Solar desactivado en la configuración actual.");
                return;
            }

            if (isRaw)
            {
                Console.WriteLine($"{payload.BatteryPercent ?? 0f:F1} {payload.EstimatedRemainingHours ?? -1f:F2}");
                return;
            }

            string genStr = payload.SolarGenerationWatts.HasValue ? $"{payload.SolarGenerationWatts.Value:F0} W" : "0 W";
            string weatherStr = !string.IsNullOrWhiteSpace(payload.WeatherCondition) ? payload.WeatherCondition : "Normal";
            Console.WriteLine(
                $"Batería: {payload.BatteryPercent ?? 0f:F1}% ({payload.BatteryRemainingWh ?? 0f:F0} / {payload.BatteryTotalWh ?? 0f:F0} Wh) | " +
                $"Tiempo aprox: {payload.BatteryAutonomyDisplay} | " +
                $"Solar: {genStr} ({weatherStr}) | " +
                $"Balance: {payload.SolarBalanceDisplay}");
            return;
        }

        if (isJson)
        {
            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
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

    public static HardwarePayload? TryQueryNamedPipe()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", HardwarePipeServer.PIPE_NAME, PipeDirection.InOut);
            client.Connect(250); // timeout 250ms
            using var reader = new StreamReader(client);
            using var writer = new StreamWriter(client) { AutoFlush = true };

            writer.WriteLine("GET");
            string? line = reader.ReadLine();
            if (!string.IsNullOrWhiteSpace(line) && !line.Contains("\"status\":\"disabled\"", StringComparison.OrdinalIgnoreCase))
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var payload = JsonSerializer.Deserialize<HardwarePayload>(line, options);
                if (payload != null && (payload.Timestamp != default || payload.TotalWatts > 0 || !string.IsNullOrWhiteSpace(payload.CpuName)))
                    return payload;
            }
        }
        catch { }

        return null;
    }

    public static HardwarePayload? BuildSolarFallbackPayload(MonitorConfig config, float fallbackWatts = 60f)
    {
        if (!config.SolarEnabled) return null;
        var effWeather = WeatherAlertService.GetEffectiveWeather(config, null);
        var solar = SolarBatteryService.Evaluate(
            config,
            fallbackWatts,
            config.GetPsuFactor(),
            0f,
            0f,
            0f,
            null,
            null,
            effWeather.SolarGenerationFactor,
            effWeather.BadgeText);

        var p = new HardwarePayload
        {
            Timestamp = DateTime.Now,
            TotalWatts = fallbackWatts,
            Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\d\ hh\:mm\:ss"),
            TopProcess = "N/D"
        };
        HardwarePipeServer.PopulateSolarFields(p, solar, effWeather);
        return p;
    }

    private static HardwarePayload? ReadHardwareDirect(MonitorConfig config)
    {
        try
        {
            using var reader = new HardwareReader(config);
            var snap = reader.ReadCurrentWatts();
            var p = new HardwarePayload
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
            var effWeather = WeatherAlertService.GetEffectiveWeather(config, null);
            var solar = SolarBatteryService.Evaluate(
                config, snap.TotalWatts, config.GetPsuFactor(), 0f, 0f, 0f, null, null,
                effWeather.SolarGenerationFactor, effWeather.BadgeText);
            HardwarePipeServer.PopulateSolarFields(p, solar, effWeather);
            return p;
        }
        catch
        {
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
        if (p.MonitorWatts > 0f)
            Console.WriteLine($"|    * Monitor   : {p.MonitorWatts,7:F2} W                                |");
        if (!string.IsNullOrWhiteSpace(p.TopProcess))
            Console.WriteLine($"|  Proceso Top   : {Truncate(p.TopProcess, 38),-38} |");
        if (p.SolarEnabled)
        {
            Console.WriteLine(@"+-----------------------------------------------------------+");
            Console.WriteLine(@"|                MODO SOLAR Y AUTONOMIA BATERIA             |");
            Console.WriteLine(@"+-----------------------------------------------------------+");
            Console.WriteLine($"|  Bateria Rest. : {p.BatteryPercent ?? 0,5:F1}% ({p.BatteryRemainingWh ?? 0:F0} / {p.BatteryTotalWh ?? 0:F0} Wh)");
            Console.WriteLine($"|  Tiempo Aprox. : {p.BatteryAutonomyDisplay}");
            Console.WriteLine($"|  Generacion PV : {p.SolarGenerationWatts ?? 0,6:F0} W  ({p.SolarBalanceDisplay})");
            if (!string.IsNullOrWhiteSpace(p.WeatherCondition))
            {
                Console.WriteLine($"|  Clima Solar   : {p.WeatherCondition} (Factor: {p.WeatherSolarFactor:P0})");
            }
        }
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

    private static void ExecuteRtssCommand(string[] args, MonitorConfig config)
    {
        using var rtss = new RtssService();
        if (args.Any(a => a.Equals("--clear", StringComparison.OrdinalIgnoreCase) || a.Equals("-c", StringComparison.OrdinalIgnoreCase)))
        {
            rtss.ClearOsd();
            Console.WriteLine("[RTSS] OSD de PowerMonitor limpiado y removido de la pantalla.");
            return;
        }

        var payload = TryQueryNamedPipe() ?? ReadHardwareDirect(config);
        float totalWatts = payload?.TotalWatts ?? 50f;
        float? cpuWatts = payload?.CpuWatts;
        float? gpuWatts = payload?.GpuWatts;
        float? cpuTempC = payload?.CpuTempC;
        float? gpuTempC = payload?.GpuTempC;

        float? basalWatts = payload?.BasalWatts;

        bool ok = rtss.UpdateOsd(totalWatts, cpuWatts, gpuWatts, cpuTempC, gpuTempC, basalWatts, config);
        if (ok)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("[RTSS] Telemetría enviada con éxito a RivaTuner Statistics Server (RTSS).");
            Console.ResetColor();
            Console.WriteLine($"  * Watts Totales : {totalWatts:F1} W");
            Console.WriteLine($"  * CPU           : {(cpuWatts.HasValue ? $"{cpuWatts.Value:F1} W" : "-")}{(cpuTempC.HasValue ? $" ({cpuTempC.Value:F1} °C)" : "")}");
            Console.WriteLine($"  * GPU           : {(gpuWatts.HasValue ? $"{gpuWatts.Value:F1} W" : "-")}{(gpuTempC.HasValue ? $" ({gpuTempC.Value:F1} °C)" : "")}");
            if (rtss.CurrentGamingMetrics.IsActive)
            {
                Console.WriteLine($"  * Juego Activo  : {rtss.CurrentGamingMetrics.GameName} ({rtss.CurrentGamingMetrics.Fps:F0} FPS)");
                Console.WriteLine($"  * Eficiencia    : {rtss.CurrentGamingMetrics.FpsPerWatt:F2} Frames/Watt");
            }

            string osdText = RtssService.BuildOsdText(totalWatts, cpuWatts, gpuWatts, cpuTempC, gpuTempC, basalWatts, rtss.CurrentGamingMetrics, config);
            Console.WriteLine("\n  [Texto OSD Proyectado]:");
            foreach (var line in RtssService.StripRtssTags(osdText).Split('\n'))
            {
                Console.WriteLine($"    {line}");
            }
            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine("Nota: Juegos con Anti-Cheat como Roblox (Hyperion) o Valorant (Vanguard) bloquean la inyección");
            Console.WriteLine("de RTSS para evitar trampas. Para ver el consumo en Roblox u otros juegos protegidos,");
            Console.WriteLine("usá el Mini-HUD flotante nativo de PowerMonitor con el atajo: [Ctrl + Shift + P],");
            Console.WriteLine("o abrí DesktopOverlayHost.exe de RTSS para renderizar el OSD en modo escritorio.");
            Console.ResetColor();
        }
        else
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[RTSS] No se pudo conectar con RivaTuner Statistics Server.");
            Console.ResetColor();
            Console.WriteLine("Asegurate de que RTSS (RivaTuner Statistics Server) esté abierto en segundo plano.");
        }
    }

    private static void PrintClientHelp()
    {
        Console.WriteLine(@"PowerMonitor Enterprise Client (0.3.0) - Agente Headless de Telemetría
Uso:
  powermonitor client [servidor|:puerto] [opciones]

Ejemplos:
  powermonitor client                          (Conecta a servidor en esta misma PC: 127.0.0.1:52400)
  powermonitor client :52401                   (Conecta a servidor local en puerto 52401)
  powermonitor client 52401                    (Conecta a servidor local en puerto 52401)
  powermonitor client 192.168.101.6            (Conecta a servidor en la red local LAN)
  powermonitor client 192.168.101.6:52401      (Conecta a IP y puerto específico)
  powermonitor client 26.157.45.163            (Conecta a servidor por Radmin VPN o Tailscale)
  powermonitor client :52400 --dept ""Render"" --tag ""PC-01""

Opciones:
  [servidor|:puerto]       IP o puerto del servidor (opcional, por defecto: 127.0.0.1:52400)
  --server, -s <host>      Host o IP alternativo del servidor
  --port, -p <puerto>      Puerto del servidor si no se indicó en la IP (por defecto: 52400)
  --dept, -d <nombre>      Departamento o área (ej: 'Render', 'Oficina', 'Gaming')
  --tag, -t <nombre>       Etiqueta de la PC (por defecto: nombre de la PC de Windows)
  --interval, -i <seg>     Frecuencia de envío de métricas en segundos (por defecto: 2s)
  --help, -h               Muestra esta ayuda
");
    }

    private static void PrintServerHelp()
    {
        Console.WriteLine(@"PowerMonitor Enterprise Server (0.3.0) - Hub Central de Flota
Uso:
  powermonitor server [puerto] [opciones]

Ejemplos:
  powermonitor server                          (Inicia en puerto 52400)
  powermonitor server 52401                    (Inicia en puerto alternativo 52401)
  powermonitor server --compact                (Muestra solo Nodo, Total W y Estado)
  powermonitor server --detailed               (Muestra Promedios y Máximos por nodo)
  powermonitor server --minimal                (Muestra solo resumen general de flota)
  powermonitor server --top 20                 (Limita la vista a los 20 nodos de mayor consumo)
  powermonitor server --dept ""Render""          (Filtra nodos del departamento Render)

Opciones:
  [puerto]                 Puerto TCP a escuchar (por defecto: 52400)
  --port, -p <puerto>      Puerto TCP alternativo
  --full, -f               Modo de tabla completo (Nodo, Depto, CPU, GPU, Total)
  --compact, -c            Modo compacto (Nodo, Total W, Estado)
  --detailed, -d           Modo detallado (incluye Promedios y Máximos)
  --minimal, -m            Modo minimalista (solo resumen global en kW y por departamento)
  --top, -n <numero>       Limita la cantidad de nodos mostrados en pantalla (ideal para +1000 PCs)
  --dept, --filter <texto> Filtra nodos por nombre de departamento
  --help, -h               Muestra esta ayuda
");
    }

    private static string SanitizeArg(string val) =>
        string.IsNullOrEmpty(val) ? "" : val.Trim('}', '{', '"', '\'', ' ', ';', ',');

    private static void ParseHostAndPort(string val, ref string host, ref int port)
    {
        if (string.IsNullOrWhiteSpace(val)) return;
        val = SanitizeArg(val);
        if (val.StartsWith(':'))
        {
            if (int.TryParse(val[1..].Trim(), out int pOnly) && pOnly > 0) port = pOnly;
            return;
        }
        if (int.TryParse(val, out int purePort) && purePort > 0 && purePort <= 65535)
        {
            port = purePort;
            return;
        }
        int colonIdx = val.LastIndexOf(':');
        if (colonIdx > 0 && colonIdx < val.Length - 1 && int.TryParse(val[(colonIdx + 1)..], out int p))
        {
            host = val[..colonIdx].Trim();
            port = p;
        }
        else
        {
            host = val.Trim();
        }
    }

    private static void OpenSettingsGui(MonitorConfig config)
    {
        try
        {
            var win = new SettingsWindow(config);
            bool? res = win.ShowDialog();
            if (res == true)
            {
                Console.WriteLine("[Settings] Configuración guardada correctamente en config.json.");
            }
            else
            {
                Console.WriteLine("[Settings] Ventana cerrada sin guardar cambios.");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Settings] Error al abrir la interfaz gráfica: {ex.Message}");
        }
    }

    private static void ExecuteConfigCommand(string[] args, MonitorConfig config)
    {
        if (args.Any(a => a.Equals("--gui", StringComparison.OrdinalIgnoreCase)))
        {
            OpenSettingsGui(config);
            return;
        }

        if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) || a.Equals("-h", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine(@"PowerMonitor Config - Gestion de configuracion y tarifas
Uso:
  powermonitor config [opciones]
  powermonitor settings (Abre la interfaz visual)

Opciones:
  --price <num>            Precio de la tarifa por kWh (ej: --price 120.5)
  --currency <simbolo>     Simbolo de moneda (ej: --currency ARS, --currency USD)
  --hours <num>            Horas de uso diario estimadas para calculo mensual (ej: --hours 8 o 24)
  --days <num>             Dias de uso al mes para calculo mensual (ej: --days 22 o 30)
  --view <modo>            Modo de tabla del servidor: full, compact, detailed, minimal
  --avg <true|false>       Mostrar columnas de promedio en terminal
  --gui                    Abre la ventana visual de configuracion
  --help, -h               Muestra esta ayuda
");
            return;
        }

        bool modified = false;

        for (int i = 1; i < args.Length; i++)
        {
            var arg = SanitizeArg(args[i]);
            if ((arg.Equals("--price", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]).Replace(',', '.');
                if (float.TryParse(val, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float pr))
                {
                    config.PricePerKwh = Math.Max(0, pr);
                    modified = true;
                }
            }
            else if ((arg.Equals("--currency", StringComparison.OrdinalIgnoreCase) || arg.Equals("-c", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                config.CurrencySymbol = SanitizeArg(args[++i]);
                modified = true;
            }
            else if ((arg.Equals("--hours", StringComparison.OrdinalIgnoreCase) || arg.Equals("-h", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]).Replace(',', '.');
                if (float.TryParse(val, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float hr))
                {
                    config.DailyUsageHours = Math.Clamp(hr, 1f, 24f);
                    modified = true;
                }
            }
            else if ((arg.Equals("--days", StringComparison.OrdinalIgnoreCase) || arg.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]);
                if (int.TryParse(val, out int dy))
                {
                    config.MonthlyUsageDays = Math.Clamp(dy, 1, 31);
                    modified = true;
                }
            }
            else if ((arg.Equals("--view", StringComparison.OrdinalIgnoreCase) || arg.Equals("-v", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]);
                if (val.Equals("compact", StringComparison.OrdinalIgnoreCase)) config.CliServerViewMode = "Compact";
                else if (val.Equals("detailed", StringComparison.OrdinalIgnoreCase)) config.CliServerViewMode = "Detailed";
                else if (val.Equals("minimal", StringComparison.OrdinalIgnoreCase)) config.CliServerViewMode = "Minimal";
                else config.CliServerViewMode = "Full";
                modified = true;
            }
            else if (arg.Equals("--avg", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]);
                if (bool.TryParse(val, out bool avg))
                {
                    config.CliShowAverages = avg;
                    modified = true;
                }
            }
            else if (arg.Equals("--psu", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var val = SanitizeArg(args[++i]).ToLowerInvariant();
                if (val.Contains("white") || val.Contains("comun") || val.Contains("común") || val.Contains("standard") || val == "80")
                {
                    config.PsuEfficiency = PsuEfficiency.PlusWhite;
                    config.CustomPsuEfficiencyPercent = null;
                    modified = true;
                }
                else if (val.Contains("bronze")) { config.PsuEfficiency = PsuEfficiency.PlusBronze; config.CustomPsuEfficiencyPercent = null; modified = true; }
                else if (val.Contains("silver")) { config.PsuEfficiency = PsuEfficiency.PlusSilver; config.CustomPsuEfficiencyPercent = null; modified = true; }
                else if (val.Contains("gold")) { config.PsuEfficiency = PsuEfficiency.PlusGold; config.CustomPsuEfficiencyPercent = null; modified = true; }
                else if (val.Contains("plat")) { config.PsuEfficiency = PsuEfficiency.PlusPlatinum; config.CustomPsuEfficiencyPercent = null; modified = true; }
                else if (val.Contains("titan")) { config.PsuEfficiency = PsuEfficiency.PlusTitanium; config.CustomPsuEfficiencyPercent = null; modified = true; }
                else if (val.Contains("gen"))
                {
                    var cleanGen = val.Replace("generica", "").Replace("genérica", "").Replace("generic", "").Replace(":", "").Replace("=", "").Replace("%", "").Trim();
                    if (float.TryParse(cleanGen.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float gp) && gp >= 40 && gp <= 100)
                    {
                        config.PsuEfficiency = PsuEfficiency.Generic;
                        config.CustomPsuEfficiencyPercent = gp;
                    }
                    else
                    {
                        config.PsuEfficiency = PsuEfficiency.Generic;
                        config.CustomPsuEfficiencyPercent = null;
                    }
                    modified = true;
                }
                else if (val == "none" || val == "ideal" || val == "0" || val == "100")
                {
                    config.PsuEfficiency = PsuEfficiency.None;
                    config.CustomPsuEfficiencyPercent = null;
                    modified = true;
                }
                else
                {
                    var clean = val.Replace("%", "").Replace(',', '.');
                    if (float.TryParse(clean, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float pct) && pct >= 40 && pct <= 100)
                    {
                        config.CustomPsuEfficiencyPercent = pct;
                        modified = true;
                    }
                }
            }
        }

        if (modified)
        {
            config.Save(AppPaths.ConfigPath);
            Console.WriteLine("[Config] Configuración actualizada y guardada correctamente en config.json.");
            Console.WriteLine();
        }

        PrintConfigCard(config);
    }

    private static void PrintConfigCard(MonitorConfig config)
    {
        string currency = string.IsNullOrWhiteSpace(config.CurrencySymbol) ? "ARS" : config.CurrencySymbol;
        Console.WriteLine(@"==========================================================================
  POWERMONITOR - CONFIGURACIÓN ACTUAL (config.json)
==========================================================================");
        Console.WriteLine($"  Tarifa Eléctrica y Horas de Uso:");
        Console.WriteLine($"    * Precio por kWh        : ${config.PricePerKwh:F2} {currency}");
        Console.WriteLine($"    * Horas de uso por día  : {config.DailyUsageHours:F1} horas");
        Console.WriteLine($"    * Días de uso al mes    : {config.MonthlyUsageDays} días");
        Console.WriteLine($"    * Eficiencia fuente PSU : {config.GetPsuEfficiencyDisplay()}");
        Console.WriteLine($"    * Subsidio escalonado   : {(config.UseTieredPricing ? $"Activo (Tope: {config.Tier1ThresholdKwh:F0} kWh)" : "Desactivado")}");
        Console.WriteLine();
        Console.WriteLine($"  Terminal CLI y Servidor Enterprise:");
        Console.WriteLine($"    * Modo de tabla servidor: {config.CliServerViewMode}");
        Console.WriteLine($"    * Mostrar promedios     : {(config.CliShowAverages ? "Sí" : "No")}");
        Console.WriteLine();
        Console.WriteLine($"  Ruta de almacenamiento:");
        Console.WriteLine($"    {AppPaths.ConfigPath}");
        Console.WriteLine(@"==========================================================================
  Tip: Para abrir la interfaz visual, ejecuta: powermonitor settings
  Tip: Para modificar valores: powermonitor config --price 120 --hours 8 --view compact
==========================================================================");
    }

    private static void ExecuteEnterpriseClient(string[] args, MonitorConfig config)
    {
        if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("help", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("/?", StringComparison.OrdinalIgnoreCase)))
        {
            PrintClientHelp();
            return;
        }

        try
        {
            string serverHost = "127.0.0.1";
            int serverPort = config.EnterpriseServerPort > 0 ? config.EnterpriseServerPort : 52400;
            string? dept = null;
            string? tag = null;
            int? interval = null;

            int i = 1;
            // Si el primer argumento no empieza con '-' o '/', se interpreta como la dirección posicional del servidor
            if (i < args.Length && !args[i].StartsWith('-') && !args[i].StartsWith('/'))
            {
                ParseHostAndPort(args[i], ref serverHost, ref serverPort);
                i++;
            }

            for (; i < args.Length; i++)
            {
                var arg = SanitizeArg(args[i]);
                if ((arg.Equals("--server", StringComparison.OrdinalIgnoreCase) || arg.Equals("-s", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    ParseHostAndPort(args[++i], ref serverHost, ref serverPort);
                }
                else if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    var val = SanitizeArg(args[++i]);
                    if (int.TryParse(val, out int p)) serverPort = p;
                }
                else if ((arg.Equals("--dept", StringComparison.OrdinalIgnoreCase) || arg.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    dept = SanitizeArg(args[++i]);
                }
                else if ((arg.Equals("--tag", StringComparison.OrdinalIgnoreCase) || arg.Equals("-t", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    tag = SanitizeArg(args[++i]);
                }
                else if ((arg.Equals("--interval", StringComparison.OrdinalIgnoreCase) || arg.Equals("-i", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    var val = SanitizeArg(args[++i]);
                    if (int.TryParse(val, out int sec)) interval = Math.Max(1, sec);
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
            double sumClientWatts = 0;
            long clientPackets = 0;
            client.TelemetrySent += p =>
            {
                sumClientWatts += p.TotalWatts;
                clientPackets++;
                float avgClient = (float)(sumClientWatts / clientPackets);
                string time = DateTime.Now.ToString("HH:mm:ss");
                string cpuStr = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1}W" : "N/D";
                string gpuStr = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1}W" : "N/D";
                Console.WriteLine($"[{time}] [TX] {p.TotalWatts,6:F1} W (Prom: {avgClient:F1} W | CPU: {cpuStr} | GPU: {gpuStr}) -> {p.Department}/{p.ClientTag}");
                try { Console.Out.Flush(); } catch { }
            };

            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR ENTERPRISE CLIENT - MODO AGENTE HEADLESS (0.3.0)");
            Console.WriteLine($"  Nodo: {tag ?? Environment.MachineName} | Depto: {dept ?? config.EnterpriseDepartment}");
            Console.WriteLine($"  Destino Servidor: {serverHost}:{serverPort}");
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
        if (args.Any(a => a.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("help", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("/?", StringComparison.OrdinalIgnoreCase)))
        {
            PrintServerHelp();
            return;
        }

        int port = config.EnterpriseServerPort > 0 ? config.EnterpriseServerPort : 52400;

        int idx = 1;
        // Si el primer argumento no empieza con '-' o '/', se interpreta como el puerto posicional
        if (idx < args.Length && !args[idx].StartsWith('-') && !args[idx].StartsWith('/'))
        {
            var val = SanitizeArg(args[idx]);
            if (int.TryParse(val, out int p)) port = p;
            idx++;
        }

        string viewMode = config.CliServerViewMode;
        if (args.Any(a => a.Equals("--compact", StringComparison.OrdinalIgnoreCase) || a.Equals("-c", StringComparison.OrdinalIgnoreCase)))
            viewMode = "Compact";
        else if (args.Any(a => a.Equals("--detailed", StringComparison.OrdinalIgnoreCase) || a.Equals("-d", StringComparison.OrdinalIgnoreCase)))
            viewMode = "Detailed";
        else if (args.Any(a => a.Equals("--minimal", StringComparison.OrdinalIgnoreCase) || a.Equals("-m", StringComparison.OrdinalIgnoreCase)))
            viewMode = "Minimal";
        else if (args.Any(a => a.Equals("--full", StringComparison.OrdinalIgnoreCase) || a.Equals("-f", StringComparison.OrdinalIgnoreCase)))
            viewMode = "Full";

        int? topLimit = null;
        string? filterDept = null;

        for (; idx < args.Length; idx++)
        {
            var arg = SanitizeArg(args[idx]);
            if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                var val = SanitizeArg(args[++idx]);
                if (int.TryParse(val, out int p)) port = p;
            }
            else if ((arg.Equals("--top", StringComparison.OrdinalIgnoreCase) || arg.Equals("-n", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                var val = SanitizeArg(args[++idx]);
                if (int.TryParse(val, out int t) && t > 0) topLimit = t;
            }
            else if ((arg.Equals("--dept", StringComparison.OrdinalIgnoreCase) || arg.Equals("--filter", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                filterDept = SanitizeArg(args[++idx]);
            }
        }

        try
        {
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

            server.Start();

            while (running)
            {
                try
                {
                    var nodes = server.GetNodes();
                    float totalW = server.GetTotalFleetWatts();
                    float totalKw = server.GetTotalFleetKw();
                    int onlineCount = server.GetOnlineNodesCount();

                    float avgWattsPerNode = onlineCount > 0 ? (totalW / onlineCount) : 0f;
                    var onlineWithCpu = nodes.Where(n => n.IsOnline && n.LatestPacket.CpuWatts.HasValue).ToList();
                    float avgCpu = onlineWithCpu.Count > 0 ? (float)onlineWithCpu.Average(n => n.LatestPacket.CpuWatts!.Value) : 0f;
                    var onlineWithGpu = nodes.Where(n => n.IsOnline && n.LatestPacket.GpuWatts.HasValue).ToList();
                    float avgGpu = onlineWithGpu.Count > 0 ? (float)onlineWithGpu.Average(n => n.LatestPacket.GpuWatts!.Value) : 0f;
                    float minWattsFleet = onlineCount > 0 ? nodes.Where(n => n.IsOnline).Min(n => n.MinWatts) : 0f;
                    float maxWattsFleet = onlineCount > 0 ? nodes.Where(n => n.IsOnline).Max(n => n.MaxWatts) : 0f;

                    float totalWallW = server.GetTotalFleetWallWatts();
                    float effectiveFleetWatts = totalWallW > 0 ? totalWallW : totalW;
                    float hoursMonth = config.DailyUsageHours * config.MonthlyUsageDays;
                    float estKwhMonth = (effectiveFleetWatts / 1000f) * hoursMonth;
                    float estCostMonth = config.CalculateWallMonthlyCost(estKwhMonth);
                    string currency = string.IsNullOrWhiteSpace(config.CurrencySymbol) ? "ARS" : config.CurrencySymbol;

                    try { Console.Clear(); } catch { }

                    Console.WriteLine("==========================================================================");
                    Console.WriteLine($"  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA [Puerto: {port}]");
                    string headerStats = onlineCount > 0
                        ? $"  PCs Conectadas: {onlineCount}/{nodes.Count} activas | Promedio por PC: {avgWattsPerNode:F1} W | Flota: {totalKw:F2} kW | Costo Est: ${estCostMonth:N0} {currency}/mes"
                        : $"  PCs Conectadas: 0/{nodes.Count} activas | Promedio por PC: 0.0 W | Flota: 0,00 kW | Costo Est: $0 {currency}/mes";
                    Console.WriteLine(headerStats);
                    Console.WriteLine($"  (Cálculo: {config.DailyUsageHours:F0}h/d x {config.MonthlyUsageDays}d/m @ ${config.GetCurrentPrice():F2} {currency}/kWh | Modo: {viewMode})");
                    Console.WriteLine("==========================================================================");

                    if (nodes.Count == 0)
                    {
                        Console.WriteLine("  ESTADO: Esperando conexion de clientes 'powermonitor client'...");
                        Console.WriteLine();
                        Console.WriteLine("  DIRECCIONES DETECTADAS PARA CONECTAR TUS CLIENTES:");
                        Console.WriteLine("  ------------------------------------------------------------------");
                        Console.WriteLine("  * En esta misma PC (prueba rapida):");
                        Console.WriteLine("      powermonitor client");
                        Console.WriteLine();
                        var localIps = EnterpriseServer.GetLocalNetworkIps();
                        if (localIps.Count > 0)
                        {
                            Console.WriteLine("  * En otras PCs de tu red local o VPN:");
                            foreach (var (name, ip) in localIps)
                            {
                                Console.WriteLine($"      powermonitor client {ip,-15} (Interfaz: {name})");
                            }
                            Console.WriteLine();
                        }
                        Console.WriteLine("  ------------------------------------------------------------------");
                        Console.WriteLine("  * Tip redes separadas (2.4 GHz vs 5 GHz o Internet):");
                        Console.WriteLine("    Usa Radmin VPN o Tailscale para unirlas en la misma red virtual,");
                        Console.WriteLine("    o desactiva 'AP Isolation' en el panel de tu router Wi-Fi.");
                        Console.WriteLine("==========================================================================");
                    }
                    else if (viewMode.Equals("Minimal", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("  DESGLOSE DE CONSUMO POR DEPARTAMENTO:");
                        Console.WriteLine("  ------------------------------------------------------------------");
                        var depts = server.GetWattsByDepartment();
                        if (depts.Count == 0)
                        {
                            Console.WriteLine("  (No hay departamentos activos)");
                        }
                        else
                        {
                            foreach (var kvp in depts.OrderByDescending(x => x.Value))
                            {
                                Console.WriteLine($"  * {kvp.Key,-20}: {kvp.Value,7:F1} W  ({kvp.Value / 1000f:F3} kW)");
                            }
                        }
                        if (config.CliShowAverages && onlineCount > 0)
                        {
                            Console.WriteLine("  ------------------------------------------------------------------");
                            Console.WriteLine($"  * Promedio por PC activa : {avgWattsPerNode:F1} W  ({avgWattsPerNode / 1000f:F3} kW)");
                            Console.WriteLine($"  * Consumo Total de Flota : {totalW:F1} W  ({totalKw:F2} kW)");
                        }
                        Console.WriteLine("==========================================================================");
                    }
                    else
                    {
                        var filteredNodes = nodes.AsEnumerable();
                        if (!string.IsNullOrWhiteSpace(filterDept))
                        {
                            filteredNodes = filteredNodes.Where(n => n.LatestPacket.Department.Contains(filterDept, StringComparison.OrdinalIgnoreCase));
                        }

                        var sortedList = filteredNodes.OrderByDescending(x => x.IsOnline).ThenByDescending(x => x.LatestPacket.TotalWatts).ToList();
                        var displayedNodes = topLimit.HasValue && topLimit.Value > 0 ? sortedList.Take(topLimit.Value).ToList() : sortedList;

                        if (viewMode.Equals("Compact", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}", "NODO", "ACTUAL (W)", "PROM (W)", "ESTADO"));
                            Console.WriteLine("--------------------------------------------------------------------------");
                            foreach (var n in displayedNodes)
                            {
                                string status = n.IsOnline ? "ONLINE" : "OFFLINE";
                                Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}",
                                    Truncate(n.Id, 24),
                                    $"{n.LatestPacket.TotalWatts:F1} W",
                                    $"{n.AverageWatts:F1} W",
                                    status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                            {
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count} para ver todos]");
                            }
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("--------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}",
                                    $"PROMEDIO POR PC ({onlineCount} PCs)",
                                    $"{avgWattsPerNode:F1} W",
                                    $"{avgWattsPerNode:F1} W",
                                    "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}",
                                    $"TOTAL FLOTA ({nodes.Count} PCs)",
                                    $"{totalW:F1} W",
                                    "-",
                                    $"{totalKw:F2} kW"));
                            }
                            Console.WriteLine("==========================================================================");
                        }
                        else if (viewMode.Equals("Detailed", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}", "NODO", "DEPTO", "CPU (W)", "GPU (W)", "ACTUAL", "MIN (W)", "PROM (W)", "MAX (W)", "ESTADO"));
                            Console.WriteLine("--------------------------------------------------------------------------------------------------");
                            foreach (var n in displayedNodes)
                            {
                                var p = n.LatestPacket;
                                string cpu = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1} W" : "N/D";
                                string gpu = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1} W" : "N/D";
                                string status = n.IsOnline ? "ONLINE" : "OFFLINE";
                                Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}",
                                    Truncate(n.Id, 14),
                                    Truncate(p.Department, 9),
                                    cpu,
                                    gpu,
                                    $"{p.TotalWatts:F1} W",
                                    $"{n.MinWatts:F1} W",
                                    $"{n.AverageWatts:F1} W",
                                    $"{n.MaxWatts:F1} W",
                                    status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                            {
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count} para ver todos]");
                            }
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("--------------------------------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}",
                                    Truncate("PROMEDIO POR PC", 14),
                                    $"{onlineCount} PCs",
                                    avgCpu > 0 ? $"{avgCpu:F1} W" : "-",
                                    avgGpu > 0 ? $"{avgGpu:F1} W" : "-",
                                    $"{avgWattsPerNode:F1} W",
                                    $"{minWattsFleet:F1} W",
                                    $"{avgWattsPerNode:F1} W",
                                    $"{maxWattsFleet:F1} W",
                                    "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}",
                                    "TOTAL FLOTA",
                                    "TODOS",
                                    "-",
                                    "-",
                                    $"{totalW:F1} W",
                                    "-",
                                    "-",
                                    "-",
                                    $"{totalKw:F2} kW"));
                            }
                            Console.WriteLine("==================================================================================================");
                        }
                        else // Full
                        {
                            Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}", "NODO", "DEPTO", "CPU (W)", "GPU (W)", "ACTUAL", "PROM (W)", "ESTADO"));
                            Console.WriteLine("----------------------------------------------------------------------------------");
                            foreach (var n in displayedNodes)
                            {
                                var p = n.LatestPacket;
                                string cpu = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1} W" : "N/D";
                                string gpu = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1} W" : "N/D";
                                string status = n.IsOnline ? "ONLINE" : "OFFLINE";
                                Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}",
                                    Truncate(n.Id, 16),
                                    Truncate(p.Department, 12),
                                    cpu,
                                    gpu,
                                    $"{p.TotalWatts:F1} W",
                                    $"{n.AverageWatts:F1} W",
                                    status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                            {
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count} para ver todos]");
                            }
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("----------------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}",
                                    "PROMEDIO POR PC",
                                    $"{onlineCount} PCs activas",
                                    avgCpu > 0 ? $"{avgCpu:F1} W" : "-",
                                    avgGpu > 0 ? $"{avgGpu:F1} W" : "-",
                                    $"{avgWattsPerNode:F1} W",
                                    $"{avgWattsPerNode:F1} W",
                                    "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}",
                                    "TOTAL FLOTA",
                                    $"{nodes.Count} PCs total",
                                    "-",
                                    "-",
                                    $"{totalW:F1} W",
                                    "-",
                                    $"{totalKw:F2} kW"));
                            }
                            Console.WriteLine("==================================================================================");
                        }
                    }

                    Console.WriteLine($"[Actualizado: {DateTime.Now:HH:mm:ss} | Puerto TCP: {port} | Ctrl+C para salir]");
                    try { Console.Out.Flush(); } catch { }

                    for (int s = 0; s < 15 && running; s++)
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
            var sockEx = ex as SocketException ?? ex.InnerException as SocketException;
            if ((sockEx != null && (sockEx.SocketErrorCode == SocketError.AddressAlreadyInUse || sockEx.NativeErrorCode == 10048)) ||
                ex.Message.Contains("socket", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("dirección de socket", StringComparison.OrdinalIgnoreCase))
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine();
                Console.WriteLine("==========================================================================");
                Console.WriteLine($"  [EnterpriseServer] EL PUERTO {port} YA ESTÁ EN USO");
                Console.WriteLine("==========================================================================");
                Console.ResetColor();
                Console.WriteLine($"  El puerto TCP {port} ya está siendo utilizado en esta máquina.");
                Console.WriteLine();
                Console.WriteLine("  ¿Qué significa?");
                Console.WriteLine("    Ya tienes otra ventana de 'powermonitor server' abierta y ejecutándose.");
                Console.WriteLine("    Dos servidores no pueden escuchar en el mismo puerto al mismo tiempo.");
                Console.WriteLine();
                Console.WriteLine("  ¿Cómo resolverlo?");
                Console.WriteLine("    Opción 1: Cierra la otra ventana donde ya abriste el servidor.");
                Console.WriteLine($"    Opción 2: O inicia este servidor en otro puerto, por ejemplo:");
                Console.WriteLine($"              powermonitor server {port + 1}");
                Console.WriteLine("==========================================================================");
            }
            else
            {
                Console.Error.WriteLine($"[EnterpriseServer] Error: {ex.Message}");
            }
            try { Console.Error.Flush(); } catch { }
        }
    }

    private static string Truncate(string val, int max) =>
        string.IsNullOrEmpty(val) ? "" : val.Length <= max ? val : val[..(max - 3)] + "...";

    private static void ExecuteUpdateCommand(string[] args)
    {
        string? msiPath = args.Length > 1 ? args[1] : null;

        if (string.IsNullOrEmpty(msiPath) || !File.Exists(msiPath))
        {
            string[] searchDirs = [Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "installer")];
            foreach (var dir in searchDirs)
            {
                if (Directory.Exists(dir))
                {
                    var msi = Directory.GetFiles(dir, "PowerMonitor*.msi", SearchOption.TopDirectoryOnly)
                                       .OrderByDescending(f => File.GetLastWriteTime(f))
                                       .FirstOrDefault();
                    if (msi != null)
                    {
                        msiPath = msi;
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrEmpty(msiPath) || !File.Exists(msiPath))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("[UPDATE] No se encontró ningún archivo de actualización .msi automáticamente.");
            Console.ResetColor();
            Console.WriteLine("Uso: powermonitor update <ruta_al_archivo_msi>");
            Console.WriteLine("Ejemplo: powermonitor update C:\\Descargas\\PowerMonitor-0.3.0-Setup.msi");
            return;
        }

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"[UPDATE] Iniciando actualización desde: {Path.GetFileName(msiPath)}");
        Console.WriteLine("El instalador actualizará PowerMonitor cerrando procesos en ejecución de forma segura...");
        Console.ResetColor();

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = $"/i \"{Path.GetFullPath(msiPath)}\" /qb",
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(psi);
            Console.WriteLine("[UPDATE] Instalador lanzado. Cerrando sesión actual...");
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[UPDATE] Error al iniciar la actualización: {ex.Message}");
            Console.ResetColor();
        }
    }

    private static void ExecuteUninstallCommand(string[] args)
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string uninstallerPath = Path.Combine(baseDir, "Uninstall.exe");

        if (File.Exists(uninstallerPath))
        {
            string extraArgs = string.Join(" ", args.Skip(1));
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = uninstallerPath,
                Arguments = extraArgs,
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(psi);
        }
        else
        {
            Console.WriteLine("[UNINSTALL] Iniciando desinstalación del sistema...");
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = "/x {4F2A6D3E-9B8C-4E1A-8F5D-7B2C3D4E5F6A}",
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(psi);
        }
    }
}
