using System;
using System.Runtime.InteropServices;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public readonly record struct SolarBatterySnapshot(
    bool IsConfigured,
    bool IsSolarActive,
    bool IsOnBattery,
    int? SystemBatteryPercent,
    string StatusTitle,
    string AutonomyDisplay,
    string InverterLoadDisplay,
    float InverterLoadPercent,
    string SolarSavingsDisplay,
    bool IsHighDrainAlert,
    string AlertMessage,
    bool IsEcoModeActive,
    string ActivePowerPlanName,
    bool IsWifiInverterConnected,
    float? LiveInverterPvWatts
);

public static class SolarBatteryService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;         // 0: Offline/Batería, 1: Online/AC, 255: Desconocido
        public byte BatteryFlag;          // 128: Sin batería de sistema
        public byte BatteryLifePercent;   // 0..100, 255: Desconocido
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    public static SolarBatterySnapshot Evaluate(
        MonitorConfig config,
        float currentTotalWatts,
        float psuFactor,
        float solarSavingsTodayKwh,
        float? liveInverterPvWatts = null,
        int? liveInverterBatPercent = null)
    {
        var (planGuid, planName) = PowerPlanService.GetActiveScheme();
        bool isEco = PowerPlanService.IsEcoModeActive();
        bool isWifiConnected = liveInverterPvWatts.HasValue || liveInverterBatPercent.HasValue;

        if (!config.SolarEnabled)
        {
            return new SolarBatterySnapshot(
                IsConfigured: false,
                IsSolarActive: false,
                IsOnBattery: false,
                SystemBatteryPercent: null,
                StatusTitle: "Solar Desactivado",
                AutonomyDisplay: "---",
                InverterLoadDisplay: "---",
                InverterLoadPercent: 0f,
                SolarSavingsDisplay: "---",
                IsHighDrainAlert: false,
                AlertMessage: "",
                IsEcoModeActive: isEco,
                ActivePowerPlanName: planName,
                IsWifiInverterConnected: false,
                LiveInverterPvWatts: null
            );
        }

        // Si tenemos telemetría WiFi del inversor con generación real de paneles solares (>15W)
        bool isSolarNow = liveInverterPvWatts.HasValue
            ? liveInverterPvWatts.Value > 15f
            : config.IsSolarHoursNow();

        // 1. Detectar hardware nativo de energía de Windows (UPS conectada por USB o Laptop)
        int? sysBatPct = liveInverterBatPercent;
        bool isWindowsOnBattery = false;
        try
        {
            if (GetSystemPowerStatus(out var sps))
            {
                if (!sysBatPct.HasValue && sps.BatteryFlag != 128 && sps.BatteryLifePercent <= 100)
                {
                    sysBatPct = sps.BatteryLifePercent;
                }
                if (sps.ACLineStatus == 0) // Desconectado de la red AC / corriendo en batería
                {
                    isWindowsOnBattery = true;
                }
            }
        }
        catch { }

        // Si no está en horas de sol o Windows reporta que la UPS/Batería está en descarga:
        bool isOnBattery = isWindowsOnBattery || !isSolarNow;

        // Carga real sobre el inversor (en la pared)
        float wallWatts = currentTotalWatts * psuFactor;
        float invMax = Math.Max(100f, config.InverterMaxWatts);
        float invLoadPct = Math.Clamp((wallWatts / invMax) * 100f, 0f, 100f);
        string invDisplay = $"{wallWatts:F0} W / {invMax:F0} W ({invLoadPct:F1}%)";

        // Autonomía estimada del banco
        string autonomyDisplay;
        if (isSolarNow && !isWindowsOnBattery)
        {
            autonomyDisplay = liveInverterPvWatts.HasValue
                ? $"☀️ Paneles generando {liveInverterPvWatts.Value:F0} W (100% Cubierto)"
                : "☀️ Modo Solar (Red/Inversor cubierto por paneles)";
        }
        else
        {
            // Batería: Capacidad útil con 85% DoD (Depth of Discharge) para proteger baterías
            float effectiveWh = config.BatteryCapacityWh * 0.85f;
            if (sysBatPct.HasValue)
            {
                effectiveWh *= (sysBatPct.Value / 100f);
            }

            if (wallWatts > 5f)
            {
                float hours = effectiveWh / wallWatts;
                if (hours >= 24f)
                {
                    autonomyDisplay = $"> 24 horas (~{hours:F0}h restantes)";
                }
                else
                {
                    int h = (int)hours;
                    int m = (int)((hours - h) * 60f);
                    autonomyDisplay = $"~{h}h {m:D2}m restantes";
                }
            }
            else
            {
                autonomyDisplay = "> 48 horas (Reposo)";
            }
        }

        // Título de estado
        string statusTitle;
        if (isSolarNow && !isWindowsOnBattery)
        {
            statusTitle = liveInverterPvWatts.HasValue
                ? $"☀️ Generación Solar: {liveInverterPvWatts.Value:F0} W ($0/kWh)"
                : "☀️ Modo Solar Activo ($0/kWh)";
        }
        else
        {
            statusTitle = sysBatPct.HasValue 
                ? $"🔋 Modo Batería ({sysBatPct.Value}% restante)"
                : "🔋 Modo Batería / Nocturno";
        }

        // Ahorro solar acumulado hoy
        float savingsCurrency = solarSavingsTodayKwh * config.PricePerKwh;
        string savingsDisplay = savingsCurrency > 0f
            ? $"{config.CurrencySymbol} {savingsCurrency:N2} ahorrados hoy ({solarSavingsTodayKwh:F2} kWh)"
            : $"{solarSavingsTodayKwh:F2} kWh solares hoy";

        // Alerta de drenaje crítico en batería
        bool isHighDrain = config.BatteryAlertEnabled && isOnBattery && wallWatts > config.BatteryAlertWatts;
        string alertMsg = isHighDrain 
            ? $"⚠️ Alerta de Batería: Consumo elevado ({wallWatts:F0} W) fuera de horas solares. Podría agotar tu banco de baterías."
            : "";

        return new SolarBatterySnapshot(
            IsConfigured: true,
            IsSolarActive: isSolarNow,
            IsOnBattery: isOnBattery,
            SystemBatteryPercent: sysBatPct,
            StatusTitle: statusTitle,
            AutonomyDisplay: autonomyDisplay,
            InverterLoadDisplay: invDisplay,
            InverterLoadPercent: invLoadPct,
            SolarSavingsDisplay: savingsDisplay,
            IsHighDrainAlert: isHighDrain,
            AlertMessage: alertMsg,
            IsEcoModeActive: isEco,
            ActivePowerPlanName: planName,
            IsWifiInverterConnected: isWifiConnected,
            LiveInverterPvWatts: liveInverterPvWatts
        );
    }
}
