using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PowerMonitor.Config;

public enum AccuracyMode { Baja, Media, Alta, MuyAlta }
public enum MonitorProfile { Eco, Balanceado, Gaming }

public class MonitorConfig
{
    // ── Polling ───────────────────────────────────────────────────────────────
    /// <summary>Intervalo en minutos para guardar en DB. 0 = usar CustomPollingSeconds.</summary>
    public int PollingIntervalMinutes { get; set; } = 5;
    public AccuracyMode Accuracy { get; set; } = AccuracyMode.Media;
    public int HighAccuracySamples { get; set; } = 5;

    // ── Polling avanzado ──────────────────────────────────────────────────────
    /// <summary>Activar polling en segundos en vez de minutos.</summary>
    public bool UseCustomPollingSeconds { get; set; } = false;
    /// <summary>Intervalo en segundos (mínimo 10s, máximo 1800s = 30 min).</summary>
    public int CustomPollingSeconds { get; set; } = 300;
    /// <summary>Intervalo de actualización de la UI en segundos (1-10s). Reduce overhead.</summary>
    public int UiRefreshIntervalSeconds { get; set; } = 1;

    // ── Hardware ──────────────────────────────────────────────────────────────
    public float? BasalWattsOverride { get; set; } = null;
    public float CpuTdpWatts { get; set; } = 65f;

    // ── Costo eléctrico ───────────────────────────────────────────────────────
    public float PricePerKwh { get; set; } = 120f;
    public string CurrencySymbol { get; set; } = "$";
    public bool ShowCostPanel { get; set; } = true;
    /// <summary>null o 0 = sin límite (infinito).</summary>
    public float? MonthlyBudget { get; set; } = null;
    /// <summary>null o 0 = sin límite semanal.</summary>
    public float? WeeklyBudget { get; set; } = null;

    // ── Tarifas diferenciadas ─────────────────────────────────────────────────
    public bool UseOffPeakPricing { get; set; } = false;
    public float OffPeakPricePerKwh { get; set; } = 60f;
    public int OffPeakStartHour { get; set; } = 22;
    public int OffPeakEndHour { get; set; } = 8;

    // ── CO2 ──────────────────────────────────────────────────────────────────
    public float Co2FactorKgPerKwh { get; set; } = 0.26f;

    // ── Alertas ───────────────────────────────────────────────────────────────
    public bool AlertEnabled { get; set; } = true;
    public float AlertThresholdWatts { get; set; } = 300f;
    public int AlertDurationMinutes { get; set; } = 10;

    // ── Discord Rich Presence ─────────────────────────────────────────────────
    public bool DiscordRpcEnabled { get; set; } = false;
    /// <summary>Client ID de tu app en discord.com/developers/applications</summary>
    public string DiscordAppId { get; set; } = "YOUR_DISCORD_APP_ID";
    public int DiscordRpcUpdateIntervalSeconds { get; set; } = 30;
    public string DiscordDownloadUrl { get; set; } = "https://google.com";

    // ── Gaming Mode ───────────────────────────────────────────────────────────
    public bool GamingModeEnabled { get; set; } = true;
    public bool GamingModeAutoDetect { get; set; } = true;
    public MonitorProfile ActiveProfile { get; set; } = MonitorProfile.Balanceado;

    // ── Sistema ───────────────────────────────────────────────────────────────
    public bool AutoStartEnabled { get; set; } = false;
    public bool SelfMonitorEnabled { get; set; } = false;

    // ── UI ───────────────────────────────────────────────────────────────────
    public bool LowResourceMode { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool OverlayEnabled { get; set; } = false;
    public bool ShowAdvancedConfig { get; set; } = false;

    // ── Estado persistente (EMA entre sesiones) ───────────────────────────────
    public float SavedEmaWatts { get; set; } = 0f;
    public int SavedEmaCount { get; set; } = 0;

    // ── DB ───────────────────────────────────────────────────────────────────
    public string DatabasePath { get; set; } = "power_log.db";

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>Intervalo efectivo de polling en segundos.</summary>
    public int GetEffectivePollingSeconds() =>
        UseCustomPollingSeconds
            ? Math.Clamp(CustomPollingSeconds, 10, 1800)
            : PollingIntervalMinutes * 60;

    /// <summary>Precio efectivo según hora del día (pico/valle).</summary>
    public float GetCurrentPrice()
    {
        if (!UseOffPeakPricing) return PricePerKwh;
        int h = DateTime.Now.Hour;
        bool offPeak = OffPeakStartHour > OffPeakEndHour
            ? h >= OffPeakStartHour || h < OffPeakEndHour
            : h >= OffPeakStartHour && h < OffPeakEndHour;
        return offPeak ? OffPeakPricePerKwh : PricePerKwh;
    }

    /// <summary>Presupuesto efectivo. null/0 → infinito (float.MaxValue).</summary>
    public float GetEffectiveBudget() =>
        (!MonthlyBudget.HasValue || MonthlyBudget.Value <= 0)
            ? float.MaxValue
            : MonthlyBudget.Value;

    public float GetEffectiveWeeklyBudget() =>
        (!WeeklyBudget.HasValue || WeeklyBudget.Value <= 0)
            ? float.MaxValue
            : WeeklyBudget.Value;

    // ── Serialización ─────────────────────────────────────────────────────────
    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static MonitorConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            var d = new MonitorConfig();
            File.WriteAllText(path, JsonSerializer.Serialize(d, _opts));
            return d;
        }
        try
        {
            return JsonSerializer.Deserialize<MonitorConfig>(File.ReadAllText(path), _opts)
                   ?? new MonitorConfig();
        }
        catch { return new MonitorConfig(); }
    }

    public void Save(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(this, _opts));
}
