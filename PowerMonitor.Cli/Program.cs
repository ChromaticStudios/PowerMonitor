using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using PowerMonitor.Config;
using PowerMonitor.Services;

namespace PowerMonitor.Cli;

internal static class Program
{
    private const string PIPE_NAME = "PowerMonitor-Hardware";
    private const int LOCAL_API_PORT = 52415;

    private static readonly JsonSerializerOptions JsonPretty = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions JsonCaseInsensitive = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static async Task<int> Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        if (args.Length == 0 || args[0].ToLowerInvariant().TrimStart('-', '/') is "help" or "h" or "?")
        {
            PrintHelp();
            return 0;
        }

        AppPaths.EnsureInitialized();
        var config = MonitorConfig.Load(AppPaths.ConfigPath);
        string first = args[0].ToLowerInvariant().TrimStart('-', '/');

        if (first is "weather" or "clima")
        {
            return await HandleWeatherAsync(args, config);
        }

        bool isJson = args.Any(a => a.Equals("--json", StringComparison.OrdinalIgnoreCase));
        bool isRaw = args.Any(a => a.Equals("--raw", StringComparison.OrdinalIgnoreCase));
        bool isBattery = first is "battery" or "bat" or "bateria" or "solar" or "sol"
                         || args.Any(a => a.Equals("--battery", StringComparison.OrdinalIgnoreCase)
                                       || a.Equals("--bat", StringComparison.OrdinalIgnoreCase)
                                       || a.Equals("--solar", StringComparison.OrdinalIgnoreCase));
        bool isGetWatts = first is "get_watts" or "get-watts" or "watts" or "all" or "info" or "summary" or "status"
                          || (first == "obtain" && args.Length == 1);

        var payload = TryQueryPipe() ?? await TryQueryHttpAsync();
        if (payload == null)
        {
            payload = await BuildOfflineFallbackAsync(config);
        }
        else if (!payload.SolarEnabled && config.SolarEnabled)
        {
            // Compatibilidad si una instancia previa respondió solo Watts de hardware sin campos solares
            var solarFallback = await BuildOfflineFallbackAsync(config, payload.TotalWatts > 0 ? payload.TotalWatts : null);
            if (solarFallback != null)
            {
                payload.SolarEnabled = solarFallback.SolarEnabled;
                payload.IsSolarActive = solarFallback.IsSolarActive;
                payload.IsOnBattery = solarFallback.IsOnBattery;
                payload.BatteryPercent = solarFallback.BatteryPercent;
                payload.BatteryRemainingWh = solarFallback.BatteryRemainingWh;
                payload.BatteryTotalWh = solarFallback.BatteryTotalWh;
                payload.BatteryRemainingDisplay = solarFallback.BatteryRemainingDisplay;
                payload.BatteryAutonomyDisplay = solarFallback.BatteryAutonomyDisplay;
                payload.EstimatedRemainingHours = solarFallback.EstimatedRemainingHours;
                payload.EstimatedRemainingMinutes = solarFallback.EstimatedRemainingMinutes;
                payload.SolarGenerationWatts = solarFallback.SolarGenerationWatts;
                payload.NetBatteryPowerWatts = solarFallback.NetBatteryPowerWatts;
                payload.IsSolarSurplus = solarFallback.IsSolarSurplus;
                payload.SolarBalanceDisplay = solarFallback.SolarBalanceDisplay;
                payload.SolarStatusTitle = solarFallback.SolarStatusTitle;
                payload.WeatherCondition = solarFallback.WeatherCondition;
                payload.WeatherSolarFactor = solarFallback.WeatherSolarFactor;
            }
        }
        if (payload == null)
        {
            Console.Error.WriteLine("Error: PowerMonitor no esta ejecutandose y no hay datos locales disponibles.");
            return 1;
        }

        if (isBattery)
        {
            return PrintBatteryOutput(payload, isJson, isRaw);
        }

