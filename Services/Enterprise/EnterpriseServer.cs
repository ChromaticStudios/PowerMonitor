using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PowerMonitor.Services.Enterprise;

/// <summary>
/// Servidor central de agregación y monitoreo para PowerMonitor Enterprise (0.3.0).
/// Recibe flujos concurrentes de telemetría por TCP desde múltiples clientes 'PowerMonitor Client'
/// y calcula métricas globales de flota, departamentos y costos sin necesidad de navegador web.
/// </summary>
public sealed class EnterpriseServer : IDisposable
{
    private readonly int _port;
    private readonly ConcurrentDictionary<string, EnterpriseNodeState> _nodes = new(StringComparer.OrdinalIgnoreCase);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _listenTask;
    private bool _disposed;

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public event Action<EnterpriseNodeState>? NodeUpdated;
    public event Action<string>? LogMessage;

    public int Port => _port;
    public bool IsRunning => _listener != null;

    public EnterpriseServer(int port = 52400)
    {
        _port = port > 0 ? port : 52400;
    }

    public void Start()
    {
        if (_listener != null || _disposed) return;
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        _listenTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
        LogMessage?.Invoke($"[EnterpriseServer] Servidor central iniciado en 0.0.0.0:{_port}");
    }

    public void Stop()
    {
        if (_cts != null && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
            try { _listener?.Stop(); } catch { }
            try { _listenTask?.Wait(2000); } catch { }
            _cts.Dispose();
            _cts = null;
        }
        _listener = null;
        _listenTask = null;
        LogMessage?.Invoke("[EnterpriseServer] Servidor central detenido.");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_listener == null) break;
                var tcpClient = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientStreamAsync(tcpClient, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                LogMessage?.Invoke($"[EnterpriseServer] Error de aceptación: {ex.Message}");
                try { await Task.Delay(500, ct); } catch { break; }
            }
        }
    }

    private async Task HandleClientStreamAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        using (var stream = client.GetStream())
        using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
        {
            var endpoint = client.Client.RemoteEndPoint?.ToString() ?? "desconocido";
            LogMessage?.Invoke($"[EnterpriseServer] Cliente conectado desde {endpoint}");

            while (!ct.IsCancellationRequested && client.Connected)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(ct);
                    if (line == null) break; // Cliente desconectado
                }
                catch { break; }

                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    var packet = JsonSerializer.Deserialize<EnterpriseTelemetryPacket>(line, _jsonOpts);
                    if (packet == null) continue;

                    string nodeId = !string.IsNullOrWhiteSpace(packet.ClientTag)
                        ? packet.ClientTag
                        : packet.MachineName;

                    if (string.IsNullOrWhiteSpace(packet.ClientIp))
                    {
                        packet.ClientIp = endpoint;
                    }

                    var node = _nodes.AddOrUpdate(
                        nodeId,
                        id => new EnterpriseNodeState(id, packet),
                        (id, existing) =>
                        {
                            existing.Update(packet);
                            return existing;
                        });

                    NodeUpdated?.Invoke(node);
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"[EnterpriseServer] Error al parsear paquete: {ex.Message}");
                }
            }

            LogMessage?.Invoke($"[EnterpriseServer] Cliente desconectado: {endpoint}");
        }
    }

    // ── Consultas y Métricas de Flota ─────────────────────────────────────────

    public IReadOnlyCollection<EnterpriseNodeState> GetNodes() => _nodes.Values.ToList();

    public int GetOnlineNodesCount() => _nodes.Values.Count(n => n.IsOnline);

    public float GetTotalFleetWatts() => _nodes.Values.Where(n => n.IsOnline).Sum(n => n.LatestPacket.TotalWatts);

    public float GetTotalFleetWallWatts() => _nodes.Values.Where(n => n.IsOnline).Sum(n => n.LatestPacket.WallWatts);

    public float GetTotalFleetKw() => GetTotalFleetWatts() / 1000f;

    public double GetTotalFleetKwh() => _nodes.Values.Sum(n => n.TotalKwhAccumulated);

    public Dictionary<string, float> GetWattsByDepartment()
    {
        return _nodes.Values
            .Where(n => n.IsOnline)
            .GroupBy(n => string.IsNullOrWhiteSpace(n.LatestPacket.Department) ? "General" : n.LatestPacket.Department)
            .ToDictionary(g => g.Key, g => g.Sum(n => n.LatestPacket.TotalWatts));
    }

    /// <summary>
    /// Detecta y enumera todas las interfaces de red activas en la máquina (LAN Ethernet, Wi-Fi, Radmin VPN, Tailscale)
    /// junto con sus direcciones IPv4 locales para facilitar la conexión de nodos clientes.
    /// </summary>
    public static List<(string AdapterName, string IpAddress)> GetLocalNetworkIps()
    {
        var list = new List<(string AdapterName, string IpAddress)>();
        try
        {
            foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                    continue;

                var ipProps = ni.GetIPProperties();
                foreach (var ua in ipProps.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("127.")) continue;
                        if (ip.StartsWith("169.254.") && !ni.Name.Contains("Tailscale", StringComparison.OrdinalIgnoreCase)) continue;
                        list.Add((ni.Name, ip));
                    }
                }
            }
        }
        catch { }
        return list;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
