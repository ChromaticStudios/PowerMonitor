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
    float? LiveInverterPvWatts,
    string BatteryUsedDisplay,
    string BatteryRemainingDisplay,
    string BatteryChemistryNotice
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
        float sessionBatteryUsedWh = 0f,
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
                LiveInverterPvWatts: null,
                BatteryUsedDisplay: "---",
                BatteryRemainingDisplay: "---",
                BatteryChemistryNotice: ""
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

        bool isOnBattery = isWindowsOnBattery || !isSolarNow;

        // Carga real sobre el inversor (en la pared) + monitor si está activado
        float wallWatts = currentTotalWatts * psuFactor;
        if (config.MonitorPowerEstimationEnabled)
        {
            wallWatts += Math.Max(0f, config.MonitorWatts);
        }

        float invMax = Math.Max(100f, config.InverterMaxWatts);
        float invLoadPct = Math.Clamp((wallWatts / invMax) * 100f, 0f, 100f);
        string invDisplay = $"{wallWatts:F0} W / {invMax:F0} W ({invLoadPct:F1}%)";

        // Parámetros electroquímicos de batería
        float voltage = Math.Max(1f, config.BatteryVoltage);
        float totalGrossWh = config.BatteryCapacityAh > 0 ? (voltage * config.BatteryCapacityAh) : config.BatteryCapacityWh;
        if (totalGrossWh <= 0) totalGrossWh = 1200f;

        float dodFactor = 0.85f;
        string chemNotice;
        string chem = (config.BatteryChemistry ?? "LiFePO4").ToLowerInvariant();
        if (chem.Contains("plomo") || chem.Contains("agm") || chem.Contains("gel"))
        {
            dodFactor = 0.50f; // 50% máximo para no sulfatar ni degradar baterías de plomo
            chemNotice = "Plomo-Ácido / Gel (50% DoD máx. recomendado para preservar las placas)";
        }
        else if (chem.Contains("ion") || chem.Contains("nmc"))
        {
            dodFactor = 0.80f;
            chemNotice = "Litio-Ion NMC (80% DoD recomendado)";
        }
        else
        {
            dodFactor = 0.85f; // LiFePO4
            chemNotice = "Litio LiFePO4 (85% DoD útil seguro y alta ciclabilidad)";
        }

        float currentPct = sysBatPct ?? Math.Clamp(((totalGrossWh - sessionBatteryUsedWh) / totalGrossWh) * 100f, 0f, 100f);
        float remainingWh = totalGrossWh * (currentPct / 100f);
        float remainingAh = remainingWh / voltage;

        float usedAh = sessionBatteryUsedWh / voltage;
        string batteryUsedDisplay = $"{sessionBatteryUsedWh:F1} Wh ({usedAh:F2} Ah a {voltage:F0}V)";

        string batteryRemainingDisplay = (config.BatteryDisplayUnit?.ToLowerInvariant()) switch
        {
            "wh" => $"{remainingWh:F0} Wh / {totalGrossWh:F0} Wh",
            "ah" => $"{remainingAh:F1} Ah / {config.BatteryCapacityAh:F1} Ah",
            _ => $"{currentPct:F0}% ({remainingWh:F0} Wh restantes)"
        };

        // Autonomía estimada del banco considerando el DoD seguro
        string autonomyDisplay;
        if (isSolarNow && !isWindowsOnBattery)
        {
            autonomyDisplay = liveInverterPvWatts.HasValue
                ? $"☀️ Paneles generando {liveInverterPvWatts.Value:F0} W (100% Cubierto)"
                : "☀️ Modo Solar (Red/Inversor cubierto por paneles)";
        }
        else
        {
            // Capacidad útil antes de alcanzar el corte seguro por DoD
            float safeCutoffWh = totalGrossWh * (1f - dodFactor);
            float usableRemainingWh = Math.Max(0f, remainingWh - safeCutoffWh);

            if (wallWatts > 5f)
            {
                float hours = usableRemainingWh / wallWatts;
                if (hours >= 24f)
                {
                    autonomyDisplay = $"> 24 horas (~{hours:F0}h útiles)";
                }
                else if (hours <= 0f)
                {
                    autonomyDisplay = "⚠️ Banco en límite seguro de descarga (DoD)";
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
            statusTitle = $"🔋 Modo Batería ({currentPct:F0}% restante)";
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
            SystemBatteryPercent: (int)currentPct,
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
            LiveInverterPvWatts: liveInverterPvWatts,
            BatteryUsedDisplay: batteryUsedDisplay,
            BatteryRemainingDisplay: batteryRemainingDisplay,
            BatteryChemistryNotice: chemNotice
        );
    }
}
