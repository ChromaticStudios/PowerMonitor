using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PowerMonitor.Services;

/// <summary>
/// Servidor HTTP/1.1 REST local ultracompacto en http://127.0.0.1:52415/.
/// Usa TcpListener directo sobre Loopback (no requiere permisos de Administrador ni netsh urlacl).
/// Permite a cualquier IA, script, sandbox o herramienta local consultar telemetría de consumo,
/// generación solar, clima y autonomía de batería mediante curl / Invoke-RestMethod / fetch.
/// </summary>
public sealed class LocalApiServer : IDisposable
{
    public const int DEFAULT_PORT = 52415;

    private readonly int _port;
    private readonly Func<HardwarePayload> _buildPayload;
    private readonly Func<bool>? _isTelemetryEnabled;

    private TcpListener? _listenerV4;
    private TcpListener? _listenerV6;
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _disposed;

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public LocalApiServer(
        Func<HardwarePayload> buildPayload,
        Func<bool>? isTelemetryEnabled = null,
        int port = DEFAULT_PORT)
    {
        _buildPayload = buildPayload;
        _isTelemetryEnabled = isTelemetryEnabled;
        _port = port > 0 ? port : DEFAULT_PORT;
    }

    public int Port => _port;
    public bool IsRunning => _running;

    public void Start()
    {
        if (_running || _disposed) return;
        _cts = new CancellationTokenSource();

        try
        {
            _listenerV4 = new TcpListener(IPAddress.Loopback, _port);
            _listenerV4.Start();
            _running = true;
            _ = Task.Run(() => AcceptLoopAsync(_listenerV4, _cts.Token));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[LocalAPI] Error IPv4 en puerto {_port}: {ex.Message}");
        }

        try
        {
            // Escuchar también en [::1] para que 'http://localhost:52415' responda al instante en Windows sin timeout IPv6
            _listenerV6 = new TcpListener(IPAddress.IPv6Loopback, _port);
            _listenerV6.Start();
            _running = true;
            _ = Task.Run(() => AcceptLoopAsync(_listenerV6, _cts.Token));
        }
        catch { /* IPv6 puede estar deshabilitado en el sistema */ }

        if (!_running)
        {
            try { _cts.Dispose(); } catch { }
            _cts = null;
        }
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        try { _cts?.Cancel(); } catch { }
        try { _listenerV4?.Stop(); } catch { }
        try { _listenerV6?.Stop(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _listenerV4 = null;
        _listenerV6 = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleRequestAsync(client, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (ct.IsCancellationRequested) { break; }
            catch { await Task.Delay(100, ct).ConfigureAwait(false); }
        }
    }

    private async Task HandleRequestAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);

                string? requestLine = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                // Consumir headers restantes sin bloquear
                while (true)
                {
                    string? header = await reader.ReadLineAsync(ct);
                    if (string.IsNullOrEmpty(header)) break;
                }

                string[] parts = requestLine.Split(' ');
                string method = parts.Length > 0 ? parts[0].ToUpperInvariant() : "GET";
                string rawPath = parts.Length > 1 ? parts[1] : "/";
                string path = rawPath.Split('?')[0].TrimEnd('/').ToLowerInvariant();
                if (string.IsNullOrEmpty(path)) path = "/";

                if (method == "OPTIONS")
                {
                    await WriteResponseAsync(stream, "204 No Content", "");
                    return;
                }

                if (path is "/api/health" or "/health")
                {
                    await WriteJsonAsync(stream, "200 OK", "{\"status\":\"ok\",\"service\":\"PowerMonitor\",\"port\":" + _port + "}");
                    return;
                }

                if (_isTelemetryEnabled?.Invoke() == false)
                {
                    await WriteJsonAsync(stream, "503 Service Unavailable", "{\"status\":\"disabled\",\"message\":\"Telemetry disabled in settings\"}");
                    return;
                }

                var payload = _buildPayload();

                if (path is "/api/battery" or "/battery" or "/api/solar" or "/solar")
                {
                    var bat = BatteryStatusPayload.FromHardware(payload);
                    await WriteJsonAsync(stream, "200 OK", JsonSerializer.Serialize(bat, _jsonOpts));
                    return;
                }

                if (path is "/" or "/api/status" or "/status" or "/api" or "/api/all")
                {
                    await WriteJsonAsync(stream, "200 OK", JsonSerializer.Serialize(payload, _jsonOpts));
                    return;
                }

                await WriteJsonAsync(stream, "404 Not Found", "{\"error\":\"Endpoint not found\",\"endpoints\":[\"/api/status\",\"/api/battery\",\"/api/solar\",\"/api/health\"]}");
            }
            catch { }
        }
    }

    private static Task WriteJsonAsync(NetworkStream stream, string status, string json)
        => WriteResponseAsync(stream, status, json, "application/json; charset=utf-8");

    private static async Task WriteResponseAsync(NetworkStream stream, string status, string body, string contentType = "text/plain; charset=utf-8")
    {
        byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
        string headers =
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Access-Control-Allow-Methods: GET, OPTIONS\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes);
        if (bodyBytes.Length > 0)
            await stream.WriteAsync(bodyBytes);
        await stream.FlushAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
