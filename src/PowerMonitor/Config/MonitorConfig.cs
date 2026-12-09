using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PowerMonitor.Config;

/// <summary>
/// Baja:      Sin admin. Estimación por Load% × TDP. ~0 overhead.
/// Media:     LHM 1 muestra. Precisión ±2-3 W. Recomendado.
/// Alta:      LHM N muestras promediadas. Precisión ±0.5 W.
/// MuyAlta:   Alta con más muestras + prioridad Normal del proceso.
/// UltraAlta: Cada muestra toma 3 sub-lecturas internas, las compara
///            y promedia. Más exacto aún, más lento. Prioridad Alta.
/// </summary>
public enum AccuracyMode { Baja, Media, Alta, MuyAlta, UltraAlta }

/// <summary>
/// Eficiencia de la fuente de poder (PSU). Afecta el consumo real de la pared.
/// La DB solo guarda consumo del sistema; el costo real incluye la ineficiencia.
/// </summary>
public enum PsuEfficiency { None, Generic, PlusWhite, PlusBronze, PlusSilver, PlusGold, PlusPlatinum, PlusTitanium, Custom }

public class MonitorConfig
{
    // ── Polling ───────────────────────────────────────────────────────────────
    public int PollingIntervalMinutes { get; set; } = 5;
    public AccuracyMode Accuracy { get; set; } = AccuracyMode.Media;
    public int HighAccuracySamples { get; set; } = 5;
    /// <summary>Tomar 3 muestras y promediar para precisión ultra específica (x3 CPU).</summary>
    public bool UltraSpecificPrecision { get; set; } = false;
    /// <summary>true = usar CustomPollingSeconds en vez de PollingIntervalMinutes.</summary>
    public bool UseCustomPollingSeconds { get; set; } = false;
    /// <summary>Intervalo en segundos (10–1800). Activo si UseCustomPollingSeconds=true.</summary>
    public int CustomPollingSeconds { get; set; } = 300;
    /// <summary>Frecuencia de refresco de la UI en segundos (1–10).</summary>
    public int UiRefreshIntervalSeconds { get; set; } = 1;

    // ── Hardware ──────────────────────────────────────────────────────────────
    /// <summary>null = calcular automáticamente desde sensores.</summary>
    public float? BasalWattsOverride { get; set; } = null;
    public float CpuTdpWatts { get; set; } = 65f;
    public PsuEfficiency PsuEfficiency { get; set; } = PsuEfficiency.None;
    /// <summary>Porcentaje exacto de eficiencia de la fuente (ej. 85%, 88.5%). Si está configurado, tiene prioridad sobre PsuEfficiency.</summary>
    public float? CustomPsuEfficiencyPercent { get; set; } = null;

    // ── Costo ─────────────────────────────────────────────────────────────────
    public float PricePerKwh { get; set; } = 120f;
    public string CurrencySymbol { get; set; } = "$";
    public bool ShowCostPanel { get; set; } = true;
    /// <summary>null o 0 = sin límite (infinito). Dejar en blanco en la UI.</summary>
    public float? MonthlyBudget { get; set; } = null;

    // ── Tarifas diferenciadas ─────────────────────────────────────────────────
    public bool UseOffPeakPricing { get; set; } = false;
    public float OffPeakPricePerKwh { get; set; } = 60f;
    public int OffPeakStartHour { get; set; } = 22;
    public int OffPeakEndHour { get; set; } = 8;

    // ── Tarifas escalonadas (Segmentación / Subsidios Argentina) ──────────────
    public bool UseTieredPricing { get; set; } = false;
    public float Tier1ThresholdKwh { get; set; } = 350f;
    public float Tier2PricePerKwh { get; set; } = 250f;

    // ── CO2 ──────────────────────────────────────────────────────────────────
    public float Co2FactorKgPerKwh { get; set; } = 0.26f;

    // ── Alertas ──────────────────────────────────────────────────────────────

    public bool TempAlertEnabled { get; set; } = true;
    public float CpuTempAlertC { get; set; } = 85f;
    public float GpuTempAlertC { get; set; } = 80f;
    /// <summary>Duración de alerta de temperatura en segundos.</summary>
    public int TempAlertDurationSec { get; set; } = 60;
    public bool AlertEnabled { get; set; } = true;
    public float AlertThresholdWatts { get; set; } = 300f;
    public int AlertDurationMinutes { get; set; } = 10;

