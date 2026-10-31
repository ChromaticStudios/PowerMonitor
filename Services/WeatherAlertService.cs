using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public class WeatherAlertSnapshot
{
    public bool IsStorm { get; set; }
    public int CloudCover { get; set; }
    public int WeatherCode { get; set; }
    public string Description { get; set; } = "Despejado";
    public string BadgeText { get; set; } = "☀️ Despejado";
    public bool IsDay { get; set; } = true;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}

public sealed class WeatherAlertService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(6) };
    private CancellationTokenSource? _cts;
    private Task? _pollLoop;

    public WeatherAlertSnapshot CurrentWeather { get; private set; } = new();
    public event EventHandler<WeatherAlertSnapshot>? WeatherUpdated;

    public void Start(MonitorConfig config)
    {
        Stop();
        if (!config.WeatherAlertsEnabled) return;

        _cts = new CancellationTokenSource();
        _pollLoop = Task.Run(() => PollLoopAsync(config, _cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public async Task RefreshNowAsync(MonitorConfig config)
    {
        try
        {
            double lat = config.WeatherLatitude;
            double lon = config.WeatherLongitude;
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat:F4}&longitude={lon:F4}&current=weather_code,cloud_cover,precipitation,is_day&forecast_days=1";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("PowerMonitor/0.3.0");

            var resp = await _http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("current", out var cur))
                {
                    int code = cur.TryGetProperty("weather_code", out var c) ? c.GetInt32() : 0;
                    int cloud = cur.TryGetProperty("cloud_cover", out var cc) ? cc.GetInt32() : 0;
                    int isDayInt = cur.TryGetProperty("is_day", out var d) ? d.GetInt32() : 1;
                    bool isDay = isDayInt == 1;

                    var snap = ParseWeather(code, cloud, isDay);
                    CurrentWeather = snap;
                    WeatherUpdated?.Invoke(this, snap);
                }
            }
        }
        catch { }
    }

    private async Task PollLoopAsync(MonitorConfig config, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await RefreshNowAsync(config);
            try
            {
                // Consultar cada 15 minutos (900 segundos) para no saturar
                await Task.Delay(TimeSpan.FromMinutes(15), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public static WeatherAlertSnapshot ParseWeather(int code, int cloud, bool isDay)
    {
        bool isStorm = false;
        string desc;
        string badge;

        switch (code)
        {
            case 95:
            case 96:
            case 99:
                isStorm = true;
                desc = "Tormenta eléctrica severa (Riesgo solar alto)";
                badge = "⛈️ Tormenta Eléctrica";
                break;
            case 80:
            case 81:
            case 82:
                isStorm = true;
                desc = "Chaparrones violentos (Radiación solar mínima)";
                badge = "🌧️ Lluvia Torrencial";
                break;
            case 65:
            case 63:
                desc = "Lluvia persistente (Cielo cubierto)";
                badge = "🌧️ Lluvia Constante";
                break;
            case 3:
                desc = "Cielo totalmente cubierto (Nubosidad 100%)";
                badge = "☁️ Nublado Denso";
                break;
            case 1:
            case 2:
                desc = cloud > 50 ? "Parcialmente nublado" : "Mayormente despejado";
                badge = isDay ? "⛅ Parcialmente Nublado" : "🌙 Noche con Nubes";
                break;
            case 0:
            default:
                desc = "Cielo completamente despejado";
                badge = isDay ? "☀️ Sol Pleno" : "🌙 Noche Despejada";
                break;
        }

        if (cloud >= 85 && !isStorm)
        {
            desc += $" (Nubosidad {cloud}%)";
        }

        return new WeatherAlertSnapshot
        {
            IsStorm = isStorm,
            CloudCover = cloud,
            WeatherCode = code,
            Description = desc,
            BadgeText = badge,
            IsDay = isDay,
            Timestamp = DateTime.UtcNow
        };
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}
