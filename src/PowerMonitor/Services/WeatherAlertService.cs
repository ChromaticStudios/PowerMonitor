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
    public bool IsRaining { get; set; }
    public int CloudCover { get; set; }
    public int WeatherCode { get; set; }
    public float PrecipitationMm { get; set; }
    public float ShortwaveRadiation { get; set; }
    public float SolarGenerationFactor { get; set; } = 1.0f;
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
            string latStr = config.WeatherLatitude.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string lonStr = config.WeatherLongitude.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}&current=weather_code,cloud_cover,precipitation,rain,showers,is_day,shortwave_radiation&forecast_days=1";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("PowerMonitor/0.4.0");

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

                    float precip = cur.TryGetProperty("precipitation", out var pr) && pr.ValueKind == JsonValueKind.Number ? (float)pr.GetDouble() : 0f;
                    float rain = cur.TryGetProperty("rain", out var rn) && rn.ValueKind == JsonValueKind.Number ? (float)rn.GetDouble() : 0f;
                    float showers = cur.TryGetProperty("showers", out var sh) && sh.ValueKind == JsonValueKind.Number ? (float)sh.GetDouble() : 0f;
                    float radiation = cur.TryGetProperty("shortwave_radiation", out var sr) && sr.ValueKind == JsonValueKind.Number ? (float)sr.GetDouble() : -1f;

                    float totalPrecip = Math.Max(precip, rain + showers);
                    var snap = ParseWeather(code, cloud, isDay, totalPrecip, radiation);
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

    public static WeatherAlertSnapshot ParseWeather(int code, int cloud, bool isDay, float precip = 0f, float radiation = -1f)
    {
        bool isStorm = false;
        bool isRaining = false;
        float factor = 1.0f;
        string desc;
        string badge;

        switch (code)
        {
            case 95:
            case 96:
            case 99:
                isStorm = true;
                isRaining = true;
                factor = 0.05f;
                desc = "Tormenta eléctrica severa (Radiación solar mínima)";
                badge = "⛈️ Tormenta Eléctrica";
                break;
            case 80:
            case 81:
            case 82:
                isStorm = code == 82;
                isRaining = true;
                factor = code == 82 ? 0.05f : 0.10f;
                desc = code == 82 ? "Chaparrones violentos (Radiación solar mínima)" : "Chaparrones de lluvia intensos";
                badge = code == 82 ? "⛈️ Lluvia Torrencial" : "🌧️ Chaparrones";
                break;
            case 65:
                isRaining = true;
                factor = 0.06f;
                desc = "Lluvia fuerte persistente (Cielo cubierto)";
                badge = "🌧️ Lluvia Fuerte";
                break;
            case 63:
                isRaining = true;
                factor = 0.10f;
                desc = "Lluvia constante moderada";
                badge = "🌧️ Lluvia Constante";
                break;
            case 61:
                isRaining = true;
                factor = 0.14f;
                desc = "Lluvia ligera continua";
                badge = "🌧️ Lluvia Ligera";
                break;
            case 66:
            case 67:
                isRaining = true;
                factor = 0.10f;
                desc = "Lluvia helada persistente";
                badge = "🌧️ Lluvia Helada";
                break;
            case 51:
            case 53:
            case 55:
            case 56:
            case 57:
                isRaining = true;
                factor = 0.16f;
                desc = "Llovizna persistente (Cielo cubierto)";
                badge = "🌦️ Llovizna";
                break;
            case 71:
            case 73:
            case 75:
            case 77:
            case 85:
            case 86:
                factor = 0.12f;
                desc = "Precipitación de nieve";
                badge = "🌨️ Nieve";
                break;
            case 45:
            case 48:
                factor = 0.30f;
                desc = "Niebla densa / bruma";
                badge = "🌫️ Niebla";
                break;
            case 3:
                factor = cloud >= 90 ? 0.22f : 0.30f;
                desc = $"Cielo totalmente cubierto (Nubosidad {cloud}%)";
                badge = "☁️ Nublado Denso";
                break;
            case 1:
            case 2:
                factor = Math.Clamp(1.0f - (cloud / 100f) * 0.45f, 0.50f, 0.88f);
                desc = cloud > 50 ? "Parcialmente nublado" : "Mayormente despejado";
                badge = isDay ? "⛅ Parcialmente Nublado" : "🌙 Noche con Nubes";
                break;
            case 0:
            default:
                factor = 1.0f;
                desc = "Cielo completamente despejado";
                badge = isDay ? "☀️ Sol Pleno" : "🌙 Noche Despejada";
                break;
        }

        // Si Open-Meteo reporta precipitación activa en mm/h aunque el weather_code no haya cambiado
        if (precip > 0.05f)
        {
            isRaining = true;
            factor = Math.Min(factor, precip > 2.0f ? 0.06f : 0.10f);
            if (!badge.Contains("Lluvia") && !badge.Contains("Tormenta") && !badge.Contains("Chaparrones") && !badge.Contains("Llovizna"))
            {
                badge = precip > 2.0f ? "🌧️ Lluvia Intensa" : "🌧️ Lluvia";
                desc = $"Lluvia activa ({precip:F1} mm/h)";
            }
            else
            {
                desc += $" ({precip:F1} mm/h)";
            }
        }

        // Si hay radiación medida por Open-Meteo durante el día, acotar si es baja
        if (radiation >= 0f && isDay)
        {
            float radFactor = Math.Clamp(radiation / 950f, 0.05f, 1.0f);
            if (isRaining)
            {
                // En lluvia garantizamos techo bajo (<= 14%) aunque haya luz difusa
                factor = Math.Min(factor, radFactor);
            }
            else if (cloud >= 85)
            {
                factor = Math.Min(factor, radFactor * 0.65f);
            }
        }

        if (cloud >= 85 && !isStorm && !isRaining && code != 3)
        {
            factor = Math.Min(factor, 0.25f);
            desc += $" (Nubosidad {cloud}%)";
        }

        return new WeatherAlertSnapshot
        {
            IsStorm = isStorm,
            IsRaining = isRaining,
            CloudCover = cloud,
            WeatherCode = code,
            PrecipitationMm = precip,
            ShortwaveRadiation = radiation >= 0f ? radiation : 0f,
            SolarGenerationFactor = (float)Math.Round(Math.Clamp(factor, 0.03f, 1.0f), 2),
            Description = desc,
            BadgeText = badge,
            IsDay = isDay,
            Timestamp = DateTime.UtcNow
        };
    }

    public static WeatherAlertSnapshot GetEffectiveWeather(MonitorConfig config, WeatherAlertSnapshot? liveAutoWeather)
    {
        string mode = config.ManualWeatherCondition ?? "Auto";
        return mode switch
        {
            "Clear" => new WeatherAlertSnapshot
            {
                IsStorm = false, IsRaining = false, CloudCover = 0, SolarGenerationFactor = 1.0f,
                BadgeText = "☀️ Sol Pleno (Manual)", Description = "Fijado manualmente: Sol Pleno (100% generación solar)"
            },
            "PartlyCloudy" => new WeatherAlertSnapshot
            {
                IsStorm = false, IsRaining = false, CloudCover = 45, SolarGenerationFactor = 0.72f,
                BadgeText = "⛅ Parcialmente Nublado (Manual)", Description = "Fijado manualmente: Parcialmente Nublado (~72% generación solar)"
            },
            "Cloudy" => new WeatherAlertSnapshot
            {
                IsStorm = false, IsRaining = false, CloudCover = 95, SolarGenerationFactor = 0.22f,
                BadgeText = "☁️ Muy Nublado (Manual)", Description = "Fijado manualmente: Nubosidad densa (~22% generación solar)"
            },
            "Rain" => new WeatherAlertSnapshot
            {
                IsStorm = false, IsRaining = true, CloudCover = 100, SolarGenerationFactor = 0.10f,
                BadgeText = "🌧️ Lluvia Activa (Manual)", Description = "Fijado manualmente: Lluvia activa (~10% solar, casi sin carga)"
            },
            "Storm" => new WeatherAlertSnapshot
            {
                IsStorm = true, IsRaining = true, CloudCover = 100, SolarGenerationFactor = 0.05f,
                BadgeText = "⛈️ Tormenta (Manual)", Description = "Fijado manualmente: Tormenta severa (~5% generación solar)"
            },
            _ => liveAutoWeather ?? new WeatherAlertSnapshot()
        };
    }

    public void Dispose()
    {
        Stop();
        _http.Dispose();
    }
}
