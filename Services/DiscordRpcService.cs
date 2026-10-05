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
    }

    // ── API pública ───────────────────────────────────────────────────────────

    public void Enable()
    {
        if (_initialized || _disposed) return;
        TryInitialize();
        _reconnectTimer.Start(); // sigue intentando aunque falle ahora
    }

    public void Disable()
    {
        _reconnectTimer.Stop();
        TearDown();
    }

    /// <summary>
    /// Actualiza la presencia. Respeta el intervalo configurado y solo actualiza
    /// cuando hay un cambio ≥1W o pasó el tiempo configurado.
    /// </summary>
    public void Update(float totalWatts, float? cpuWatts, float? gpuWatts, float monthlyCost)
    {
        if (!_config.DiscordRpcEnabled || _client is null || !_initialized) return;

        var now = DateTime.Now;
        var interval = TimeSpan.FromSeconds(Math.Clamp(_config.DiscordUpdateIntervalSeconds, 10, 600));
        bool changed = Math.Abs(totalWatts - _lastWatts) >= 1f;
        bool elapsed = (now - _lastUpdate) >= interval;

        if (!changed && !elapsed) return;

        _lastWatts = totalWatts;
        _lastUpdate = now;

        try
        {
            // Interpolación de formatos configurables
            string detail = FormatString(_config.DiscordDetailFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost);
            string state = FormatString(_config.DiscordStateFormat, totalWatts, cpuWatts, gpuWatts, monthlyCost);

            _client.SetPresence(new RichPresence
            {
                Details = detail,
                State = state,
                Timestamps = Timestamps.Now,
                Assets = new Assets
                {
                    LargeImageKey = ASSET_LARGE,
                    LargeImageText = "PowerMonitor by Chromatic Studios",
                    SmallImageKey = ASSET_SMALL,
                    SmallImageText = "Chromatic Studios"
                },
                Buttons = new[]
                {
                    new DiscordRPC.Button
                    {
                        Label = "⬇ Descargar PowerMonitor",
                        Url   = _config.DiscordDownloadUrl
                    }
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Discord] Error al actualizar presencia: {ex.Message}");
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

        // Verificar si Discord está corriendo antes de intentar conectar
        if (!IsDiscordProcessRunning())
        {
            System.Diagnostics.Debug.WriteLine("[Discord] No detectado, esperando...");
            return; // El timer lo va a reintentar en 60s
        }

        try
        {
            _client = new DiscordRpcClient(_config.DiscordAppId)
            {
                // Logger = null // Descomentar para silenciar logs internos de la librería
                SkipIdenticalPresence = true
            };

            _client.OnReady += (_, e) =>
                    System.Diagnostics.Debug.WriteLine($"[Discord] Conectado como {e.User.Username}");


            _client.OnClose += (_, e) =>
            {
                System.Diagnostics.Debug.WriteLine($"[Discord] Cerrado: {e.Reason}");
                // Discord se cerró → marcar como no inicializado para que el timer reconecte
                _initialized = false;
            };

            _client.OnError += (_, e) =>
                System.Diagnostics.Debug.WriteLine($"[Discord] Error: {e.Message}");

            // OnConnectionFailed: Discord se fue mientras estábamos conectados
            _client.OnConnectionFailed += (_, _) =>
            {
                System.Diagnostics.Debug.WriteLine("[Discord] Conexión perdida, reintentando en 60s...");
                _initialized = false;
                TearDown(); // Liberar el cliente actual
                // El timer de reconexión ya está corriendo, va a llamar TryInitialize de nuevo
            };

            _client.RegisterUriScheme();
            _client.Initialize();
            _initialized = true;
            System.Diagnostics.Debug.WriteLine("[Discord] Cliente inicializado.");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Discord] No se pudo inicializar: {ex.Message}");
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

    /// <summary>
    /// Detecta si Discord está corriendo chequeando nombres de proceso conocidos.
    /// Mucho más rápido y limpio que intentar conectar al pipe directamente.
    /// </summary>
    private static bool IsDiscordProcessRunning()
    {
        // Nombres de proceso de todas las variantes de Discord
        ReadOnlySpan<string> names = ["Discord", "DiscordPTB", "DiscordCanary", "DiscordDevelopment"];

        try
        {
            foreach (var name in names)
            {
                var procs = System.Diagnostics.Process.GetProcessesByName(name);
                if (procs.Length > 0)
                {
                    // Dispose de los objetos Process para evitar handle leak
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
    /// Soporta: {watts}, {cpu}, {gpu}, {cost}
    /// </summary>
    private static string FormatString(string fmt, float watts, float? cpu, float? gpu, float cost)
    {
        return fmt
            .Replace("{watts}", $"{watts:F1}")
            .Replace("{cpu}", cpu.HasValue ? $"{cpu.Value:F1}" : "N/D")
            .Replace("{gpu}", gpu.HasValue ? $"{gpu.Value:F1}" : "N/D")
            .Replace("{cost}", $"{cost:N0}");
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