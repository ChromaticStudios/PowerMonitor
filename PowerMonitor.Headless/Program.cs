using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using PowerMonitor.Config;
using PowerMonitor.Hardware;
using PowerMonitor.Services;
using PowerMonitor.Services.Enterprise;

namespace PowerMonitor.Headless;

internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    private static void Main(string[] args)
    {
        Console.Title = "PowerMonitor Headless (0.4.1) — Chromatic Studios";
        AppPaths.EnsureInitialized();
        var config = MonitorConfig.Load(AppPaths.ConfigPath);

        // Si se invoca con --silent o --daemon, se desprende la consola para ejecutarse en segundo plano
        if (args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("--daemon", StringComparison.OrdinalIgnoreCase) ||
                          a.Equals("-s", StringComparison.OrdinalIgnoreCase) && args.Length == 1))
        {
            FreeConsole();
            ExecuteSilentDaemon(args, config);
            return;
        }

        // Si no se proporcionaron argumentos, se abre el Menú Interactivo de Terminal
        if (args.Length == 0)
        {
            ShowInteractiveMenu(config);
            return;
        }

        string cmd = args[0].ToLowerInvariant().Trim('-', '/');
        switch (cmd)
        {
            case "client":
            case "agent":
                ExecuteClient(args, config);
                break;

            case "server":
            case "hub":
                ExecuteServer(args, config);
                break;

            case "live":
            case "stream":
            case "listen":
                ExecuteLiveStream(args, config);
                break;

            case "obtain":
            case "get":
            case "get_watts":
            case "get-watts":
            case "watts":
            case "status":
            case "info":
            case "all":
                ExecuteObtain(args, config);
                break;

            case "eco":
            case "powersaver":
            case "ahorro":
                ExecuteEco(args, config);
                break;

            case "config":
            case "cfg":
            case "settings":
                ExecuteConfig(args, config);
                break;

            case "update":
            case "upgrade":
            case "actualizar":
                ExecuteUpdate(args);
                break;

            case "uninstall":
            case "desinstalar":
                ExecuteUninstall(args);
                break;

            case "help":
            case "?":
            case "h":
            default:
                PrintHelp();
                break;
        }
    }

    private static void ShowInteractiveMenu(MonitorConfig config)
    {
        while (true)
        {
            Console.Clear();
            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine(@"==========================================================================");
            Console.WriteLine(@"  POWERMONITOR HEADLESS (0.4.1) — MODO CONSOLA NATIVO                     ");
            Console.WriteLine(@"  Chromatic Studios | Edición Enterprise sin dependencias de interfaz    ");
            Console.WriteLine(@"==========================================================================");
            Console.ResetColor();
            Console.WriteLine();
            Console.WriteLine("  Selecciona una opción:");
            Console.WriteLine();
            Console.WriteLine("    [1] Iniciar Servidor Central (Hub de Flota con métricas en vivo)");
            Console.WriteLine("    [2] Iniciar Agente Cliente (Transmitir consumo de esta PC)");
            Console.WriteLine("    [3] Monitorear Esta PC en Vivo (Live Stream de Watts)");
            Console.WriteLine("    [4] Obtener Lectura Rápida Actual (Instantánea en terminal)");
            Console.WriteLine("    [5] Configurar Tarifas Eléctricas y Horas de Uso (Terminal)");
            Console.WriteLine("    [6] Ejecutar Cliente en Segundo Plano Silencioso (--silent)");
            Console.WriteLine("    [Q] Salir");
            Console.WriteLine();
            Console.WriteLine("==========================================================================");
            Console.Write("  Opción [1-6 o Q]: ");

            string? choice = Console.ReadLine()?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(choice) || choice == "Q")
            {
                Console.WriteLine("\n[PowerMonitor Headless] Saliendo...");
                break;
            }

            switch (choice)
            {
                case "1":
                    Console.Write("\n  Puerto TCP a escuchar (Enter para 52400): ");
                    string? portStr = Console.ReadLine()?.Trim();
                    int port = int.TryParse(portStr, out int p) ? p : 52400;
                    ExecuteServer(["server", port.ToString()], config);
                    Console.WriteLine("\nPresiona cualquier tecla para volver al menú...");
                    Console.ReadKey(true);
                    break;

                case "2":
                    Console.Write("\n  IP o host del servidor central [ej: 192.168.1.50 o Enter para 127.0.0.1]: ");
                    string? sHost = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(sHost)) sHost = "127.0.0.1";

                    Console.Write("  Puerto TCP del servidor (Enter para 52400): ");
                    string? sPort = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(sPort)) sPort = "52400";

                    string sTarget = sHost.Contains(':') || sHost.StartsWith(':') ? sHost : $"{sHost}:{sPort}";

                    Console.Write("  Departamento o sector (Enter para 'General'): ");
                    string? sDept = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(sDept)) sDept = "General";

                    Console.Write($"  Etiqueta de la PC (Enter para '{Environment.MachineName}'): ");
                    string? sTag = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(sTag)) sTag = Environment.MachineName;

                    ExecuteClient(["client", sTarget, "--dept", sDept, "--tag", sTag], config);
                    Console.WriteLine("\nPresiona cualquier tecla para volver al menú...");
                    Console.ReadKey(true);
                    break;

                case "3":
                    ExecuteLiveStream(["live"], config);
                    Console.WriteLine("\nPresiona cualquier tecla para volver al menú...");
                    Console.ReadKey(true);
                    break;

                case "4":
                    ExecuteObtain(["obtain"], config);
                    Console.WriteLine("\nPresiona cualquier tecla para volver al menú...");
                    Console.ReadKey(true);
                    break;

                case "5":
                    RunInteractiveConfig(config);
                    break;

                case "6":
                    Console.Write("\n  IP o host del servidor central [Enter para 127.0.0.1]: ");
                    string? silHost = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(silHost)) silHost = "127.0.0.1";

                    Console.Write("  Puerto TCP del servidor (Enter para 52400): ");
                    string? silPort = Console.ReadLine()?.Trim();
                    if (string.IsNullOrWhiteSpace(silPort)) silPort = "52400";

                    string silTarget = silHost.Contains(':') || silHost.StartsWith(':') ? silHost : $"{silHost}:{silPort}";
                    Console.WriteLine("  Ocultando consola y ejecutando en segundo plano...");
                    Thread.Sleep(800);
                    FreeConsole();
                    ExecuteSilentDaemon(["client", silTarget], config);
                    return;

                default:
                    Console.WriteLine("Opción no válida.");
                    Thread.Sleep(600);
                    break;
            }
        }
    }

    private static void ExecuteClient(string[] args, MonitorConfig config)
    {
        string serverHost = "127.0.0.1";
        int serverPort = config.EnterpriseServerPort > 0 ? config.EnterpriseServerPort : 52400;
        string? dept = null;
        string? tag = null;
        int? interval = null;

        int i = 1;
        if (i < args.Length && !args[i].StartsWith('-') && !args[i].StartsWith('/'))
        {
            ParseHostAndPort(args[i], ref serverHost, ref serverPort);
            i++;
        }

        for (; i < args.Length; i++)
        {
            var arg = Sanitize(args[i]);
            if ((arg.Equals("--server", StringComparison.OrdinalIgnoreCase) || arg.Equals("-s", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                ParseHostAndPort(args[++i], ref serverHost, ref serverPort);
            }
            else if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                if (int.TryParse(Sanitize(args[++i]), out int p)) serverPort = p;
            }
            else if ((arg.Equals("--dept", StringComparison.OrdinalIgnoreCase) || arg.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                dept = Sanitize(args[++i]);
            }
            else if ((arg.Equals("--tag", StringComparison.OrdinalIgnoreCase) || arg.Equals("-t", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                tag = Sanitize(args[++i]);
            }
            else if ((arg.Equals("--interval", StringComparison.OrdinalIgnoreCase) || arg.Equals("-i", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                if (int.TryParse(Sanitize(args[++i]), out int sec)) interval = Math.Max(1, sec);
            }
        }

        try
        {
            using var client = new EnterpriseClient(config, serverHost, serverPort, dept, tag, interval);
            bool running = true;
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };

            double sumWatts = 0;
            long packets = 0;

            client.LogMessage += msg => Console.WriteLine(msg);
            client.TelemetrySent += p =>
            {
                sumWatts += p.TotalWatts;
                packets++;
                float avg = (float)(sumWatts / packets);
                string time = DateTime.Now.ToString("HH:mm:ss");
                string cpu = p.CpuWatts.HasValue ? $"{p.CpuWatts.Value:F1}W" : "N/D";
                string gpu = p.GpuWatts.HasValue ? $"{p.GpuWatts.Value:F1}W" : "N/D";
                Console.WriteLine($"[{time}] [TX] {p.TotalWatts,6:F1} W (Prom: {avg:F1} W | CPU: {cpu} | GPU: {gpu}) -> {p.Department}/{p.ClientTag}");
            };

            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR HEADLESS CLIENT — AGENTE DE TELEMETRÍA (0.4.1)");
            Console.WriteLine($"  Nodo: {tag ?? Environment.MachineName} | Depto: {dept ?? config.EnterpriseDepartment}");
            Console.WriteLine($"  Destino Servidor: {serverHost}:{serverPort}");
            Console.WriteLine("  Presiona Ctrl+C para detener el agente.");
            Console.WriteLine("==========================================================================");

            client.Start();
            while (running) Thread.Sleep(200);
            client.Stop();
            Console.WriteLine("[HeadlessClient] Agente finalizado limpiamente.");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[HeadlessClient] Error: {ex.Message}");
        }
    }

    private static void ExecuteServer(string[] args, MonitorConfig config)
    {
        int port = config.EnterpriseServerPort > 0 ? config.EnterpriseServerPort : 52400;
        int idx = 1;
        if (idx < args.Length && !args[idx].StartsWith('-') && !args[idx].StartsWith('/'))
        {
            if (int.TryParse(Sanitize(args[idx]), out int p)) port = p;
            idx++;
        }

        string viewMode = config.CliServerViewMode;
        if (args.Any(a => a.Equals("--compact", StringComparison.OrdinalIgnoreCase) || a.Equals("-c", StringComparison.OrdinalIgnoreCase))) viewMode = "Compact";
        else if (args.Any(a => a.Equals("--detailed", StringComparison.OrdinalIgnoreCase) || a.Equals("-d", StringComparison.OrdinalIgnoreCase))) viewMode = "Detailed";
        else if (args.Any(a => a.Equals("--minimal", StringComparison.OrdinalIgnoreCase) || a.Equals("-m", StringComparison.OrdinalIgnoreCase))) viewMode = "Minimal";
        else if (args.Any(a => a.Equals("--full", StringComparison.OrdinalIgnoreCase) || a.Equals("-f", StringComparison.OrdinalIgnoreCase))) viewMode = "Full";

        int? topLimit = null;
        string? filterDept = null;

        for (; idx < args.Length; idx++)
        {
            var arg = Sanitize(args[idx]);
            if ((arg.Equals("--port", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                if (int.TryParse(Sanitize(args[++idx]), out int p)) port = p;
            }
            else if ((arg.Equals("--top", StringComparison.OrdinalIgnoreCase) || arg.Equals("-n", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                if (int.TryParse(Sanitize(args[++idx]), out int t) && t > 0) topLimit = t;
            }
            else if ((arg.Equals("--dept", StringComparison.OrdinalIgnoreCase) || arg.Equals("--filter", StringComparison.OrdinalIgnoreCase)) && idx + 1 < args.Length)
            {
                filterDept = Sanitize(args[++idx]);
            }
        }

        try
        {
            using var server = new EnterpriseServer(port);
            bool running = true;
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };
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
                    Console.WriteLine($"  POWERMONITOR HEADLESS SERVER — HUB DE FLOTA [Puerto: {port}]");
                    string headerStats = onlineCount > 0
                        ? $"  PCs Conectadas: {onlineCount}/{nodes.Count} activas | Promedio por PC: {avgWattsPerNode:F1} W | Flota: {totalKw:F2} kW | Costo Est: ${estCostMonth:N0} {currency}/mes"
                        : $"  PCs Conectadas: 0/{nodes.Count} activas | Promedio por PC: 0.0 W | Flota: 0,00 kW | Costo Est: $0 {currency}/mes";
                    Console.WriteLine(headerStats);
                    Console.WriteLine($"  (Cálculo: {config.DailyUsageHours:F0}h/d x {config.MonthlyUsageDays}d/m @ ${config.GetCurrentPrice():F2} {currency}/kWh | Modo: {viewMode})");
                    Console.WriteLine("==========================================================================");

                    if (nodes.Count == 0)
                    {
                        Console.WriteLine("  ESTADO: Esperando conexión de clientes 'powermonitor-headless client'...");
                        Console.WriteLine();
                        Console.WriteLine("  DIRECCIONES DETECTADAS PARA CONECTAR TUS CLIENTES:");
                        Console.WriteLine("  ------------------------------------------------------------------");
                        Console.WriteLine("  * En esta misma PC:  powermonitor-headless client");
                        var localIps = EnterpriseServer.GetLocalNetworkIps();
                        foreach (var (name, ip) in localIps)
                        {
                            Console.WriteLine($"  * Red {name,-16}: powermonitor-headless client {ip}");
                        }
                        Console.WriteLine("==========================================================================");
                    }
                    else if (viewMode.Equals("Minimal", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("  DESGLOSE DE CONSUMO POR DEPARTAMENTO:");
                        Console.WriteLine("  ------------------------------------------------------------------");
                        var depts = server.GetWattsByDepartment();
                        foreach (var kvp in depts.OrderByDescending(x => x.Value))
                        {
                            Console.WriteLine($"  * {kvp.Key,-20}: {kvp.Value,7:F1} W  ({kvp.Value / 1000f:F3} kW)");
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
                                    Trunc(n.Id, 24), $"{n.LatestPacket.TotalWatts:F1} W", $"{n.AverageWatts:F1} W", status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count}]");
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("--------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}",
                                    $"PROMEDIO POR PC ({onlineCount} PCs)", $"{avgWattsPerNode:F1} W", $"{avgWattsPerNode:F1} W", "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-24} {1,12} {2,12}  {3,-8}",
                                    $"TOTAL FLOTA ({nodes.Count} PCs)", $"{totalW:F1} W", "-", $"{totalKw:F2} kW"));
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
                                    Trunc(n.Id, 14), Trunc(p.Department, 9), cpu, gpu,
                                    $"{p.TotalWatts:F1} W", $"{n.MinWatts:F1} W", $"{n.AverageWatts:F1} W", $"{n.MaxWatts:F1} W", status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count}]");
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("--------------------------------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}",
                                    Trunc("PROMEDIO POR PC", 14), $"{onlineCount} PCs",
                                    avgCpu > 0 ? $"{avgCpu:F1} W" : "-", avgGpu > 0 ? $"{avgGpu:F1} W" : "-",
                                    $"{avgWattsPerNode:F1} W", $"{minWattsFleet:F1} W", $"{avgWattsPerNode:F1} W", $"{maxWattsFleet:F1} W", "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-14} {1,-9} {2,8} {3,8} {4,9} {5,9} {6,9} {7,9}  {8,-7}",
                                    "TOTAL FLOTA", "TODOS", "-", "-", $"{totalW:F1} W", "-", "-", "-", $"{totalKw:F2} kW"));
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
                                    Trunc(n.Id, 16), Trunc(p.Department, 12), cpu, gpu, $"{p.TotalWatts:F1} W", $"{n.AverageWatts:F1} W", status));
                            }
                            if (sortedList.Count > displayedNodes.Count)
                                Console.WriteLine($"  [... y {sortedList.Count - displayedNodes.Count} nodos más no mostrados. Usa --top {sortedList.Count}]");
                            if (config.CliShowAverages && onlineCount > 0)
                            {
                                Console.WriteLine("----------------------------------------------------------------------------------");
                                Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}",
                                    "PROMEDIO POR PC", $"{onlineCount} PCs activas",
                                    avgCpu > 0 ? $"{avgCpu:F1} W" : "-", avgGpu > 0 ? $"{avgGpu:F1} W" : "-",
                                    $"{avgWattsPerNode:F1} W", $"{avgWattsPerNode:F1} W", "ACTIVO"));
                                Console.WriteLine(string.Format("{0,-16} {1,-12} {2,9} {3,9} {4,10} {5,10}  {6,-8}",
                                    "TOTAL FLOTA", $"{nodes.Count} PCs total", "-", "-", $"{totalW:F1} W", "-", $"{totalKw:F2} kW"));
                            }
                            Console.WriteLine("==================================================================================");
                        }
                    }

                    Console.WriteLine($"[Actualizado: {DateTime.Now:HH:mm:ss} | Puerto TCP: {port} | Ctrl+C para salir]");
                    for (int s = 0; s < 15 && running; s++) Thread.Sleep(100);
                }
                catch { }
            }

            server.Stop();
            Console.WriteLine("[HeadlessServer] Servidor detenido limpiamente.");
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
                Console.WriteLine($"  [HeadlessServer] EL PUERTO {port} YA ESTÁ EN USO");
                Console.WriteLine("==========================================================================");
                Console.ResetColor();
                Console.WriteLine($"  El puerto TCP {port} ya está siendo utilizado en esta máquina.");
                Console.WriteLine();
                Console.WriteLine("  ¿Qué significa?");
                Console.WriteLine("    Ya tienes otra ventana o proceso escuchando en este puerto.");
                Console.WriteLine("    Dos servidores no pueden escuchar en el mismo puerto al mismo tiempo.");
                Console.WriteLine();
                Console.WriteLine("  ¿Cómo resolverlo?");
                Console.WriteLine("    Opción 1: Cierra la otra ventana donde ya abriste el servidor.");
                Console.WriteLine($"    Opción 2: O inicia este servidor en otro puerto (ej: {port + 1}).");
                Console.WriteLine("==========================================================================");
            }
            else
            {
                Console.Error.WriteLine($"[HeadlessServer] Error: {ex.Message}");
            }
        }
    }

    private static void ExecuteLiveStream(string[] args, MonitorConfig config)
    {
        try
        {
            using var reader = new HardwareReader(config);
            bool running = true;
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; running = false; };

            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR HEADLESS — LIVE STREAM DE HARDWARE LOCAL");
            Console.WriteLine("  Presiona Ctrl+C para detener el monitoreo.");
            Console.WriteLine("==========================================================================");

            while (running)
            {
                var snap = reader.ReadCurrentWatts();
                string cpu = snap.CpuWatts.HasValue ? $"{snap.CpuWatts.Value:F1} W" : "N/D";
                string gpu = snap.GpuWatts.HasValue ? $"{snap.GpuWatts.Value:F1} W" : "N/D";
                string cpuT = snap.CpuTempC.HasValue ? $"{snap.CpuTempC.Value:F0}°C" : "N/D";
                string gpuT = snap.GpuTempC.HasValue ? $"{snap.GpuTempC.Value:F0}°C" : "N/D";

                string solarTag = config.SolarEnabled ? (config.IsSolarHoursNow() ? " [☀️ Solar $0]" : " [🔋 Batería]") : "";
                string monTag = config.MonitorPowerEstimationEnabled ? $" | Mon: {snap.BasalDetail.MonitorWatts:F0}W" : "";
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] TOTAL: {snap.TotalWatts,6:F1} W{solarTag} | CPU: {cpu,7} ({cpuT}) | GPU: {gpu,7} ({gpuT}) | Basal: {snap.BasalWatts:F1} W{monTag}");
                Thread.Sleep(1000);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[LiveStream] Error: {ex.Message}");
        }
    }

    private static void ExecuteEco(string[] args, MonitorConfig config)
    {
        string sub = args.Length > 1 ? Sanitize(args[1]).ToLowerInvariant() : "status";
        if (sub is "on" or "enable" or "1" or "activar")
        {
            PowerPlanService.EnableEcoMode(config);
            config.Save(AppPaths.ConfigPath);
            var (_, name) = PowerPlanService.GetActiveScheme();
            Console.WriteLine($"[Modo Eco] Activado. Windows cambió al plan '{name}' (Economizador) para mínimo consumo de batería.");
        }
        else if (sub is "off" or "disable" or "0" or "desactivar")
        {
            PowerPlanService.DisableEcoMode(config);
            config.Save(AppPaths.ConfigPath);
            var (_, name) = PowerPlanService.GetActiveScheme();
            Console.WriteLine($"[Modo Eco] Desactivado. Windows restauró el plan '{name}'.");
        }
        else if (sub is "toggle" or "cambiar")
        {
            PowerPlanService.ToggleEcoMode(config);
            config.Save(AppPaths.ConfigPath);
            var (_, name) = PowerPlanService.GetActiveScheme();
            bool isEco = PowerPlanService.IsEcoModeActive();
            Console.WriteLine($"[Modo Eco] {(isEco ? "Activado" : "Desactivado")}. Plan activo: '{name}'.");
        }
        else
        {
            var (_, name) = PowerPlanService.GetActiveScheme();
            bool isEco = PowerPlanService.IsEcoModeActive();
            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR — ESTADO DE PLAN DE ENERGÍA Y MODO ECO");
            Console.WriteLine("==========================================================================");
            Console.WriteLine($"  * Plan de energía actual : {name}");
            Console.WriteLine($"  * Modo Eco (Ahorro Solar): {(isEco ? "ACTIVADO 🌿 (Economizador)" : "Desactivado ⚡ (Rendimiento Pleno)")}");
            Console.WriteLine($"  * Auto-Eco Solar         : {(config.AutoEcoSolarEnabled ? "Activado (Eco de noche/batería)" : "Desactivado")}");
            Console.WriteLine("==========================================================================");
            Console.WriteLine("  Uso: powermonitor eco [on | off | toggle | status]");
        }
    }

    private static void ExecuteObtain(string[] args, MonitorConfig config)
    {
        try
        {
            using var reader = new HardwareReader(config);
            var snap = reader.ReadCurrentWatts();
            bool isJson = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase));
            bool isRaw = args.Any(a => a.Equals("--raw", StringComparison.OrdinalIgnoreCase));

            if (isRaw)
            {
                Console.WriteLine(snap.TotalWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                return;
            }

            var effWeather = WeatherAlertService.GetEffectiveWeather(config, null);
            SolarBatterySnapshot? solarSnap = config.SolarEnabled
                ? SolarBatteryService.Evaluate(config, snap.TotalWatts, config.GetPsuFactor(), 0f, 0f, 0f, null, null, effWeather.SolarGenerationFactor, effWeather.BadgeText)
                : null;

            if (isJson)
            {
                var payload = new HardwarePayload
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
                    MonitorWatts = snap.BasalDetail.MonitorWatts,
                    TotalWatts = snap.TotalWatts,
                    CpuTempC = snap.CpuTempC,
                    GpuTempC = snap.GpuTempC,
                    GpuIsIgpu = snap.GpuIncludedInCpu,
                    Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\d\ hh\:mm\:ss"),
                    TopProcess = "N/D"
                };
                if (solarSnap is { IsConfigured: true } s)
                {
                    payload.SolarEnabled = true;
                    payload.IsSolarActive = s.IsSolarActive;
                    payload.IsOnBattery = s.IsOnBattery;
                    payload.BatteryPercent = (float)Math.Round(s.BatteryPercentValue, 1);
                    payload.BatteryRemainingWh = (float)Math.Round(s.BatteryRemainingWh, 1);
                    payload.BatteryTotalWh = (float)Math.Round(s.BatteryTotalWh, 1);
                    payload.BatteryRemainingDisplay = s.BatteryRemainingDisplay;
                    payload.BatteryAutonomyDisplay = s.AutonomyDisplay;
                    payload.EstimatedRemainingHours = s.EstimatedRemainingHours.HasValue ? (float)Math.Round(s.EstimatedRemainingHours.Value, 2) : null;
                    payload.EstimatedRemainingMinutes = s.EstimatedRemainingHours.HasValue ? (int)Math.Round(s.EstimatedRemainingHours.Value * 60f) : null;
                    payload.SolarGenerationWatts = s.LiveInverterPvWatts.HasValue ? (float)Math.Round(s.LiveInverterPvWatts.Value, 1) : 0f;
                    payload.NetBatteryPowerWatts = (float)Math.Round(s.NetBatteryPowerWatts, 1);
                    payload.IsSolarSurplus = s.IsSolarSurplus;
                    payload.SolarBalanceDisplay = s.SolarBalanceDisplay;
                    payload.SolarStatusTitle = s.StatusTitle;
                    payload.WeatherCondition = effWeather.BadgeText;
                    payload.WeatherSolarFactor = effWeather.SolarGenerationFactor;
                }
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
                }));
                return;
            }

            string cpu = snap.CpuWatts.HasValue ? $"{snap.CpuWatts.Value:F1} W" : "N/D";
            string gpu = snap.GpuWatts.HasValue ? $"{snap.GpuWatts.Value:F1} W" : "N/D";
            string cpuT = snap.CpuTempC.HasValue ? $" ({snap.CpuTempC.Value:F0}°C)" : "";
            string gpuT = snap.GpuTempC.HasValue ? $" ({snap.GpuTempC.Value:F0}°C)" : "";
            float wallW = snap.TotalWatts * config.GetPsuFactor();

            Console.WriteLine("==========================================================================");
            Console.WriteLine("  POWERMONITOR HEADLESS — TELEMETRÍA COMPLETA");
            Console.WriteLine("==========================================================================");
            Console.WriteLine($"  * Watts Totales  : {snap.TotalWatts:F1} W (Pared/PSU: {wallW:F1} W)");
            var (_, planName) = PowerPlanService.GetActiveScheme();
            bool isEco = PowerPlanService.IsEcoModeActive();
            Console.WriteLine($"  * Plan de energía: {planName} {(isEco ? "[🌿 ECO]" : "")}");
            Console.WriteLine($"  * Consumo CPU    : {cpu}{cpuT}");
            Console.WriteLine($"  * Consumo GPU    : {gpu}{gpuT}");
            Console.WriteLine($"  * Discos         : {snap.DiskWatts:F1} W");
            Console.WriteLine($"  * Consumo Basal  : {snap.BasalWatts:F1} W");
            if (config.MonitorPowerEstimationEnabled || snap.BasalDetail.MonitorWatts > 0f)
                Console.WriteLine($"  * Monitor Est.   : {snap.BasalDetail.MonitorWatts:F1} W");
            if (solarSnap is { IsConfigured: true } sl)
            {
                Console.WriteLine($"  * Energía Solar  : {sl.StatusTitle}");
                Console.WriteLine($"  * Batería Rest.  : {sl.BatteryRemainingDisplay}");
                Console.WriteLine($"  * Autonomía      : {sl.AutonomyDisplay}");
                Console.WriteLine($"  * Generación PV  : {(sl.LiveInverterPvWatts ?? 0f):F0} W ({sl.SolarBalanceDisplay})");
                Console.WriteLine($"  * Carga Inversor : {sl.InverterLoadDisplay}");
                Console.WriteLine($"  * Clima Solar    : {effWeather.BadgeText} ({effWeather.SolarGenerationFactor:P0})");
            }
            Console.WriteLine("==========================================================================");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Obtain] Error: {ex.Message}");
        }
    }

    private static void ExecuteConfig(string[] args, MonitorConfig config)
    {
        bool modified = false;
        for (int i = 1; i < args.Length; i++)
        {
            var arg = Sanitize(args[i]);
            if ((arg.Equals("--price", StringComparison.OrdinalIgnoreCase) || arg.Equals("-p", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                if (float.TryParse(Sanitize(args[++i]).Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float pr))
                {
                    config.PricePerKwh = Math.Max(0, pr);
                    modified = true;
                }
            }
            else if (arg.Equals("--solar", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var val = Sanitize(args[++i]).ToLowerInvariant();
                config.SolarEnabled = val is "on" or "true" or "1" or "si" or "yes";
                modified = true;
            }
            else if (arg.Equals("--battery", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (float.TryParse(Sanitize(args[++i]), out float bat) && bat > 0)
                {
                    config.BatteryCapacityWh = bat;
                    config.SolarEnabled = true;
                    modified = true;
                }
            }
            else if (arg.Equals("--inverter", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                if (float.TryParse(Sanitize(args[++i]), out float inv) && inv > 0)
                {
                    config.InverterMaxWatts = inv;
                    config.SolarEnabled = true;
                    modified = true;
                }
            }
            else if ((arg.Equals("--hours", StringComparison.OrdinalIgnoreCase) || arg.Equals("-h", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                if (float.TryParse(Sanitize(args[++i]), out float h)) { config.DailyUsageHours = Math.Clamp(h, 1, 24); modified = true; }
            }
            else if ((arg.Equals("--days", StringComparison.OrdinalIgnoreCase) || arg.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                if (int.TryParse(Sanitize(args[++i]), out int d)) { config.MonthlyUsageDays = Math.Clamp(d, 1, 31); modified = true; }
            }
            else if ((arg.Equals("--currency", StringComparison.OrdinalIgnoreCase) || arg.Equals("-c", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                config.CurrencySymbol = Sanitize(args[++i]).ToUpperInvariant();
                modified = true;
            }
            else if (arg.Equals("--view", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                string v = Sanitize(args[++i]);
                if (v.Equals("compact", StringComparison.OrdinalIgnoreCase) || v == "2") config.CliServerViewMode = "Compact";
                else if (v.Equals("detailed", StringComparison.OrdinalIgnoreCase) || v == "3") config.CliServerViewMode = "Detailed";
                else if (v.Equals("minimal", StringComparison.OrdinalIgnoreCase) || v == "4") config.CliServerViewMode = "Minimal";
                else config.CliServerViewMode = "Full";
                modified = true;
            }
            else if (arg.Equals("--psu", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                var val = Sanitize(args[++i]).ToLowerInvariant();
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
            else if ((arg.Equals("--monitor", StringComparison.OrdinalIgnoreCase) || arg.Equals("--monitor-watts", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                var val = Sanitize(args[++i]).ToLowerInvariant();
                if (val is "off" or "false" or "no" or "0" or "desactivar")
                {
                    config.MonitorPowerEstimationEnabled = false;
                    modified = true;
                }
                else if (val is "on" or "true" or "si" or "sí" or "yes" or "activar")
                {
                    config.MonitorPowerEstimationEnabled = true;
                    modified = true;
                }
                else if (float.TryParse(val.Replace("w", "").Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float mw) && mw > 0f)
                {
                    config.MonitorPowerEstimationEnabled = true;
                    config.MonitorWatts = Math.Clamp(mw, 1f, 1000f);
                    modified = true;
                }
            }
        }

        if (modified)
        {
            config.Save(AppPaths.ConfigPath);
            Console.WriteLine("[Config] Configuración actualizada y guardada correctamente.");
            Console.WriteLine();
        }

        PrintConfigSummary(config);
    }

    private static void RunInteractiveConfig(MonitorConfig config)
    {
        Console.WriteLine("\n--- CONFIGURACIÓN INTERACTIVA ---");
        Console.Write($"Precio actual por kWh (${config.PricePerKwh:F2}). Nuevo valor (Enter para mantener): ");
        string? pr = Console.ReadLine()?.Trim().Replace(',', '.');
        if (float.TryParse(pr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float nPr)) config.PricePerKwh = nPr;

        Console.Write($"Horas de uso por día ({config.DailyUsageHours:F0}h). Nuevo valor [1-24] (Enter para mantener): ");
        string? hr = Console.ReadLine()?.Trim();
        if (float.TryParse(hr, out float nHr)) config.DailyUsageHours = Math.Clamp(nHr, 1, 24);

        Console.Write($"Días por mes ({config.MonthlyUsageDays}d). Nuevo valor [1-31] (Enter para mantener): ");
        string? dy = Console.ReadLine()?.Trim();
        if (int.TryParse(dy, out int nDy)) config.MonthlyUsageDays = Math.Clamp(nDy, 1, 31);

        Console.WriteLine($"\n  Modo de tabla del servidor (actual: {config.CliServerViewMode}):");
        Console.WriteLine("    [1] Full     (Estándar con CPU, GPU, Watts y Estado)");
        Console.WriteLine("    [2] Compact  (Vista reducida sólo Nodo, Actual, Promedio y Estado)");
        Console.WriteLine("    [3] Detailed (Detallada con MIN, ACTUAL, PROM, MAX por PC)");
        Console.WriteLine("    [4] Minimal  (Resumen por departamento/área)");
        Console.Write("  Selecciona modo [1-4] (Enter para mantener): ");
        string? vmChoice = Console.ReadLine()?.Trim();
        if (vmChoice == "1" || vmChoice?.Equals("full", StringComparison.OrdinalIgnoreCase) == true) config.CliServerViewMode = "Full";
        else if (vmChoice == "2" || vmChoice?.Equals("compact", StringComparison.OrdinalIgnoreCase) == true) config.CliServerViewMode = "Compact";
        else if (vmChoice == "3" || vmChoice?.Equals("detailed", StringComparison.OrdinalIgnoreCase) == true) config.CliServerViewMode = "Detailed";
        else if (vmChoice == "4" || vmChoice?.Equals("minimal", StringComparison.OrdinalIgnoreCase) == true) config.CliServerViewMode = "Minimal";

        Console.WriteLine($"\n  Eficiencia de la fuente de poder (PSU) de ESTA PC:");
        Console.WriteLine($"  (Actual: {config.GetPsuEfficiencyDisplay()})");
        Console.WriteLine("    [1] Sin corrección (100% ideal / sólo consumo interno)");
        Console.WriteLine("    [2] Genérica sin certificar (ingresar porcentaje exacto, Enter para ~75% típico)");
        Console.WriteLine("    [3] 80 Plus Común / White (80% ef.)");
        Console.WriteLine("    [4] 80 Plus Bronze (~82% ef.)");
        Console.WriteLine("    [5] 80 Plus Silver (~87% ef.)");
        Console.WriteLine("    [6] 80 Plus Gold (~90% ef.)");
        Console.WriteLine("    [7] 80 Plus Platinum (~92% ef.)");
        Console.WriteLine("    [8] 80 Plus Titanium (~94% ef.)");
        Console.WriteLine("    [9] Porcentaje Exacto Personalizado (Cualquier valor 40% - 100%)");
        Console.Write("  Selecciona opción [1-9] (Enter para mantener): ");
        string? psuChoice = Console.ReadLine()?.Trim();
        if (psuChoice == "1") { config.PsuEfficiency = PsuEfficiency.None; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "2")
        {
            Console.Write("  Ingresa porcentaje exacto de la fuente genérica [40 - 100] (Enter para 75% típico): ");
            string? genStr = Console.ReadLine()?.Trim().Replace("%", "").Replace(',', '.');
            if (float.TryParse(genStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float genVal) && genVal >= 40 && genVal <= 100)
            {
                config.PsuEfficiency = PsuEfficiency.Generic;
                config.CustomPsuEfficiencyPercent = genVal;
            }
            else
            {
                config.PsuEfficiency = PsuEfficiency.Generic;
                config.CustomPsuEfficiencyPercent = null;
            }
        }
        else if (psuChoice == "3") { config.PsuEfficiency = PsuEfficiency.PlusWhite; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "4") { config.PsuEfficiency = PsuEfficiency.PlusBronze; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "5") { config.PsuEfficiency = PsuEfficiency.PlusSilver; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "6") { config.PsuEfficiency = PsuEfficiency.PlusGold; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "7") { config.PsuEfficiency = PsuEfficiency.PlusPlatinum; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "8") { config.PsuEfficiency = PsuEfficiency.PlusTitanium; config.CustomPsuEfficiencyPercent = null; }
        else if (psuChoice == "9")
        {
            Console.Write("  Ingresa porcentaje exacto de eficiencia [40 - 100]: ");
            string? effStr = Console.ReadLine()?.Trim().Replace("%", "").Replace(',', '.');
            if (float.TryParse(effStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float effVal) && effVal >= 40 && effVal <= 100)
            {
                config.CustomPsuEfficiencyPercent = effVal;
            }
        }

        string monStatus = config.MonitorPowerEstimationEnabled ? $"Activado ({config.MonitorWatts:F1} W)" : "Desactivado";
        Console.Write($"\n  Estimar consumo de monitor ({monStatus}) [S/N] (Enter para mantener): ");
        string? monToggle = Console.ReadLine()?.Trim().ToLowerInvariant();
        if (monToggle is "s" or "si" or "sí" or "y" or "yes" or "1") config.MonitorPowerEstimationEnabled = true;
        else if (monToggle is "n" or "no" or "0") config.MonitorPowerEstimationEnabled = false;

        if (config.MonitorPowerEstimationEnabled)
        {
            Console.Write($"  Watts del monitor (actual: {config.MonitorWatts:F1} W, ej. 25-45) (Enter para mantener): ");
            string? mwStr = Console.ReadLine()?.Trim().Replace(',', '.');
            if (float.TryParse(mwStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float mwVal) && mwVal > 0f)
            {
                config.MonitorWatts = Math.Clamp(mwVal, 1f, 1000f);
            }
        }

        config.Save(AppPaths.ConfigPath);
        Console.WriteLine("\n[Config] ¡Guardado exitosamente!");
        Console.WriteLine("\nPresiona cualquier tecla para volver al menú...");
        Console.ReadKey(true);
    }

    private static void PrintConfigSummary(MonitorConfig config)
    {
        string cur = string.IsNullOrWhiteSpace(config.CurrencySymbol) ? "ARS" : config.CurrencySymbol;
        Console.WriteLine("==========================================================================");
        Console.WriteLine("  POWERMONITOR HEADLESS — CONFIGURACIÓN ACTUAL");
        Console.WriteLine("==========================================================================");
        Console.WriteLine($"  * Tarifa eléctrica  : ${config.PricePerKwh:F2} {cur}/kWh");
        Console.WriteLine($"  * Horas diarias     : {config.DailyUsageHours:F1} h/día");
        Console.WriteLine($"  * Días al mes       : {config.MonthlyUsageDays} días/mes");
        Console.WriteLine($"  * Eficiencia PSU    : {config.GetPsuEfficiencyDisplay()}");
        Console.WriteLine($"  * Monitor estimado  : {(config.MonitorPowerEstimationEnabled ? $"Activado ({config.MonitorWatts:F1} W)" : "Desactivado")}");
        Console.WriteLine($"  * Modo de tabla     : {config.CliServerViewMode}");
        Console.WriteLine("==========================================================================");
    }

    private static void ExecuteSilentDaemon(string[] args, MonitorConfig config)
    {
        string host = "127.0.0.1";
        int port = 52400;
        string? dept = null;
        string? tag = null;

        for (int i = 0; i < args.Length; i++)
        {
            var a = Sanitize(args[i]);
            if ((a.Equals("--server", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                ParseHostAndPort(args[++i], ref host, ref port);
            else if ((a.Equals("--dept", StringComparison.OrdinalIgnoreCase) || a.Equals("-d", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                dept = Sanitize(args[++i]);
            else if ((a.Equals("--tag", StringComparison.OrdinalIgnoreCase) || a.Equals("-t", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                tag = Sanitize(args[++i]);
        }

        try
        {
            using var client = new EnterpriseClient(config, host, port, dept, tag);
            client.Start();
            while (true) Thread.Sleep(5000);
        }
        catch { }
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"PowerMonitor Headless (0.4.1) — Chromatic Studios
Uso:
  PowerMonitor.Headless.exe [comando] [opciones]

Comandos principales:
  client [ip:puerto]           Inicia el agente de telemetría hacia un servidor central
  server [puerto]              Inicia el hub central de monitoreo de flota
  live                         Transmite métricas locales de CPU/GPU/Watts en consola
  get_watts [--json|--raw]     Muestra telemetría completa (Watts, CPU, GPU, Monitor, Solar)
  obtain                       Alias de get_watts
  eco [on|off|status]          Activa el plan Economizador de Windows para máximo ahorro
  config [opciones]            Ver o modificar tarifas, horas, monitor (--monitor <watts|on|off>) y PSU
  update [ruta_msi]            Aplica una actualización silenciosa desde paquete .msi
  uninstall [--purge-data]     Desinstala PowerMonitor Headless con opción de purgar datos
  --silent, --daemon           Ejecuta en segundo plano invisible (libera la terminal)

Ejemplos:
  PowerMonitor.Headless.exe get_watts
  PowerMonitor.Headless.exe get_watts --json
  PowerMonitor.Headless.exe config --monitor 30 --psu gold
  PowerMonitor.Headless.exe client 192.168.101.6 --dept ""Render"" --tag ""PC-01""
  PowerMonitor.Headless.exe server --compact
  PowerMonitor.Headless.exe config --price 120 --hours 8
");
    }

    private static string Sanitize(string s) => s.Trim('}', '{', '"', '\'', ' ', ';', ',');
    private static string Trunc(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..(max - 3)] + "...";

    private static void ParseHostAndPort(string val, ref string host, ref int port)
    {
        if (string.IsNullOrWhiteSpace(val)) return;
        val = Sanitize(val);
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

    private static void ExecuteUpdate(string[] args)
    {
        string? msiPath = args.Length > 1 ? args[1] : null;

        if (string.IsNullOrEmpty(msiPath) || !File.Exists(msiPath))
        {
            string[] searchDirs = [Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "installer")];
            foreach (var dir in searchDirs)
            {
                if (Directory.Exists(dir))
                {
                    var msi = Directory.GetFiles(dir, "PowerMonitor*Headless*.msi", SearchOption.TopDirectoryOnly)
                                       .Concat(Directory.GetFiles(dir, "PowerMonitor*.msi", SearchOption.TopDirectoryOnly))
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
            Console.WriteLine("[UPDATE] No se encontró ningún archivo .msi de actualización automáticamente.");
            Console.ResetColor();
            Console.WriteLine("Uso: powermonitor-headless update <ruta_al_archivo_msi>");
            return;
        }

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"[UPDATE] Iniciando actualización silenciosa desde: {Path.GetFileName(msiPath)}");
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
            Environment.Exit(0);
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[UPDATE] Error al iniciar la actualización: {ex.Message}");
            Console.ResetColor();
        }
    }

    private static void ExecuteUninstall(string[] args)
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
            Console.WriteLine("[UNINSTALL] Ejecutando desinstalación de PowerMonitor Headless...");
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = "/x {5E1A8B3D-7C4F-4D2A-9A1C-8E6F5B4D3C2A}",
                UseShellExecute = true
            };
            System.Diagnostics.Process.Start(psi);
        }
    }
}