    // ── Discord Rich Presence ────────────────────────────────────────────────
    public bool DiscordRpcEnabled { get; set; } = false;
    public string DiscordAppId { get; set; } = "1500322960148402257";
    /// <summary>Intervalo de actualización en segundos (10–600).</summary>
    public int DiscordUpdateIntervalSeconds { get; set; } = 30;
    public string DiscordDownloadUrl { get; set; } = "https://google.com";
    public string DiscordDetailFormat { get; set; } = "⚡ {watts} W (Pared: {wall} W)";
    public string DiscordStateFormat { get; set; } = "CPU: {cpu}W ({cpu_temp}) | GPU: {gpu}W ({gpu_temp})";
    /// <summary>Tipo de actividad en Discord: "Watching" (Viendo), "Playing" (Jugando), "Listening" (Escuchando), "Competing" (Compitiendo).</summary>
    public string DiscordActivityType { get; set; } = "Watching";

    // ── Gaming Mode ───────────────────────────────────────────────────────────
    public bool GamingModeEnabled { get; set; } = true;
    public bool GamingModeAutoDetect { get; set; } = true;

    // ── Sistema ──────────────────────────────────────────────────────────────
    public bool AutoStartEnabled { get; set; } = false;
    public bool StartMinimized { get; set; } = true;
    public int StartupDelaySeconds { get; set; } = 15;
    public bool ProgressiveWarmupEnabled { get; set; } = true;
    public bool SelfMonitorEnabled { get; set; } = false;

