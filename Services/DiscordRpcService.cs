using DiscordRPC;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

/// <summary>
/// Discord Rich Presence con detección de proceso antes de inicializar.
/// 
/// FIX CRÍTICO: el cliente original intentaba conectar los 10 pipes de Discord
/// (discord-ipc-0 a discord-ipc-9) cada ~5 segundos cuando Discord no estaba abierto,
/// generando ~10 TimeoutException por ciclo que spameaban el debug output.
/// 
/// Solución: verificar si Discord corre ANTES de llamar Initialize().
/// Un timer de reconexión intenta cada 60s cuando Discord no está disponible.
/// Cuando Discord se cierra, el cliente lo detecta solo y el timer vuelve a intentar.
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    private DiscordRpcClient? _client;
    private readonly MonitorConfig _config;
    private readonly System.Timers.Timer _reconnectTimer;

    private float _lastWatts = -99f;
    private DateTime _lastUpdate = DateTime.MinValue;
    private bool _initialized = false;
    private bool _disposed = false;

    // Assets subidos al portal de Discord Developer
    // App ID: 1500322960148402257
    private const string ASSET_LARGE = "power_monitor_logo";
    private const string ASSET_SMALL = "chromatic_studios_black";
    private const string ASSET_LARGE_BY = "power_monitor_by_chromatic"; // alternativo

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

    // ── API pública ───────────────────────────────────────────────────────────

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
    /// Actualiza la presencia con todas las métricas de hardware y gaming disponibles.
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
        float fpsPerWatt = 0f)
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
        _hasCachedData = true;

        if (!_config.DiscordRpcEnabled || _client is null || !_initialized) return;

        var now = DateTime.Now;
        var interval = TimeSpan.FromSeconds(Math.Clamp(_config.DiscordUpdateIntervalSeconds, 10, 600));
        bool changed = Math.Abs(totalWatts - _lastWatts) >= 1f;
        bool elapsed = (now - _lastUpdate) >= interval;

        if (!changed && !elapsed) return;

        _lastWatts = totalWatts;
        _lastUpdate = now;

        PushPresence(totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt);
    }

    public void UpdateActivityType()
    {
        if (_hasCachedData && _client != null && _initialized)
        {
            PushPresence(_cachedWatts, _cachedCpu, _cachedGpu, _cachedCost, _cachedCpuTemp, _cachedGpuTemp, _cachedBasal, _cachedWall, _cachedGame, _cachedFps, _cachedFpsWatt);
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
            _ => ActivityType.Watching // Default: Viendo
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
        float fpsPerWatt)
    {
        if (_client == null || !_initialized) return;

        string detail = FormatString(_config.DiscordDetailFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt);
        string state = FormatString(_config.DiscordStateFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost, cpuTempC, gpuTempC, basalWatts, wallWatts, gameName, fps, fpsPerWatt);
        ActivityType actType = GetActivityType();

        try
        {
            _client.SetPresence(new RichPresence
            {
                Type = actType,
                Details = detail,
                State = state,
                Timestamps = Timestamps.Now,
                Assets = new Assets
                {
                    LargeImageKey = ASSET_LARGE,
                    LargeImageText = $"PowerMonitor ({_config.GetPsuEfficiencyDisplay()})",
                    SmallImageKey = ASSET_SMALL,
                    SmallImageText = "Chromatic Studios"
                },
                Buttons = new[]
                {
                    new DiscordRPC.Button
                    {
                        Label = "Descargar PowerMonitor",
                        Url   = string.IsNullOrWhiteSpace(_config.DiscordDownloadUrl) ? "https://github.com/SoyLevita/PowerMonitor" : _config.DiscordDownloadUrl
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
                    Timestamps = Timestamps.Now
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Discord] Error al actualizar presencia: {ex.Message}");
            }
        }
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    /// <summary>
    /// FIX: Verifica si Discord está corriendo ANTES de llamar Initialize().
    /// Sin esto, el cliente genera ~10 TimeoutException cada 5s cuando Discord no está abierto.
    /// </summary>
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
                    PushPresence(_cachedWatts, _cachedCpu, _cachedGpu, _cachedCost, _cachedCpuTemp, _cachedGpuTemp, _cachedBasal, _cachedWall, _cachedGame, _cachedFps, _cachedFpsWatt);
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
                TearDown();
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
    /// Interpola los placeholders del formato configurado en el portal de Discord.
    /// Soporta: {watts}, {wall}, {cpu}, {gpu}, {cpu_temp}, {gpu_temp}, {basal}, {cost}, {psu}, {game}, {fps}, {fps_watt}, {pc}, {price}, {currency}, {uptime}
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
        float fpsPerWatt)
    {
        if (string.IsNullOrWhiteSpace(fmt)) return "";

        float effectiveWall = wallWatts ?? (watts * _config.GetPsuFactor());
        string psuName = _config.GetPsuEfficiencyDisplay();
        string currency = string.IsNullOrWhiteSpace(_config.CurrencySymbol) ? "ARS" : _config.CurrencySymbol;

        var uptimeTs = TimeSpan.FromMilliseconds(Environment.TickCount64);
        string uptimeStr = uptimeTs.TotalHours >= 1 ? $"{(int)uptimeTs.TotalHours}h {uptimeTs.Minutes}m" : $"{uptimeTs.Minutes}m";

        return fmt
            .Replace("{watts}", $"{watts:F1}")
            .Replace("{wall}", $"{effectiveWall:F1}")
            .Replace("{wall_watts}", $"{effectiveWall:F1}")
            .Replace("{cpu}", cpu.HasValue ? $"{cpu.Value:F1}" : "N/D")
            .Replace("{gpu}", gpu.HasValue ? $"{gpu.Value:F1}" : "N/D")
            .Replace("{cpu_temp}", cpuTemp.HasValue ? $"{cpuTemp.Value:F0}°C" : "N/D")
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
            .Replace("{fps_watt}", fpsPerWatt > 0 ? $"{fpsPerWatt:F2}" : "0");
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