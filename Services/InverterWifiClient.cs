using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public sealed class InverterWifiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly MonitorConfig _config;
    private CancellationTokenSource? _cts;
    private Task? _pollLoopTask;

    public bool IsConnected { get; private set; }
    public float? LivePvWatts { get; private set; }
    public int? LiveBatteryPercent { get; private set; }
    public float? LiveGridWatts { get; private set; }
    public string StatusMessage { get; private set; } = "Desconectado";
    public DateTime LastUpdate { get; private set; } = DateTime.MinValue;

    public event Action? OnTelemetryReceived;

    public InverterWifiClient(MonitorConfig config)
    {
        _config = config;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    }

    public void Start()
    {
        Stop();
        if (!_config.InverterWifiEnabled || string.IsNullOrWhiteSpace(_config.InverterWifiEndpointUrl))
        {
            StatusMessage = "Inversor WiFi desactivado";
            return;
        }

        _cts = new CancellationTokenSource();
        _pollLoopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
            _cts?.Dispose();
        }
        catch { }
        _cts = null;
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (_config.InverterWifiEnabled && !string.IsNullOrWhiteSpace(_config.InverterWifiEndpointUrl))
            {
                await QueryInverterAsync(ct);
            }

            int delaySeconds = Math.Clamp(_config.InverterWifiPollSeconds, 3, 120);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<bool> QueryInverterAsync(CancellationToken ct = default)
    {
        string url = _config.InverterWifiEndpointUrl.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "http://" + url;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(_config.InverterWifiAuthToken))
            {
                req.Headers.Add("Authorization", $"Bearer {_config.InverterWifiAuthToken.Trim()}");
            }

            using var resp = await _http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                IsConnected = false;
                StatusMessage = $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}";
                return false;
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            ParseInverterJson(json);

            IsConnected = true;
            LastUpdate = DateTime.Now;
            StatusMessage = $"En línea ({LastUpdate:HH:mm:ss})";
            OnTelemetryReceived?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            IsConnected = false;
            StatusMessage = $"Error: {ex.Message}";
            return false;
        }
    }

    private void ParseInverterJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // 1. Home Assistant REST API format (ej: {"state": "1540.2", "attributes": {"unit_of_measurement": "W"}})
            if (root.TryGetProperty("state", out var stateEl) && float.TryParse(stateEl.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float haVal))
            {
                LivePvWatts = haVal;
                return;
            }

            // 2. Formato genérico de Inversores / Shelly / Deye / Solarman / Fronius
            // Buscar Solar / PV Watts
            float? pv = FindFloatProperty(root, "pv", "solar", "solar_power", "pv_power", "power", "active_power", "ppv");
            if (pv.HasValue) LivePvWatts = pv.Value;

            // Buscar Batería %
            int? bat = (int?)FindFloatProperty(root, "battery", "soc", "battery_soc", "battery_percent", "bat_soc");
            if (bat.HasValue) LiveBatteryPercent = Math.Clamp(bat.Value, 0, 100);

            // Buscar Red Watts
            float? grid = FindFloatProperty(root, "grid", "grid_power", "grid_watts", "feed_in_power");
            if (grid.HasValue) LiveGridWatts = grid.Value;
        }
        catch { }
    }

    private static float? FindFloatProperty(JsonElement elem, params string[] propertyNames)
    {
        if (elem.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in propertyNames)
            {
                if (elem.TryGetProperty(name, out var val))
                {
                    if (val.ValueKind == JsonValueKind.Number && val.TryGetSingle(out float num)) return num;
                    if (val.ValueKind == JsonValueKind.String && float.TryParse(val.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float sNum)) return sNum;
                }
            }

            // Búsqueda en primer nivel de sub-objetos (ej: root.data.power o root.params.power)
            foreach (var prop in elem.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    var nested = FindFloatProperty(prop.Value, propertyNames);
                    if (nested.HasValue) return nested;
                }
            }
        }
        return null;
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}