    // ── UI ───────────────────────────────────────────────────────────────────
    public bool ShowTitleBarPowerPlan { get; set; } = true;
    public bool MonitorPowerEstimationEnabled { get; set; } = false;
    public float MonitorWatts { get; set; } = 25f;
    public bool LowResourceMode { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool AutoMinimizeWhenHidden { get; set; } = true;
    public int AutoMinimizeMinutes { get; set; } = 5;
    public bool ShowRealtimePanel { get; set; } = true;
    public string Theme { get; set; } = "ChromaticNeon"; // "ChromaticNeon" | "Dark" | "OLED"
    public bool TaskbarWidgetEnabled { get; set; } = false;
    public double? WidgetX { get; set; } = null;
    public double? WidgetY { get; set; } = null;
    public double? OverlayX { get; set; } = null;
    public double? OverlayY { get; set; } = null;

    // ── Ventana y Preferencias de UI Persistentes ────────────────────────────
    public double? WindowX { get; set; } = null;
    public double? WindowY { get; set; } = null;
    public double? WindowWidth { get; set; } = null;
    public double? WindowHeight { get; set; } = null;
    public bool WindowMaximized { get; set; } = false;
    public string ActiveTab { get; set; } = "Dashboard";
    public string SelectedPeriod { get; set; } = "Hoy";
    public bool IsBasalExpanded { get; set; } = false;
    public bool SoundAlertsEnabled { get; set; } = false;

    // ── RTSS & Eficiencia Gamer (FPS x Watt) ──────────────────────────────────
    public bool RtssOsdEnabled { get; set; } = true;
    public bool RtssShowOnlyInGame { get; set; } = false;
    public bool RtssVerticalLayout { get; set; } = true;
    public bool RtssShowTotalWatts { get; set; } = true;
    public bool RtssShowGpu { get; set; } = true;
    public bool RtssShowCpu { get; set; } = true;
    public bool RtssShowTemperatures { get; set; } = true;
    public bool RtssShowBasal { get; set; } = false;
    public bool ShowFpsInOsd { get; set; } = true;
    public bool RtssCustomFormatEnabled { get; set; } = false;
    public string RtssCustomFormat { get; set; } = "PWR : {watts:F1} W\nGPU : {gputemp:F0}°C  {gpu:F1} W\nCPU : {cputemp:F0}°C  {cpu:F1} W\nFPS : {fps:F0} ({efficiency:F2} F/W)";
    public string RtssOsdFormat { get; set; } = "PWR: {watts:F1} W (CPU: {cpu:F1}W | GPU: {gpu:F1}W)";

    // ── Enterprise Fleet (0.3.0) ──────────────────────────────────────────────
    public string EnterpriseRole { get; set; } = "None"; // "None", "Client", "Server"
    public string EnterpriseServerHost { get; set; } = "127.0.0.1";
    public int EnterpriseServerPort { get; set; } = 52400;
    public string EnterpriseDepartment { get; set; } = "General";
    public string EnterpriseClientTag { get; set; } = "";
    public int EnterpriseIntervalSeconds { get; set; } = 2;

    // ── Energía Solar & Baterías (0.3.0) ──────────────────────────────────────
    public bool SolarEnabled { get; set; } = false;
    public float BatteryVoltage { get; set; } = 12f; // Tensión nominal (ej: 12V, 24V, 48V)
    public float BatteryCapacityAh { get; set; } = 100f; // Capacidad en Ah (ej: 100 Ah)
    public float BatteryCapacityWh { get; set; } = 1200f; // 12V * 100Ah = 1200 Wh
    public string BatteryChemistry { get; set; } = "LiFePO4"; // "LiFePO4" | "PlomoAcido" | "Gel" | "LitioIon"
    public string BatteryDisplayUnit { get; set; } = "Percent"; // "Percent" | "Wh" | "Ah"
    public float CurrentBatteryPercent { get; set; } = 100f; // Carga actual aproximada en el momento (0..100%)
    /// <summary>Marca UTC del último guardado del porcentaje de batería (para estimar recarga solar mientras la PC estuvo apagada o suspendida).</summary>
    public DateTime? LastBatterySavedUtc { get; set; } = null;
    public float InverterEfficiencyPercent { get; set; } = 88f; // Eficiencia de conversión DC-AC (85% - 92%)
    public float InverterIdleWatts { get; set; } = 18f; // Autoconsumo en vacío del inversor (15W - 35W)
    public float SolarPanelsPeakWatts { get; set; } = 800f; // Potencia pico instalada en paneles (W)
    public float SolarPeakSunHours { get; set; } = 4.5f; // Horas de Sol Pico (HSP) promedio
    public float SolarDailyEstimatedKwh { get; set; } = 3.6f; // Generación estimada por día (kWh)
    public float InverterMaxWatts { get; set; } = 3000f;  // Inversor de 3000 W
    public string SolarStartTime { get; set; } = "08:00"; // Inicio de sol / amanecer
    public string SolarPeakStartTime { get; set; } = "11:30"; // Inicio de horas pico (sol pleno)
    public string SolarPeakEndTime { get; set; } = "15:30";   // Fin de horas pico (sol pleno)
        public string SolarEndTime { get; set; } = "17:30";   // Fin de sol
    public bool ZeroCostDuringSolarHours { get; set; } = true; // $0/kWh durante sol
    public bool BatteryAlertEnabled { get; set; } = true;
    public float BatteryAlertWatts { get; set; } = 250f;  // Alerta si PC consume > 250W fuera de sol / en batería

    // ── Modo Eco Solar & Ahorro Extremo (0.3.0) ─────────────────────────────
    public bool AutoEcoSolarEnabled { get; set; } = false; // Cambiar a Economizador automáticamente fuera de sol o en batería
    public bool EcoCapCpuBoostEnabled { get; set; } = true; // Limitar CPU al 99% en modo Eco (desactivar Turbo Boost para recortar 20-40W)
    public bool AutoDropToBalancedOnLowUsage { get; set; } = true; // Bajar a Equilibrado al ver series, videos o uso ligero fuera de juegos
    public string PreviousPowerSchemeGuid { get; set; } = "";
    public string PreviousPowerSchemeName { get; set; } = "";
    public bool BatteryCriticalActionEnabled { get; set; } = false; // Acción de seguridad si la batería cae al umbral crítico
    public string BatteryCriticalAction { get; set; } = "Suspend"; // "Suspend" (Recomendado, instantáneo ~1.5W) | "Hibernate"
    public float BatteryCriticalPercent { get; set; } = 15f; // Umbral crítico de batería (%)
    public int BatteryCriticalCountdownSeconds { get; set; } = 30; // Segundos de aviso antes de suspender

    // ── Alerta Meteorológica y Detección de Tormentas (Open-Meteo) ───────────
    public bool WeatherAlertsEnabled { get; set; } = false;
    public double WeatherLatitude { get; set; } = -34.6037;
    public double WeatherLongitude { get; set; } = -58.3816;
    public bool StormAutoEcoEnabled { get; set; } = true;
    public string ManualWeatherCondition { get; set; } = "Auto"; // "Auto", "Clear", "PartlyCloudy", "Cloudy", "Rain", "Storm"

    // ── Detección de Flujos Agénticos e IA (0.3.0) ───────────────────────────
    public bool AgenticWorkflowDetectionEnabled { get; set; } = false;
    public bool AgenticPreventSleepEnabled { get; set; } = true;
    public bool AgenticAutoTurnOffScreenOnIdle { get; set; } = false;
    public int AgenticIdleScreenOffMinutes { get; set; } = 3;
    public bool AgenticNotifyOnCompletion { get; set; } = true;
    public List<string> CustomAgentExecutables { get; set; } = new();

    // ── Gestión de Procesos & Boost Gamer (0.3.0) ───────────────────────────
    public bool GamePriorityBoostEnabled { get; set; } = true; // Subir prioridad automáticamente a juegos
    public bool AutoThrottleVampiresEnabled { get; set; } = false; // Bajar prioridad y aplicar EcoQoS a procesos de fondo
    public bool AutoCoreAffinityEnabled { get; set; } = true; // Rutear procesos vampiro a E-cores / núcleos secundarios
    public List<string> CustomGameExecutables { get; set; } = new();

    // ── Programador Horario de Planes de Energía (0.3.0) ──────────────────────
    public bool HourlyScheduleEnabled { get; set; } = false;
    public double ScheduledSavingsKwh { get; set; } = 0.0;
    public List<PowerPlanScheduleRule> PowerPlanSchedules { get; set; } = new()
    {
        new PowerPlanScheduleRule { StartTime = "09:00", PlanType = "High", Label = "☀️ Sol Pleno (Alto Rendimiento)" },
        new PowerPlanScheduleRule { StartTime = "18:00", PlanType = "Balanced", Label = "⛅ Tarde (Equilibrado)" },
        new PowerPlanScheduleRule { StartTime = "23:00", PlanType = "Eco", Label = "🔋 Noche / Batería (Economizador)" }
    };

    // ── Telemetría Inversor Solar WiFi / Home Assistant (0.3.0) ──────────────
    public bool InverterWifiEnabled { get; set; } = false;
    public string InverterWifiEndpointUrl { get; set; } = "";
    public string InverterWifiAuthToken { get; set; } = "";
    public int InverterWifiPollSeconds { get; set; } = 10;
    public bool EcoScreenTimeoutEnabled { get; set; } = true;
    public int EcoScreenTimeoutMinutes { get; set; } = 5;
    public bool ScreenAudioKeepAliveEnabled { get; set; } = true; // Mantener pantalla encendida si hay audio activo (YouTube, etc.)

    // ── Temporizador de Apagado / Suspensión de PC por Inactividad (Sleep Timer) ─────
    public bool InactivitySleepTimerEnabled { get; set; } = false;
    public int InactivitySleepTimerMinutes { get; set; } = 120; // Minutos de inactividad de teclado/ratón antes de suspender/apagar la PC
    public string InactivitySleepAction { get; set; } = "Suspend"; // "Suspend" (~1.5W) | "Shutdown" (0W) | "Hibernate" (0W)
    public int InactivitySleepCountdownSeconds { get; set; } = 30; // Segundos de aviso con botón Cancelar en pantalla

    // ── Modo Hiper-Eco por Inactividad & Refresco Hz (0.3.0) ───────────────────
    public bool IdlePowerSaveEnabled { get; set; } = false;
    public int IdleMinutesThreshold { get; set; } = 3;
    public int IdleTargetHz { get; set; } = 60;
    public bool IdleSwitchToEcoPlan { get; set; } = true;

    public bool IsSolarHoursNow()
    {
        if (!SolarEnabled) return false;
        try
        {
            if (TimeSpan.TryParse(SolarStartTime, out var start) && TimeSpan.TryParse(SolarEndTime, out var end))
            {
                var now = DateTime.Now.TimeOfDay;
                if (start <= end)
                    return now >= start && now < end;
                else
                    return now >= start || now < end;
            }
        }
        catch { }
        return false;
    }

    // ── Proyección y Horas de Uso de Flota (0.3.0) ────────────────────────────
    public float DailyUsageHours { get; set; } = 24f; // 24 = continuo/servidores, 8 = jornada laboral
    public int MonthlyUsageDays { get; set; } = 30; // 30 = mes completo, 22 = días hábiles

    // ── Personalización de Visualización CLI / Terminal ───────────────────────
    public string CliServerViewMode { get; set; } = "Full"; // "Full", "Compact", "Detailed", "Minimal"
    public bool CliShowAverages { get; set; } = true;

    // ── EMA persistente entre sesiones ───────────────────────────────────────
    public float SavedEmaWatts { get; set; } = 0f;
    public int SavedEmaCount { get; set; } = 0;

    // ── DB ───────────────────────────────────────────────────────────────────
    public string DatabasePath { get; set; } = "power_log.db";

    // ── Helpers ──────────────────────────────────────────────────────────────

    public int GetEffectivePollingSeconds() =>
        UseCustomPollingSeconds
            ? Math.Clamp(CustomPollingSeconds, 10, 1800)
            : PollingIntervalMinutes * 60;

    public float GetCurrentPrice()
    {
        if (SolarEnabled && ZeroCostDuringSolarHours && IsSolarHoursNow())
        {
            return 0f;
        }

        if (!UseOffPeakPricing) return PricePerKwh;
        int h = DateTime.Now.Hour;
        bool off = OffPeakStartHour > OffPeakEndHour
            ? h >= OffPeakStartHour || h < OffPeakEndHour
            : h >= OffPeakStartHour && h < OffPeakEndHour;
        return off ? OffPeakPricePerKwh : PricePerKwh;
    }

    /// <summary>
    /// Calcula el costo mensual proyectado considerando eficiencia de la fuente (PSU),
    /// si el precio está desactivado (<= 0) o si rige tarifa escalonada (subsidios).
    /// </summary>
    public float CalculateMonthlyCost(float kwhMes)
    {
        if (PricePerKwh <= 0) return 0f;
        float realKwh = kwhMes * GetPsuFactor();
        if (!UseTieredPricing || realKwh <= Tier1ThresholdKwh)
        {
            return realKwh * GetCurrentPrice();
        }

        float baseCost = Tier1ThresholdKwh * GetCurrentPrice();
        float excessKwh = realKwh - Tier1ThresholdKwh;
        return baseCost + (excessKwh * Tier2PricePerKwh);
    }

    /// <summary>
    /// Calcula el costo para un valor de kWh que ya incluye la pared (sin volver a aplicar GetPsuFactor()).
    /// Esencial para flotas donde cada PC cliente reporta su propio WallWatts según su fuente individual.
    /// </summary>
    public float CalculateWallMonthlyCost(float wallKwhMes)
    {
        if (PricePerKwh <= 0) return 0f;
        if (!UseTieredPricing || wallKwhMes <= Tier1ThresholdKwh)
        {
            return wallKwhMes * GetCurrentPrice();
        }

        float baseCost = Tier1ThresholdKwh * GetCurrentPrice();
        float excessKwh = wallKwhMes - Tier1ThresholdKwh;
        return baseCost + (excessKwh * Tier2PricePerKwh);
    }

    /// <summary>
    /// Retorna float.MaxValue si MonthlyBudget es null o ≤ 0.
    /// Esto evita que poner "0" active la alerta de presupuesto.
    /// </summary>
    public float GetEffectiveBudget() =>
        (!MonthlyBudget.HasValue || MonthlyBudget.Value <= 0f)
            ? float.MaxValue
            : MonthlyBudget.Value;

    /// <summary>
    /// Factor de corrección por ineficiencia de PSU.
    /// Si el sistema consume 100 W internos y la PSU es 80+ Bronze (~82% a carga media),
    /// la pared consume 100 / 0.82 ≈ 122 W.
    /// Usamos factores típicos a ~50% de carga.
    /// </summary>
    public float GetPsuFactor()
    {
        if (PsuEfficiency == PsuEfficiency.Custom || (CustomPsuEfficiencyPercent.HasValue && CustomPsuEfficiencyPercent.Value > 0))
        {
            float pct = CustomPsuEfficiencyPercent ?? 80f;
            float eff = Math.Clamp(pct, 40f, 100f) / 100f;
            return 1f / eff;
        }

        return PsuEfficiency switch
        {
            PsuEfficiency.Generic => 1f / 0.75f,       // Genérica típica ~75%
            PsuEfficiency.PlusWhite => 1f / 0.80f,     // 80 Plus Común / White = 80%
            PsuEfficiency.PlusBronze => 1f / 0.82f,
            PsuEfficiency.PlusSilver => 1f / 0.87f,
            PsuEfficiency.PlusGold => 1f / 0.90f,
            PsuEfficiency.PlusPlatinum => 1f / 0.92f,
            PsuEfficiency.PlusTitanium => 1f / 0.94f,
            _ => 1f // None = sin corrección / 100% ideal
        };
    }

    public string GetPsuEfficiencyDisplay()
    {
        if (PsuEfficiency == PsuEfficiency.Custom || (CustomPsuEfficiencyPercent.HasValue && CustomPsuEfficiencyPercent.Value > 0))
        {
            float pct = CustomPsuEfficiencyPercent ?? 80f;
            return $"{pct:F1}% Personalizado/Exacto (x{GetPsuFactor():F2})";
        }

        return PsuEfficiency switch
        {
            PsuEfficiency.Generic => "Genérica típica (~75% ef. | x1.33)",
            PsuEfficiency.PlusWhite => "80 Plus Común / White (80% | x1.25)",
            PsuEfficiency.PlusBronze => "80 Plus Bronze (~82% | x1.22)",
            PsuEfficiency.PlusSilver => "80 Plus Silver (~87% | x1.15)",
            PsuEfficiency.PlusGold => "80 Plus Gold (~90% | x1.11)",
            PsuEfficiency.PlusPlatinum => "80 Plus Platinum (~92% | x1.09)",
            PsuEfficiency.PlusTitanium => "80 Plus Titanium (~94% | x1.06)",
            _ => "Sin corrección / 100% ideal (x1.00)"
        };
    }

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

    // ── IPC / API Local ───────────────────────────────────────────────────────────
    /// <summary>Exponer datos via Named Pipe para JARVIS u otras apps .NET.</summary>
    public bool PipeServerEnabled { get; set; } = true;
    /// <summary>Exponer servidor HTTP REST local en http://127.0.0.1:52415 para IA, sandboxes y CMD sin permisos Admin.</summary>
    public bool LocalApiEnabled { get; set; } = true;

    private static readonly object _saveLock = new();

    public void Save(string path)
    {
        lock (_saveLock)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string json = JsonSerializer.Serialize(this, _opts);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
    }

    public static void Export(MonitorConfig config, string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(config, _opts));

    public static MonitorConfig? Import(string path)
    {
        try { return JsonSerializer.Deserialize<MonitorConfig>(File.ReadAllText(path), _opts); }
        catch { return null; }
    }
}

public class PowerPlanScheduleRule : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private string _startTime = "00:00";
    public string StartTime
    {
        get => _startTime;
        set { if (_startTime != value) { _startTime = value; OnPropertyChanged(); } }
    }

    private string _planType = "Balanced";
    public string PlanType
    {
        get => _planType;
        set { if (_planType != value) { _planType = value; OnPropertyChanged(); } }
    }

    private string _planGuid = "";
    public string PlanGuid
    {
        get => _planGuid;
        set { if (_planGuid != value) { _planGuid = value; OnPropertyChanged(); } }
    }

    private string _label = "";
    public string Label
    {
        get => _label;
        set { if (_label != value) { _label = value; OnPropertyChanged(); } }
    }

    private int? _targetHz = null;
    public int? TargetHz
    {
        get => _targetHz;
        set { if (_targetHz != value) { _targetHz = value; OnPropertyChanged(); } }
    }

    public TimeSpan GetTimeOfDay()
    {
        if (TimeSpan.TryParse(StartTime, out var ts))
            return ts;
        return TimeSpan.Zero;
    }
}
