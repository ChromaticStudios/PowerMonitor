using DiscordRPC;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

/// <summary>
/// Discord Rich Presence — cliente singleton global.
/// Optimizaciones:
/// - Solo actualiza cuando los valores cambian más de 1W (evita spam a la API)
/// - Respeta el intervalo configurable (10s–600s)
/// - Un solo client global: no se recrea en cada tick
/// - Si Discord no está abierto, falla silenciosamente
/// </summary>
public sealed class DiscordRpcService : IDisposable
{
    private DiscordRpcClient? _client;
    private readonly MonitorConfig _config;

    private float _lastWatts = -99f;
    private DateTime _lastUpdate = DateTime.MinValue;
    private bool _initialized = false;

    public DiscordRpcService(MonitorConfig config)
    {
        _config = config;
        if (config.DiscordRpcEnabled)
            TryInitialize();
    }

    private void TryInitialize()
    {
        try
        {
            _client = new DiscordRpcClient(_config.DiscordAppId);
            
            // ⚡ FIX: Registrar esquema de URI para poder usar Secrets y botones
            _client.RegisterUriScheme();

            _client.OnReady += (_, e) => System.Diagnostics.Debug.WriteLine($"[Discord] Conectado como {e.User.Username}");
            _client.OnError += (_, e) => System.Diagnostics.Debug.WriteLine($"[Discord] Error: {e.Message}");
            _client.OnClose += (_, e) => System.Diagnostics.Debug.WriteLine($"[Discord] Cerrado: {e.Reason}");
            _client.Initialize();
            _initialized = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Discord] No se pudo inicializar: {ex.Message}");
            _client?.Dispose();
            _client = null;
            _initialized = false;
        }
    }

    /// <summary>
    /// Actualiza la presencia. Respeta el intervalo configurado y solo actualiza
    /// cuando hay un cambio significativo en el consumo (≥1W).
    /// </summary>
    public void Update(float totalWatts, float? cpuWatts, float? gpuWatts, float monthlyCost)
    {
        if (!_config.DiscordRpcEnabled || _client is null || !_initialized) return;

        var now = DateTime.Now;
        var interval = TimeSpan.FromSeconds(Math.Clamp(_config.DiscordUpdateIntervalSeconds, 10, 600));
        bool diffW = Math.Abs(totalWatts - _lastWatts) >= 1f;
        bool elapsed = (now - _lastUpdate) >= interval;

        if (!diffW && !elapsed) return; // nada cambió y no pasó el intervalo

        _lastWatts = totalWatts;
        _lastUpdate = now;

        try
        {
            // Optimización: Interpolación directa para evitar copias de memoria innecesarias
            string state = $"⚡ {totalWatts:F1} W consumo total";
            string detail = $"CPU: {cpuWatts?.ToString("F1") ?? "N/D"}W | GPU: {gpuWatts?.ToString("F1") ?? "N/D"}W";

            _client.SetPresence(new RichPresence
            {
                State = state,
                Details = detail,
                Timestamps = Timestamps.Now,
                Assets = new Assets
                {
                    LargeImageKey = "power_monitor_logo",
                    SmallImageKey = "chromatic_studios_black"
                },
                Buttons = new[]
                {
                    new DiscordRPC.Button
                    {
                        Label = "Descargar PowerMonitor",
                        Url   = _config.DiscordDownloadUrl
                    }
                },
                Secrets = new Secrets
                {
                    JoinSecret = "MTI4NzM0OjFpMmhuZToxMjMxMjM=" 
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Discord] Error al actualizar presencia: {ex.Message}");
        }
    }

    /// <summary>Activar Discord RPC en caliente (desde el switch en Configuración).</summary>
    public void Enable()
    {
        if (_initialized) return;
        TryInitialize();
    }

    /// <summary>Desactivar Discord RPC en caliente y limpiar la presencia.</summary>
    public void Disable()
    {
        if (!_initialized || _client is null) return;
        try
        {
            _client.ClearPresence();
            _client.Dispose();
        }
        catch { }
        finally
        {
            _client = null;
            _initialized = false;
        }
    }

    public void Dispose()
    {
        try
        {
            _client?.ClearPresence();
            _client?.Dispose();
        }
        catch { }
    }
}
