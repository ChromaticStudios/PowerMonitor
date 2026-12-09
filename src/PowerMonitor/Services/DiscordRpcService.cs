using System;
using DiscordRPC;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

/// <summary>
/// Discord Rich Presence con detección de proceso y actualización controlada por intervalo configurado.
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    private DiscordRpcClient? _client;
    private readonly MonitorConfig _config;
    private readonly System.Timers.Timer _reconnectTimer;

    private DateTime _lastUpdate = DateTime.MinValue;
    private readonly Timestamps _sessionStart = Timestamps.Now;
    private bool _initialized = false;
    private bool _disposed = false;

    // Assets subidos al portal de Discord Developer
    private const string ASSET_LARGE = "power_monitor_logo";
    private const string ASSET_SMALL = "chromatic_studios_black";

    public string StatusText { get; private set; } = "⚪ Desactivado";
    public event Action<string>? StatusChanged;

    private float _cachedWatts = 0f;
    private float? _cachedCpu;
    private float? _cachedGpu;
    private float _cachedCost = 0f;
    private float? _cachedCpuTemp;
    private float? _cachedGpuTemp;
    private float _cachedBasal = 0f;
    private float? _cachedWall;
    private string? _cachedGame;
    private float _cachedFps = 0f;
    private float _cachedFpsWatt = 0f;
    private string _cachedCpuModel = "";
    private string _cachedGpuModel = "";
    private float? _cachedBatteryPct;
    private float? _cachedSolarWatts;
    private string _cachedAutonomy = "";
    private bool _hasCachedData;

    public DiscordRpcService(MonitorConfig config)
    {
        _config = config;

        // Timer de reconexión: intenta cada 60s si Discord no estaba disponible
        _reconnectTimer = new System.Timers.Timer(60_000)
        {
            AutoReset = true
        };
        _reconnectTimer.Elapsed += (_, _) =>
        {
            if (!_initialized && _config.DiscordRpcEnabled)
                TryInitialize();
        };

        if (config.DiscordRpcEnabled)
            Enable();
        else
            SetStatus("⚪ Desactivado en configuración");
    }

    private void SetStatus(string text)
    {
        StatusText = text;
        try { StatusChanged?.Invoke(text); } catch { }
    }

    public void Enable()
    {
        if (_initialized || _disposed) return;
        TryInitialize();
        _reconnectTimer.Start();
    }

    public void Disable()
    {
        _reconnectTimer.Stop();
        TearDown();
        SetStatus("⚪ Desactivado en configuración");
    }

    /// <summary>
    /// Actualiza la presencia respetando rigurosamente el intervalo de segundos configurado.
    /// </summary>
    public void Update(
        float totalWatts,
        float? cpuWatts,
        float? gpuWatts,
        float monthlyCost,
        float? cpuTempC = null,
        float? gpuTempC = null,
        float basalWatts = 0f,
        float? wallWatts = null,
        string? gameName = null,
        float fps = 0f,
        float fpsPerWatt = 0f,
        string? cpuModelName = null,
        string? gpuModelName = null,
        float? batteryPercent = null,
        float? solarWatts = null,
        string? autonomyDisplay = null)
    {
        _cachedWatts = totalWatts;
        _cachedCpu = cpuWatts;
        _cachedGpu = gpuWatts;
        _cachedCost = monthlyCost;
        _cachedCpuTemp = cpuTempC;
        _cachedGpuTemp = gpuTempC;
        _cachedBasal = basalWatts;
        _cachedWall = wallWatts;
        _cachedGame = gameName;
        _cachedFps = fps;
        _cachedFpsWatt = fpsPerWatt;
        _cachedCpuModel = cpuModelName ?? _cachedCpuModel;
        _cachedGpuModel = gpuModelName ?? _cachedGpuModel;
        _cachedBatteryPct = batteryPercent;
        _cachedSolarWatts = solarWatts;
        _cachedAutonomy = autonomyDisplay ?? "";
        _hasCachedData = true;

        if (!_config.DiscordRpcEnabled || _client is null || !_initialized) return;

        var now = DateTime.Now;
        var interval = TimeSpan.FromSeconds(Math.Clamp(_config.DiscordUpdateIntervalSeconds, 10, 600));

        // Respetar estrictamente el intervalo configurado por el usuario (ej: 30s)
        if ((now - _lastUpdate) < interval) return;

        _lastUpdate = now;

        PushPresence(totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt, _cachedCpuModel, _cachedGpuModel);
    }

    public void UpdateActivityType()
    {
        if (_hasCachedData && _client != null && _initialized)
        {
            PushPresence(_cachedWatts, _cachedCpu, _cachedGpu, _cachedCost, _cachedCpuTemp, _cachedGpuTemp, _cachedBasal, _cachedWall, _cachedGame, _cachedFps, _cachedFpsWatt, _cachedCpuModel, _cachedGpuModel);
        }
    }

    private ActivityType GetActivityType()
    {
        string t = (_config.DiscordActivityType ?? "Watching").Trim().ToLowerInvariant();
        return t switch
        {
            "playing" or "juego" or "jugando" => ActivityType.Playing,
            "listening" or "escuchando" or "musica" => ActivityType.Listening,
            "competing" or "compitiendo" or "competir" => ActivityType.Competing,
            _ => ActivityType.Watching
        };
    }

    private void PushPresence(
        float totalWatts,
        float? cpuWatts,
        float? gpuWatts,
        float monthlyCost,
        float? cpuTempC,
        float? gpuTempC,
        float basalWatts,
        float? wallWatts,
        string? gameName,
        float fps,
        float fpsPerWatt,
        string cpuModel,
        string gpuModel)
    {
        if (_client == null || !_initialized) return;

        string detail = FormatString(_config.DiscordDetailFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt, cpuModel, gpuModel);
        string state = FormatString(_config.DiscordStateFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt, cpuModel, gpuModel);
        ActivityType actType = GetActivityType();

        try
        {
            _client.SetPresence(new RichPresence
            {
                Type = actType,
                Details = detail,
                State = state,
                Timestamps = _sessionStart,
                Assets = new Assets
                {
                    LargeImageKey = ASSET_LARGE,
                    LargeImageText = "PowerMonitor - Telemetría de Energía",
                    SmallImageKey = ASSET_SMALL,
                    SmallImageText = "Chromatic Studios"
                },
                Buttons = new[]
                {
                    new DiscordRPC.Button
                    {
                        Label = "Descargar PowerMonitor",
                        Url   = string.IsNullOrWhiteSpace(_config.DiscordDownloadUrl) ? "https://github.com/ChromaticStudios/PowerMonitor" : _config.DiscordDownloadUrl
                    }
                }
            });
        }
        catch
        {
            try
            {
                _client.SetPresence(new RichPresence
                {
                    Type = actType,
                    Details = detail,
                    State = state,
                    Timestamps = _sessionStart
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Discord] Error al actualizar presencia: {ex.Message}");
            }
        }
    }

    private void TryInitialize()
    {
        if (_initialized || _disposed) return;

        if (!IsDiscordProcessRunning())
        {
            SetStatus("⚪ Discord cerrado (esperando...)");
            return;
        }

        try
        {
            SetStatus("🟡 Conectando con Discord...");
            _client = new DiscordRpcClient(_config.DiscordAppId)
            {
                SkipIdenticalPresence = true
            };

            _client.OnReady += (_, e) =>
            {
                SetStatus($"🟢 Conectado ({e.User.Username})");
                if (_hasCachedData)
                {
                    PushPresence(_cachedWatts, _cachedCpu, _cachedGpu, _cachedCost, _cachedCpuTemp, _cachedGpuTemp, _cachedBasal, _cachedWall, _cachedGame, _cachedFps, _cachedFpsWatt, _cachedCpuModel, _cachedGpuModel);
                }
            };

            _client.OnClose += (_, e) =>
            {
                SetStatus($"⚪ Desconectado ({e.Reason})");
                _initialized = false;
            };

            _client.OnError += (_, e) =>
            {
                SetStatus($"⚠️ Error: {e.Message}");
            };

            _client.OnConnectionFailed += (_, _) =>
            {
                SetStatus("⚪ Conexión perdida, reintentando...");
                _initialized = false;
                _ = System.Threading.Tasks.Task.Run(TearDown);
            };

            _client.RegisterUriScheme();
            _client.Initialize();
            _initialized = true;
        }
        catch (Exception ex)
        {
            SetStatus($"❌ Error al inicializar: {ex.Message}");
            _client?.Dispose();
            _client = null;
            _initialized = false;
        }
    }

    private void TearDown()
    {
        try
        {
            _client?.ClearPresence();
            _client?.Dispose();
        }
        catch { }
        finally
        {
            _client = null;
            _initialized = false;
        }
    }

    private static bool IsDiscordProcessRunning()
    {
        ReadOnlySpan<string> names = ["Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment"];

        try
        {
            foreach (var name in names)
            {
                var procs = System.Diagnostics.Process.GetProcessesByName(name);
                if (procs.Length > 0)
                {
                    foreach (var p in procs) p.Dispose();
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Discord] Error chequeando proceso: {ex.Message}");
        }

        return false;
    }

    /// <summary>
    /// Interpola placeholders.
    /// {cpu} es el NOMBRE del procesador, {cpu_w} o {cpuw} son los vatios consumidos.
    /// {gpu} es el NOMBRE de la placa gráfica, {gpu_w} o {gpuw} son los vatios consumidos.
    /// </summary>
    private string FormatString(
        string fmt,
        float watts,
        float? cpu,
        float? gpu,
        float cost,
        float? cpuTemp,
        float? gpuTemp,
        float basal,
        float? wallWatts,
        string? gameName,
        float fps,
        float fpsPerWatt,
        string cpuModel,
        string gpuModel)
    {
        if (string.IsNullOrWhiteSpace(fmt)) return "";

        float effectiveWall = wallWatts ?? (watts * _config.GetPsuFactor());
        string psuName = _config.GetPsuEfficiencyDisplay();
        string currency = string.IsNullOrWhiteSpace(_config.CurrencySymbol) ? "ARS" : _config.CurrencySymbol;

        var uptimeTs = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string uptimeStr = uptimeTs.TotalHours >= 1 ? $"{(int)uptimeTs.TotalHours}h {uptimeTs.Minutes}m" : $"{uptimeTs.Minutes}m";

        string cleanCpuModel = !string.IsNullOrWhiteSpace(cpuModel) ? cpuModel.Trim() : "CPU";
        string cleanGpuModel = !string.IsNullOrWhiteSpace(gpuModel) ? gpuModel.Trim() : "GPU";

        string cpuWStr = cpu.HasValue ? $"{cpu.Value:F1}" : "0.0";
        string gpuWStr = gpu.HasValue ? $"{gpu.Value:F1}" : "0.0";
        string batStr = _cachedBatteryPct.HasValue ? $"{_cachedBatteryPct.Value:F0}%" : "N/D";
        string solarStr = _cachedSolarWatts.HasValue ? $"{_cachedSolarWatts.Value:F0} W" : "0 W";

        return fmt
            .Replace("{watts}", $"{watts:F1}")
            .Replace("{wall}", $"{effectiveWall:F1}")
            .Replace("{wall_watts}", $"{effectiveWall:F1}")
            .Replace("{cpu}W", $"{cpuWStr}W")
            .Replace("{cpu} W", $"{cpuWStr} W")
            .Replace("{gpu}W", $"{gpuWStr}W")
            .Replace("{gpu} W", $"{gpuWStr} W")
            .Replace("{cpu_name}", cleanCpuModel)
            .Replace("{cpu_model}", cleanCpuModel)
            .Replace("{gpu_name}", cleanGpuModel)
            .Replace("{gpu_model}", cleanGpuModel)
            .Replace("{cpu}", cleanCpuModel)
            .Replace("{cpu_w}", cpuWStr)
            .Replace("{cpuw}", cpuWStr)
            .Replace("{cpu_watts}", cpuWStr)
            .Replace("{gpu}", cleanGpuModel)
            .Replace("{gpu_w}", gpuWStr)
            .Replace("{gpuw}", gpuWStr)
            .Replace("{gpu_watts}", gpuWStr)
            .Replace("{cpu_temp}", cpuTemp.HasValue ? $"{cpuTemp.Value:F0}°C" : "N/D")
            .Replace("{gputemp}", gpuTemp.HasValue ? $"{gpuTemp.Value:F0}°C" : "N/D")
            .Replace("{gpu_temp}", gpuTemp.HasValue ? $"{gpuTemp.Value:F0}°C" : "N/D")
            .Replace("{basal}", $"{basal:F1}")
            .Replace("{cost}", $"{cost:N0}")
            .Replace("{currency}", currency)
            .Replace("{price}", $"{_config.GetCurrentPrice():F2}")
            .Replace("{psu}", psuName)
            .Replace("{pc}", Environment.MachineName)
            .Replace("{uptime}", uptimeStr)
            .Replace("{game}", !string.IsNullOrWhiteSpace(gameName) ? gameName : "Escritorio")
            .Replace("{fps}", fps > 0 ? $"{fps:F0}" : "0")
            .Replace("{fps_watt}", fpsPerWatt > 0 ? $"{fpsPerWatt:F2}" : "0")
            .Replace("{battery}", batStr)
            .Replace("{solar}", solarStr)
            .Replace("{autonomy}", string.IsNullOrWhiteSpace(_cachedAutonomy) ? "N/D" : _cachedAutonomy);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _reconnectTimer.Stop();
        _reconnectTimer.Dispose();
        TearDown();
    }
}
