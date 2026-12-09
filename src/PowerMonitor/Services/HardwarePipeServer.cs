using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using PowerMonitor.Hardware;

namespace PowerMonitor.Services;

/// <summary>
/// Named Pipe server "PowerMonitor-Hardware".
/// JARVIS se conecta, manda "GET\n", recibe JSON con todos los sensores y desconecta.
/// Overhead: ~2 MB RAM, 0% CPU idle.
/// Se puede activar/desactivar desde config sin reiniciar la app.
/// </summary>
public sealed class HardwarePipeServer : IDisposable
{
    public const string PIPE_NAME = "PowerMonitor-Hardware";

    private readonly Func<SensorSnapshot>        _getSnapshot;
    private readonly Func<string>                _getUptime;
    private readonly Func<string>                _getTopProcess;
    private readonly Func<bool>?                 _isTelemetryEnabled;
    private readonly Func<SolarBatterySnapshot?>? _getSolarSnapshot;
    private readonly Func<WeatherAlertSnapshot?>? _getWeatherSnapshot;

    // NO readonly: necesita reasignarse en Stop()/Start()
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _disposed;

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        WriteIndented        = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public HardwarePipeServer(
        Func<SensorSnapshot>         getSnapshot,
        Func<string>                 getUptime,
        Func<string>                 getTopProcess,
        Func<bool>?                  isTelemetryEnabled = null,
        Func<SolarBatterySnapshot?>? getSolarSnapshot   = null,
        Func<WeatherAlertSnapshot?>? getWeatherSnapshot = null)
    {
        _getSnapshot        = getSnapshot;
        _getUptime          = getUptime;
        _getTopProcess      = getTopProcess;
        _isTelemetryEnabled = isTelemetryEnabled;
        _getSolarSnapshot   = getSolarSnapshot;
        _getWeatherSnapshot = getWeatherSnapshot;
    }

    // Evento disparado cuando una segunda instancia solicita mostrar la ventana
    public static event Action? ShowWindowRequested;
    public static event Action? CloseRequested;

    // ── API pública ───────────────────────────────────────────────────────────

    public void Start()
    {
        if (_running || _disposed) return;
        _cts     = new CancellationTokenSource();
        _running = true;
        Task.Run(() => ListenLoopAsync(_cts.Token));
        System.Diagnostics.Debug.WriteLine("[Pipe] Servidor iniciado.");
    }

    public void Stop()
    {
        if (!_running) return;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts     = null;
        _running = false;
        System.Diagnostics.Debug.WriteLine("[Pipe] Servidor detenido.");
    }

    public bool IsRunning => _running;

