using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PowerMonitor.Config;
using PowerMonitor.Hardware;

namespace PowerMonitor.Services.Enterprise;

/// <summary>
/// Cliente ligero y headless para PowerMonitor Enterprise (0.3.0).
/// Se ejecuta en cada PC de la red local o remota sin interfaz gráfica,
/// lee los sensores con HardwareReader y transmite la telemetría periódicamente al servidor central.
/// </summary>
public sealed class EnterpriseClient : IDisposable
{
    private readonly MonitorConfig _config;
    private readonly string _serverHost;
    private readonly int _serverPort;
    private readonly string _department;
    private readonly string _clientTag;
    private readonly int _intervalSeconds;

    private readonly ConcurrentQueue<EnterpriseTelemetryPacket> _buffer = new();
    private const int MAX_BUFFER_SIZE = 1000;

    private CancellationTokenSource? _cts;
    private Task? _workerTask;
    private bool _disposed;

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public event Action<EnterpriseTelemetryPacket>? TelemetrySent;
    public event Action<string>? LogMessage;

    public bool IsConnected { get; private set; }

    public EnterpriseClient(
        MonitorConfig config,
        string? serverHost = null,
        int? serverPort = null,
        string? department = null,
        string? clientTag = null,
        int? intervalSeconds = null)
    {
        _config = config;
        _serverHost = !string.IsNullOrWhiteSpace(serverHost) ? serverHost.Trim('}', '{', '"', '\'', ' ') : config.EnterpriseServerHost;
        _serverPort = serverPort is > 0 ? serverPort.Value : config.EnterpriseServerPort;
        _department = !string.IsNullOrWhiteSpace(department) ? department.Trim('}', '{', '"', '\'', ' ') : config.EnterpriseDepartment;
        _clientTag = !string.IsNullOrWhiteSpace(clientTag) ? clientTag.Trim('}', '{', '"', '\'', ' ') : config.EnterpriseClientTag;
        _intervalSeconds = intervalSeconds is >= 1 ? intervalSeconds.Value : Math.Max(1, config.EnterpriseIntervalSeconds);
    }

    public void Start()
    {
        if (_workerTask != null || _disposed) return;
        _cts = new CancellationTokenSource();
        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
        LogMessage?.Invoke($"[EnterpriseClient] Iniciado. Destino: {_serverHost}:{_serverPort} (Intervalo: {_intervalSeconds}s)");
    }

    public void Stop()
    {
        if (_cts != null && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
            try { _workerTask?.Wait(2000); } catch { }
            _cts.Dispose();
            _cts = null;
        }
        _workerTask = null;
        IsConnected = false;
        LogMessage?.Invoke("[EnterpriseClient] Detenido.");
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        HardwareReader? reader = null;
        TcpClient? client = null;
        StreamWriter? writer = null;

        try
        {
            reader = new HardwareReader(_config);

            while (!ct.IsCancellationRequested)
            {
                // 1. Muestrear hardware local
                EnterpriseTelemetryPacket packet;
                try
                {
                    var snap = reader.ReadCurrentWatts();
                    float psuFactor = _config.GetPsuFactor();
                    packet = new EnterpriseTelemetryPacket
                    {
                        MachineName = Environment.MachineName,
                        ClientTag = string.IsNullOrWhiteSpace(_clientTag) ? Environment.MachineName : _clientTag,
                        Department = string.IsNullOrWhiteSpace(_department) ? "General" : _department,
                        TimestampUtc = DateTime.UtcNow,
                        Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64).ToString(@"d\d\ hh\:mm\:ss"),
                        CpuModel = snap.CpuModelName,
                        GpuModel = snap.GpuModelName,
                        CpuWatts = snap.CpuWatts,
                        GpuWatts = snap.GpuWatts,
                        DiskWatts = snap.DiskWatts,
                        BasalWatts = snap.BasalWatts,
                        TotalWatts = snap.TotalWatts,
                        CpuTempC = snap.CpuTempC,
                        GpuTempC = snap.GpuTempC,
                        PsuFactor = psuFactor,
                        WallWatts = snap.TotalWatts * psuFactor
                    };
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"[EnterpriseClient] Error al leer hardware: {ex.Message}");
                    await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), ct);
                    continue;
                }

                // 2. Encolar en buffer local
                if (_buffer.Count < MAX_BUFFER_SIZE)
                {
                    _buffer.Enqueue(packet);
                }

                // 3. Conectar al servidor si no estamos conectados
                if (client == null || !client.Connected || writer == null)
                {
                    IsConnected = false;
                    try
                    {
                        writer?.Dispose();
                        client?.Dispose();

                        client = new TcpClient();
                        client.NoDelay = true;
                        client.SendTimeout = 4000;
                        client.ReceiveTimeout = 4000;

                        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        connectCts.CancelAfter(3000);

                        await client.ConnectAsync(_serverHost, _serverPort, connectCts.Token);
                        var stream = client.GetStream();
                        writer = new StreamWriter(stream, System.Text.Encoding.UTF8) { AutoFlush = true };
                        IsConnected = true;
                        LogMessage?.Invoke($"[EnterpriseClient] ¡Conexión establecida con éxito hacia {_serverHost}:{_serverPort}!");
                    }
                    catch (Exception ex)
                    {
                        IsConnected = false;
                        if (ex is OperationCanceledException or TaskCanceledException)
                        {
                            LogMessage?.Invoke($"[EnterpriseClient] Tiempo de espera agotado al conectar con '{_serverHost}:{_serverPort}'. Verifica que la IP sea correcta y que el Firewall de Windows permita el puerto {_serverPort} en el servidor. Reintentando...");
                        }
                        else if (ex is SocketException sockEx && sockEx.SocketErrorCode == SocketError.ConnectionRefused)
                        {
                            LogMessage?.Invoke($"[EnterpriseClient] Conexión rechazada en '{_serverHost}:{_serverPort}'. Verifica que 'powermonitor server' esté iniciado y escuchando en esa máquina. Reintentando...");
                        }
                        else
                        {
                            LogMessage?.Invoke($"[EnterpriseClient] No se pudo conectar a '{_serverHost}:{_serverPort}' ({ex.Message}). Reintentando...");
                        }
                        await Task.Delay(TimeSpan.FromSeconds(Math.Max(3, _intervalSeconds)), ct);
                        continue;
                    }
                }

                // 4. Vaciar buffer transmitiendo al servidor
                try
                {
                    while (_buffer.TryPeek(out var bufferedPacket))
                    {
                        var json = JsonSerializer.Serialize(bufferedPacket, _jsonOpts);
                        await writer.WriteLineAsync(json.AsMemory(), ct);
                        _buffer.TryDequeue(out _);
                        TelemetrySent?.Invoke(bufferedPacket);
                    }
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"[EnterpriseClient] Error de transmisión: {ex.Message}");
                    IsConnected = false;
                    try { writer?.Dispose(); } catch { }
                    try { client?.Dispose(); } catch { }
                    writer = null;
                    client = null;
                }

                // 5. Esperar intervalo
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(_intervalSeconds), ct);
                }
                catch (OperationCanceledException) { break; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogMessage?.Invoke($"[EnterpriseClient] Excepción crítica: {ex.Message}");
        }
        finally
        {
            try { writer?.Dispose(); } catch { }
            try { client?.Dispose(); } catch { }
            try { reader?.Dispose(); } catch { }
            IsConnected = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