        if (isJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonPretty));
            return 0;
        }

        if (isGetWatts && !isRaw)
        {
            PrintStatusCard(payload, config);
            return 0;
        }

        if (args.Any(a => a.Equals("--monitor", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine(isRaw
                ? payload.MonitorWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)
                : $"{payload.MonitorWatts:F2} W");
            return 0;
        }

        if (args.Any(a => a.Equals("--cpu", StringComparison.OrdinalIgnoreCase)))
        {
            float v = payload.CpuWatts ?? 0f;
            Console.WriteLine(isRaw ? v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : $"{v:F2} W");
            return 0;
        }

        if (args.Any(a => a.Equals("--gpu", StringComparison.OrdinalIgnoreCase)))
        {
            float v = payload.GpuWatts ?? 0f;
            Console.WriteLine(isRaw ? v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : $"{v:F2} W");
            return 0;
        }

        if (args.Any(a => a.Equals("--basal", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine(isRaw ? payload.BasalWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : $"{payload.BasalWatts:F2} W");
            return 0;
        }

        if (args.Any(a => a.Equals("--disk", StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine(isRaw ? payload.DiskWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : $"{payload.DiskWatts:F2} W");
            return 0;
        }

        if (args.Any(a => a.Equals("--temp", StringComparison.OrdinalIgnoreCase) || a.Equals("--temperature", StringComparison.OrdinalIgnoreCase)))
        {
            if (isRaw) Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F1} {1:F1}", payload.CpuTempC ?? 0, payload.GpuTempC ?? 0));
            else Console.WriteLine($"CPU: {(payload.CpuTempC.HasValue ? $"{payload.CpuTempC:F1}°C" : "N/D")} | GPU: {(payload.GpuTempC.HasValue ? $"{payload.GpuTempC:F1}°C" : "N/D")}");
            return 0;
        }

        Console.WriteLine(isRaw ? payload.TotalWatts.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : $"{payload.TotalWatts:F2} W");
        return 0;
    }

    private static int PrintBatteryOutput(HardwarePayload p, bool isJson, bool isRaw)
    {
        if (isJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(BatteryStatusPayload.FromHardware(p), JsonPretty));
            return 0;
        }

        if (!p.SolarEnabled)
        {
            if (isRaw) Console.WriteLine("0 -1");
            else Console.WriteLine("Modo Solar desactivado en la configuracion actual.");
            return 0;
        }

        if (isRaw)
        {
            Console.WriteLine(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:F1} {1:F2}",
                p.BatteryPercent ?? 0f,
                p.EstimatedRemainingHours ?? -1f));
            return 0;
        }

        string gen = p.SolarGenerationWatts.HasValue ? $"{p.SolarGenerationWatts.Value:F0} W" : "0 W";
        string weather = string.IsNullOrWhiteSpace(p.WeatherCondition) ? "Normal" : p.WeatherCondition;
        Console.WriteLine(
            $"Bateria: {p.BatteryPercent ?? 0f:F1}% ({p.BatteryRemainingWh ?? 0f:F0} / {p.BatteryTotalWh ?? 0f:F0} Wh) | " +
            $"Tiempo aprox: {p.BatteryAutonomyDisplay} | " +
            $"Solar: {gen} ({weather}) | " +
            $"Balance: {p.SolarBalanceDisplay}");
        return 0;
    }

    private static void PrintStatusCard(HardwarePayload p, MonitorConfig config)
    {
        string cpuT = p.CpuTempC.HasValue ? $"{p.CpuTempC.Value:F1} C" : "N/D";
        string gpuT = p.GpuTempC.HasValue ? $"{p.GpuTempC.Value:F1} C" : "N/D";
        float wallWatts = p.TotalWatts * config.GetPsuFactor();

        Console.WriteLine("+-----------------------------------------------------------+");
        Console.WriteLine("|              POWERMONITOR - TELEMETRIA COMPLETA           |");
        Console.WriteLine("+-----------------------------------------------------------+");
        Console.WriteLine($"|  Consumo Total : {p.TotalWatts,7:F2} W  (Pared/PSU: {wallWatts:F1} W)");
        Console.WriteLine($"|  CPU           : {p.CpuWatts ?? 0,7:F2} W  ({cpuT,-7})  {p.CpuName}");
        Console.WriteLine($"|  GPU           : {p.GpuWatts ?? 0,7:F2} W  ({gpuT,-7})  {p.GpuName}");
        Console.WriteLine($"|  Discos        : {p.DiskWatts,7:F2} W");
        Console.WriteLine($"|  Basal Total   : {p.BasalWatts,7:F2} W  (RAM {p.DramWatts:F1} | MB {p.MotherboardWatts:F1} | Fans {p.FansWatts:F1} | USB {p.UsbWatts:F1})");
        if (p.MonitorWatts > 0f || config.MonitorPowerEstimationEnabled)
            Console.WriteLine($"|  Monitor Est.  : {p.MonitorWatts,7:F2} W  ({(config.MonitorPowerEstimationEnabled ? "Incluido en Basal" : "Desactivado")})");
        if (!string.IsNullOrWhiteSpace(p.TopProcess) || !string.IsNullOrWhiteSpace(p.Uptime))
            Console.WriteLine($"|  Proceso Top   : {(string.IsNullOrWhiteSpace(p.TopProcess) ? "N/D" : p.TopProcess)}  |  Uptime: {(string.IsNullOrWhiteSpace(p.Uptime) ? "N/D" : p.Uptime)}");
        if (p.SolarEnabled)
        {
            Console.WriteLine("+-----------------------------------------------------------+");
            Console.WriteLine("|               MODO SOLAR Y AUTONOMIA BATERIA              |");
            Console.WriteLine("+-----------------------------------------------------------+");
            Console.WriteLine($"|  Estado        : {p.SolarStatusTitle}");
            Console.WriteLine($"|  Bateria Rest. : {p.BatteryPercent ?? 0,5:F1}% ({p.BatteryRemainingWh ?? 0:F0} / {p.BatteryTotalWh ?? 0:F0} Wh)");
            Console.WriteLine($"|  Tiempo Aprox. : {p.BatteryAutonomyDisplay}");
            Console.WriteLine($"|  Generacion PV : {p.SolarGenerationWatts ?? 0,6:F0} W  ({p.SolarBalanceDisplay})");
            if (!string.IsNullOrWhiteSpace(p.WeatherCondition))
                Console.WriteLine($"|  Clima Solar   : {p.WeatherCondition} (Factor: {p.WeatherSolarFactor:P0})");
        }
        Console.WriteLine("+-----------------------------------------------------------+");
    }

    private static HardwarePayload? ParseValidPayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Contains("\"status\":\"disabled\"", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var payload = JsonSerializer.Deserialize<HardwarePayload>(json, JsonCaseInsensitive);
            if (payload != null && (payload.Timestamp != default || payload.TotalWatts > 0 || !string.IsNullOrWhiteSpace(payload.CpuName)))
                return payload;
        }
        catch { }
        return null;
    }

    private static HardwarePayload? TryQueryPipe()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PIPE_NAME, PipeDirection.InOut);
            client.Connect(250);
            using var reader = new StreamReader(client);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("GET");
            return ParseValidPayload(reader.ReadLine());
        }
        catch { }
        return null;
    }

    private static async Task<HardwarePayload?> TryQueryHttpAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(2500) };
            string json = await http.GetStringAsync($"http://127.0.0.1:{LOCAL_API_PORT}/api/status");
            return ParseValidPayload(json);
        }
        catch { return null; }
    }

    private static async Task<HardwarePayload?> BuildOfflineFallbackAsync(MonitorConfig config, float? knownWatts = null)
    {
        if (!config.SolarEnabled) return null;
        WeatherAlertSnapshot? autoWeather = null;
        if (config.WeatherAlertsEnabled && (config.ManualWeatherCondition ?? "Auto") == "Auto")
        {
            try
            {
                using var ws = new WeatherAlertService();
                await ws.RefreshNowAsync(config);
                autoWeather = ws.CurrentWeather;
            }
            catch { }
        }

        var eff = WeatherAlertService.GetEffectiveWeather(config, autoWeather);
        float estWall = knownWatts is > 0
            ? knownWatts.Value
            : Math.Max(30f, config.BasalWattsOverride is > 0 ? config.BasalWattsOverride.Value + 25f : 65f);
        var solar = SolarBatteryService.Evaluate(
            config, estWall, config.GetPsuFactor(), 0f, 0f, 0f, null, null,
            eff.SolarGenerationFactor, eff.BadgeText);

        return new HardwarePayload
        {
            Timestamp = DateTime.Now,
            TotalWatts = estWall,
            SolarEnabled = true,
            IsSolarActive = solar.IsSolarActive,
            IsOnBattery = solar.IsOnBattery,
            BatteryPercent = (float)Math.Round(solar.BatteryPercentValue, 1),
            BatteryRemainingWh = (float)Math.Round(solar.BatteryRemainingWh, 1),
            BatteryTotalWh = (float)Math.Round(solar.BatteryTotalWh, 1),
            BatteryRemainingDisplay = solar.BatteryRemainingDisplay,
            BatteryAutonomyDisplay = solar.AutonomyDisplay,
            EstimatedRemainingHours = solar.EstimatedRemainingHours.HasValue ? (float)Math.Round(solar.EstimatedRemainingHours.Value, 2) : null,
            EstimatedRemainingMinutes = solar.EstimatedRemainingHours.HasValue ? (int)Math.Round(solar.EstimatedRemainingHours.Value * 60f) : null,
            SolarGenerationWatts = solar.LiveInverterPvWatts.HasValue ? (float)Math.Round(solar.LiveInverterPvWatts.Value, 1) : 0f,
            NetBatteryPowerWatts = (float)Math.Round(solar.NetBatteryPowerWatts, 1),
            IsSolarSurplus = solar.IsSolarSurplus,
            SolarBalanceDisplay = solar.SolarBalanceDisplay,
            SolarStatusTitle = solar.StatusTitle,
            WeatherCondition = eff.BadgeText,
            WeatherSolarFactor = eff.SolarGenerationFactor
        };
    }

    private static async Task<int> HandleWeatherAsync(string[] args, MonitorConfig config)
    {
        if (args.Length > 1)
        {
            string? mapped = args[1].Trim().ToLowerInvariant() switch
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
                return 0;
            }
        }

        var live = TryQueryPipe() ?? await TryQueryHttpAsync();
        if (live != null && !string.IsNullOrEmpty(live.WeatherCondition))
        {
            Console.WriteLine($"Clima actual: {live.WeatherCondition} | Factor solar: {live.WeatherSolarFactor:P0}");
        }
        else
        {
            WeatherAlertSnapshot? autoWeather = null;
            if (config.WeatherAlertsEnabled && (config.ManualWeatherCondition ?? "Auto") == "Auto")
            {
                try
                {
                    using var ws = new WeatherAlertService();
                    await ws.RefreshNowAsync(config);
                    autoWeather = ws.CurrentWeather;
                }
                catch { }
            }
            var eff = WeatherAlertService.GetEffectiveWeather(config, autoWeather);
            Console.WriteLine($"Clima configurado: {eff.BadgeText} ({eff.Description}) | Factor solar: {eff.SolarGenerationFactor:P0}");
        }
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(@"PowerMonitor CLI (sin permisos Admin / apto para IA, Sandboxes y CMD)
Uso: powermonitor-cli [comando] [opciones]

Comandos de Bateria y Modo Solar:
  battery                  Muestra % de bateria restante, Wh y tiempo aprox restante
  battery --json           JSON enfocado en bateria restante, tiempo aprox y clima solar
  battery --raw            Salida numerica pura: '<porcentaje> <horas_restantes>'
  solar                    Estado completo solar, generacion PV (W) y autonomia
  weather [modo]           Ver clima o fijarlo manualmente: auto|clear|cloudy|rain|storm

Comandos de Consumo y Hardware:
  get_watts                Resumen completo: Total, Pared/PSU, CPU, GPU, Monitor, Top y Solar
  get_watts --json         Telemetria JSON completa de todo el sistema
  get_watts --raw          Solo Watts totales en formato numerico puro
  status                   Alias de get_watts (tarjeta completa)
  obtain W [--cpu|--gpu]   Consumo en Watts (total, --cpu, --gpu, --basal, --disk, --monitor, --temp)

API Local directa (sin ejecucion de binarios, puerto 52415):
  http://127.0.0.1:52415/api/battery   (JSON bateria y tiempo aprox)
  http://127.0.0.1:52415/api/solar     (JSON generacion solar y clima)
  http://127.0.0.1:52415/api/status    (JSON completo)
  \\.\pipe\PowerMonitor-Hardware       (Named Pipe, enviar 'GET\n' o 'BATTERY\n')");
    }
}