    // ── Loop interno ──────────────────────────────────────────────────────────

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipeSecurity = new PipeSecurity();
                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid, null),
                    PipeAccessRights.ReadWrite,
                    System.Security.AccessControl.AccessControlType.Allow));
                pipeSecurity.AddAccessRule(new PipeAccessRule(
                    new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null),
                    PipeAccessRights.FullControl,
                    System.Security.AccessControl.AccessControlType.Allow));

                using var pipe = NamedPipeServerStreamAcl.Create(
                    PIPE_NAME,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    inBufferSize: 0,
                    outBufferSize: 0,
                    pipeSecurity);

                await pipe.WaitForConnectionAsync(ct);
                await HandleClientAsync(pipe, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (IOException) { /* pipe desconectada, reescuchar de inmediato */ }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[Pipe] Error loop: {ex.Message}");
                try { await Task.Delay(100, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };

            var command = await reader.ReadLineAsync(ct);
            var cmd = command?.Trim().ToUpperInvariant();
            if (cmd is "SHOW" or "ACTIVATE")
            {
                ShowWindowRequested?.Invoke();
                await writer.WriteLineAsync("OK");
                return;
            }

            if (cmd is "EXIT" or "QUIT" or "CLOSE" or "STOP")
            {
                await writer.WriteLineAsync("OK");
                _ = Task.Run(async () =>
                {
                    await Task.Delay(200);
                    CloseRequested?.Invoke();
                });
                return;
            }

            if (cmd is not ("GET" or "BATTERY" or "SOLAR")) return;

            if (_isTelemetryEnabled?.Invoke() == false)
            {
                await writer.WriteLineAsync("{\"status\":\"disabled\",\"message\":\"Telemetry disabled in settings\"}");
                return;
            }

            var payload = BuildPayload();

            if (cmd is "BATTERY" or "SOLAR")
            {
                var batJson = JsonSerializer.Serialize(BatteryStatusPayload.FromHardware(payload), _jsonOpts);
                await writer.WriteLineAsync(batJson);
                return;
            }

            var json = JsonSerializer.Serialize(payload, _jsonOpts);
            await writer.WriteLineAsync(json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Pipe] HandleClient error: {ex.Message}");
        }
        finally
        {
            try { if (pipe.IsConnected) pipe.Disconnect(); } catch { }
        }
    }

    public HardwarePayload BuildPayload()
    {
        var snap    = _getSnapshot();
        var solar   = _getSolarSnapshot?.Invoke();
        var weather = _getWeatherSnapshot?.Invoke();

        var payload = new HardwarePayload
        {
            Timestamp        = DateTime.Now,
            CpuName          = snap.CpuModelName,
            GpuName          = snap.GpuModelName,
            CpuWatts         = snap.CpuWatts,
            GpuWatts         = snap.GpuWatts,
            DiskWatts        = snap.DiskWatts,
            BasalWatts       = snap.BasalWatts,
            DramWatts        = snap.BasalDetail.DramWatts,
            MotherboardWatts = snap.BasalDetail.MotherboardWatts,
            FansWatts        = snap.BasalDetail.FansWatts,
            UsbWatts         = snap.BasalDetail.UsbWatts,
            MiscWatts        = snap.BasalDetail.MiscWatts,
            MonitorWatts     = snap.BasalDetail.MonitorWatts,
            TotalWatts       = snap.TotalWatts,
            CpuTempC         = snap.CpuTempC,
            GpuTempC         = snap.GpuTempC,
            GpuIsIgpu        = snap.GpuIncludedInCpu,
            Uptime           = _getUptime(),
            TopProcess       = _getTopProcess(),
        };

        PopulateSolarFields(payload, solar, weather);
        return payload;
    }

    public static void PopulateSolarFields(HardwarePayload payload, SolarBatterySnapshot? solar, WeatherAlertSnapshot? weather)
    {
        if (weather != null)
        {
            payload.WeatherCondition   = weather.BadgeText;
            payload.WeatherSolarFactor = weather.SolarGenerationFactor;
        }

        if (solar is { IsConfigured: true } s)
        {
            payload.SolarEnabled            = true;
            payload.IsSolarActive           = s.IsSolarActive;
            payload.IsOnBattery             = s.IsOnBattery;
            payload.BatteryPercent          = (float)Math.Round(s.BatteryPercentValue, 1);
            payload.BatteryRemainingWh      = (float)Math.Round(s.BatteryRemainingWh, 1);
            payload.BatteryTotalWh          = (float)Math.Round(s.BatteryTotalWh, 1);
            payload.BatteryRemainingDisplay = s.BatteryRemainingDisplay;
            payload.BatteryAutonomyDisplay  = s.AutonomyDisplay;
            payload.EstimatedRemainingHours = s.EstimatedRemainingHours.HasValue ? (float)Math.Round(s.EstimatedRemainingHours.Value, 2) : null;
            payload.EstimatedRemainingMinutes = s.EstimatedRemainingHours.HasValue ? (int)Math.Round(s.EstimatedRemainingHours.Value * 60f) : null;
            payload.SolarGenerationWatts    = s.LiveInverterPvWatts.HasValue ? (float)Math.Round(s.LiveInverterPvWatts.Value, 1) : 0f;
            payload.NetBatteryPowerWatts    = (float)Math.Round(s.NetBatteryPowerWatts, 1);
            payload.IsSolarSurplus          = s.IsSolarSurplus;
            payload.SolarBalanceDisplay     = s.SolarBalanceDisplay;
            payload.SolarStatusTitle        = s.StatusTitle;
            if (s.WeatherSolarFactor > 0f && weather == null)
            {
                payload.WeatherSolarFactor = s.WeatherSolarFactor;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}