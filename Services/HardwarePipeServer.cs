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

    private readonly Func<SensorSnapshot> _getSnapshot;
    private readonly Func<string>         _getUptime;
    private readonly Func<string>         _getTopProcess;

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
        Func<SensorSnapshot> getSnapshot,
        Func<string>         getUptime,
        Func<string>         getTopProcess)
    {
        _getSnapshot   = getSnapshot;
        _getUptime     = getUptime;
        _getTopProcess = getTopProcess;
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

            if (cmd != "GET") return;

            var snap    = _getSnapshot();
            var payload = new HardwarePayload
            {
                Timestamp  = DateTime.Now,
                CpuName    = snap.CpuModelName,
                GpuName    = snap.GpuModelName,
                CpuWatts   = snap.CpuWatts,
                GpuWatts   = snap.GpuWatts,
                DiskWatts  = snap.DiskWatts,
                BasalWatts = snap.BasalWatts,
                DramWatts  = snap.BasalDetail.DramWatts,
                MotherboardWatts = snap.BasalDetail.MotherboardWatts,
                FansWatts  = snap.BasalDetail.FansWatts,
                UsbWatts   = snap.BasalDetail.UsbWatts,
                MiscWatts  = snap.BasalDetail.MiscWatts,
                TotalWatts = snap.TotalWatts,
                CpuTempC   = snap.CpuTempC,
                GpuTempC   = snap.GpuTempC,
                GpuIsIgpu  = snap.GpuIncludedInCpu,
                Uptime     = _getUptime(),
                TopProcess = _getTopProcess(),
            };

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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}

/// <summary>
/// Payload serializado como JSON que recibe JARVIS.
/// { get; set; } para que System.Text.Json deserialice sin source generator.
/// </summary>
public sealed class HardwarePayload
{
    public DateTime Timestamp        { get; set; }
    public string   CpuName          { get; set; } = "";
    public string   GpuName          { get; set; } = "";
    public float?   CpuWatts         { get; set; }
    public float?   GpuWatts         { get; set; }
    public float    DiskWatts        { get; set; }
    public float    BasalWatts       { get; set; }
    public float    DramWatts        { get; set; }
    public float    MotherboardWatts { get; set; }
    public float    FansWatts        { get; set; }
    public float    UsbWatts         { get; set; }
    public float    MiscWatts        { get; set; }
    public float    TotalWatts       { get; set; }
    public float?   CpuTempC         { get; set; }
    public float?   GpuTempC         { get; set; }
    public bool     GpuIsIgpu        { get; set; }
    public string   Uptime           { get; set; } = "";
    public string   TopProcess       { get; set; } = "";
}