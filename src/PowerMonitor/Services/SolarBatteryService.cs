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
    string BatteryChemistryNotice,
    float BatteryPercentValue,
    float BatteryDrainWatts,
    string SolarBalanceDisplay,
    bool IsSolarSurplus,
    string SolarGenerationDailyDisplay,
    float NetBatteryPowerWatts = 0f,
    float SessionBatteryUsedWh = 0f,
    float SessionBatteryChargedWh = 0f,
    float BatteryRemainingWh = 0f,
    float BatteryTotalWh = 0f,
    float? EstimatedRemainingHours = null,
    float WeatherSolarFactor = 1.0f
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
        float sessionBatteryChargedWh = 0f,
        float? liveInverterPvWatts = null,
        int? liveInverterBatPercent = null,
        float weatherFactor = 1.0f,
        string? weatherBadge = null)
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
                BatteryChemistryNotice: "",
                BatteryPercentValue: 0f,
                BatteryDrainWatts: 0f,
                SolarBalanceDisplay: "---",
                IsSolarSurplus: false,
                SolarGenerationDailyDisplay: "---"
            );
        }

        // Si tenemos telemetría WiFi del inversor con generación real de paneles solares (>15W), la usamos directamente;
        // si es estimación satelital/horaria, aplicamos el factor climático real (nubosidad / lluvia)
        float clampedWeatherFactor = Math.Clamp(weatherFactor, 0.03f, 1.0f);
        float livePvWatts = CalculateLivePvWatts(config, liveInverterPvWatts, clampedWeatherFactor);
        bool isSolarNow = livePvWatts > 3f;
        bool isPeakSolar = config.IsSolarHoursNow();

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

        // Carga real sobre el inversor (en la pared, incluye PC + monitor integrado en basal)
        float wallWatts = currentTotalWatts * psuFactor;

        float invMax = Math.Max(100f, config.InverterMaxWatts);
        float invLoadPct = Math.Clamp((wallWatts / invMax) * 100f, 0f, 100f);
        string invDisplay = $"{wallWatts:F0} W / {invMax:F0} W ({invLoadPct:F1}%)";

        // Parámetros electroquímicos de batería
        float voltage = Math.Max(1f, config.BatteryVoltage);
        float totalGrossWh = config.BatteryCapacityAh > 0 ? (voltage * config.BatteryCapacityAh) : config.BatteryCapacityWh;
        if (totalGrossWh <= 0) totalGrossWh = 1200f;

        string chemNotice;
        string chem = (config.BatteryChemistry ?? "LiFePO4").ToLowerInvariant();
        bool isLeadAcid = chem.Contains("plomo") || chem.Contains("agm") || chem.Contains("gel");
        if (isLeadAcid)
        {
            chemNotice = "Banco: Plomo-Ácido / Gel (Preservación 45% DoD activa)";
        }
        else if (chem.Contains("ion") || chem.Contains("nmc"))
        {
            chemNotice = "Litio-Ion NMC";
        }
        else
        {
            chemNotice = "Litio LiFePO4 (Alta ciclabilidad)";
        }

        // Ineficiencia de conversión del inversor (DC a AC) + autoconsumo en vacío
        float invEff = Math.Clamp(config.InverterEfficiencyPercent, 50f, 99f) / 100f;
        float invIdle = Math.Max(0f, config.InverterIdleWatts);

        // Balance de energía en vivo (Paneles vs Consumo total de pared)
        float balanceWatts = livePvWatts - wallWatts;
        bool isSurplus = balanceWatts >= 0f;
        string solarBalanceDisplay = isSurplus
            ? $"+{balanceWatts:F0} W Superávit"
            : $"{balanceWatts:F0} W Déficit";

        // Potencia neta de batería:
        // Si hay excedente solar (balanceWatts > 0), el excedente carga el banco (~90% rendimiento carga).
        // Si hay déficit o es de noche, el inversor extrae energía de las baterías (incluyendo pérdidas e idle).
        float netBatteryDrainWatts;
        float netBatteryChargeWatts = 0f;
        float netBatteryPowerWatts;

        if (isSolarNow && !isWindowsOnBattery)
        {
            if (isSurplus)
            {
                netBatteryDrainWatts = 0f;
                netBatteryChargeWatts = balanceWatts * 0.90f;
                netBatteryPowerWatts = netBatteryChargeWatts; // Positivo = cargando
            }
            else
            {
                netBatteryDrainWatts = (Math.Abs(balanceWatts) / invEff) + invIdle;
                netBatteryPowerWatts = -netBatteryDrainWatts; // Negativo = descargando
            }
        }
        else
        {
            netBatteryDrainWatts = (wallWatts / invEff) + invIdle;
            netBatteryPowerWatts = -netBatteryDrainWatts;
        }

        // Si hay déficit solar (ej. lluvia o atardecer con paneles bajos), estamos extrayendo energía de batería
        bool isOnBattery = isWindowsOnBattery || !isSolarNow || netBatteryPowerWatts < -0.5f;
        float batteryDrainWatts = isSurplus ? 0f : netBatteryDrainWatts;


        // Carga actual del banco: gestionada incrementalmente por el integrador de energía continuo


        float currentPct = sysBatPct.HasValue ? (float)sysBatPct.Value : Math.Clamp(config.CurrentBatteryPercent, 0f, 100f);

        float remainingWh = totalGrossWh * (currentPct / 100f);
        float remainingAh = remainingWh / voltage;

        float usedAh = sessionBatteryUsedWh / voltage;
        float chargedAh = sessionBatteryChargedWh / voltage;
        string batteryUsedDisplay = (sessionBatteryChargedWh > 0.05f)
            ? $"Descargado: {sessionBatteryUsedWh:F1} Wh ({usedAh:F2} Ah) • Cargado: {sessionBatteryChargedWh:F1} Wh ({chargedAh:F2} Ah)"
            : $"{sessionBatteryUsedWh:F1} Wh ({usedAh:F2} Ah a {voltage:F0}V)";

        string batteryRemainingDisplay = (config.BatteryDisplayUnit?.ToLowerInvariant()) switch
        {
            "wh" => $"{remainingWh:F0} Wh / {totalGrossWh:F0} Wh",
            "ah" => $"{remainingAh:F1} Ah / {config.BatteryCapacityAh:F1} Ah",
            _ => $"{currentPct:F1}% ({remainingWh:F0} Wh)"
        };

        float dailyEstKwh = config.SolarDailyEstimatedKwh > 0f
            ? config.SolarDailyEstimatedKwh
            : (config.SolarPanelsPeakWatts * Math.Max(1f, config.SolarPeakSunHours)) / 1000f;
        string solarGenDailyDisplay = $"~{dailyEstKwh:F2} kWh/día ({config.SolarPanelsPeakWatts:F0}Wp @ {config.SolarPeakSunHours:F1} HSP)";

        // Autonomía estimada del banco considerando DoD seguro según química y pérdidas reales del inversor
        string autonomyDisplay;
        float? estimatedRemainingHours = null;
        if (isSolarNow && !isWindowsOnBattery && isSurplus)
        {
            if (currentPct < 99.5f && netBatteryChargeWatts > 5f)
            {
                float missingWh = Math.Max(0f, totalGrossWh - remainingWh);
                float hoursToFull = missingWh / netBatteryChargeWatts;
                if (hoursToFull <= 0.25f)
                    autonomyDisplay = "☀️ Cargando (< 15m a 100%)";
                else if (hoursToFull >= 24f)
                    autonomyDisplay = "☀️ 100% Cubierto (Carga lenta)";
                else
                {
                    int ch = (int)hoursToFull;
                    int cm = (int)((hoursToFull - ch) * 60f);
                    autonomyDisplay = $"☀️ Cargando (~{ch}h {cm:D2}m a 100%)";
                }
            }
            else
            {
                autonomyDisplay = "☀️ 100% Cubierto";
            }
        }
        else
        {
            // Capacidad útil antes de alcanzar el piso seguro según química (Plomo/Gel: 45%, Litio: 10%)
            float safeCutoffWh = totalGrossWh * (isLeadAcid ? 0.45f : 0.10f);
            float usableRemainingWh = Math.Max(0f, remainingWh - safeCutoffWh);

            float netDrainWatts = isSolarNow ? Math.Max(10f, Math.Abs(balanceWatts) / invEff + invIdle) : batteryDrainWatts;

            if (netDrainWatts > 5f)
            {
                float hours = usableRemainingWh / netDrainWatts;
                estimatedRemainingHours = hours;
                if (hours >= 24f)
                {
                    autonomyDisplay = $"> 24 horas (~{hours:F0}h con inversor)";
                }
                else if (hours <= 0.25f)
                {
                    autonomyDisplay = "< 15m restantes (Batería baja)";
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
            if (isSurplus)
            {
                statusTitle = $"☀️ Modo Solar ({livePvWatts:F0} W)";
            }
            else
            {
                statusTitle = clampedWeatherFactor < 0.65f && !string.IsNullOrWhiteSpace(weatherBadge)
                    ? $"☀️ {livePvWatts:F0} W • Solar + Batería"
                    : $"☀️ Solar + Batería ({livePvWatts:F0} W)";
            }
        }
        else
        {
            statusTitle = $"🔋 Modo Batería ({currentPct:F0}%)";
        }

        // Ahorro solar acumulado hoy
        float savingsCurrency = solarSavingsTodayKwh * config.PricePerKwh;
        string savingsDisplay = savingsCurrency > 0f
            ? $"{config.CurrencySymbol} {savingsCurrency:N2} ahorrados hoy ({solarSavingsTodayKwh:F2} kWh)"
            : $"{solarSavingsTodayKwh:F2} kWh solares hoy";

        // Alerta de drenaje crítico en batería
        bool isHighDrain = config.BatteryAlertEnabled && isOnBattery && wallWatts > config.BatteryAlertWatts;
        string alertMsg = isHighDrain 
            ? $"⚠️ Alerta de Batería: Consumo elevado ({wallWatts:F0} W / {batteryDrainWatts:F0} W DC). Podría agotar tu banco de baterías."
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
            LiveInverterPvWatts: liveInverterPvWatts ?? (isSolarNow ? livePvWatts : null),
            BatteryUsedDisplay: batteryUsedDisplay,
            BatteryRemainingDisplay: batteryRemainingDisplay,
            BatteryChemistryNotice: chemNotice,
            BatteryPercentValue: currentPct,
            BatteryDrainWatts: batteryDrainWatts,
            SolarBalanceDisplay: solarBalanceDisplay,
            IsSolarSurplus: isSurplus,
            SolarGenerationDailyDisplay: solarGenDailyDisplay,
            NetBatteryPowerWatts: netBatteryPowerWatts,
            SessionBatteryUsedWh: sessionBatteryUsedWh,
            SessionBatteryChargedWh: sessionBatteryChargedWh,
            BatteryRemainingWh: remainingWh,
            BatteryTotalWh: totalGrossWh,
            EstimatedRemainingHours: estimatedRemainingHours,
            WeatherSolarFactor: clampedWeatherFactor
        );
    }

    public static float CalculateLivePvWatts(MonitorConfig config, float? liveInverterPvWatts = null, float weatherFactor = 1.0f)
    {
        if (liveInverterPvWatts.HasValue)
            return liveInverterPvWatts.Value;

        return CalculateLivePvWattsAt(config, DateTime.Now.TimeOfDay, weatherFactor);
    }

    public static float CalculateLivePvWattsAt(MonitorConfig config, TimeSpan nowTime, float weatherFactor = 1.0f)
    {
        if (!config.SolarEnabled || config.SolarPanelsPeakWatts <= 0f)
            return 0f;

        if (!TimeSpan.TryParse(config.SolarStartTime, out var sStart) ||
            !TimeSpan.TryParse(config.SolarEndTime, out var sEnd) || sEnd <= sStart)
        {
            sStart = new TimeSpan(8, 0, 0);
            sEnd = new TimeSpan(19, 30, 0);
        }

        // Rango de horas pico de sol (plena generación de 3 a 6 horas de duración)
        if (!TimeSpan.TryParse(config.SolarPeakStartTime, out var sPeakStart) || sPeakStart <= sStart || sPeakStart >= sEnd)
        {
            sPeakStart = sStart + TimeSpan.FromHours((sEnd - sStart).TotalHours * 0.30);
        }

        if (!TimeSpan.TryParse(config.SolarPeakEndTime, out var sPeakEnd) || sPeakEnd <= sPeakStart || sPeakEnd >= sEnd)
        {
            sPeakEnd = sStart + TimeSpan.FromHours((sEnd - sStart).TotalHours * 0.70);
        }

        // Fuera del horario solar (noche antes del amanecer o después de la puesta): 0 W
        if (nowTime < sStart || nowTime >= sEnd)
            return 0f;

        float peakWatts = Math.Max(10f, config.SolarPanelsPeakWatts);
        double sunCurveFactor;

        // 1. Rampa matutina ascendente (de Amanecer sStart a Inicio de Horas Pico sPeakStart)
        if (nowTime < sPeakStart)
        {
            double duration = (sPeakStart - sStart).TotalHours;
            if (duration <= 0.01)
            {
                sunCurveFactor = 0.95;
            }
            else
            {
                double elapsed = (nowTime - sStart).TotalHours;
                double progress = Math.Clamp(elapsed / duration, 0.0, 1.0);
                double curve = Math.Sin(progress * (Math.PI / 2.0));
                sunCurveFactor = 0.08 + (0.87 * curve);
            }
        }
        // 2. Meseta de Horas Pico sostenidas (de sPeakStart a sPeakEnd: sol pleno entre 3 y 6 horas)
        else if (nowTime <= sPeakEnd)
        {
            double duration = (sPeakEnd - sPeakStart).TotalHours;
            double elapsed = (nowTime - sPeakStart).TotalHours;
            double progress = duration > 0 ? Math.Clamp(elapsed / duration, 0.0, 1.0) : 0.5;
            sunCurveFactor = 0.95 + 0.05 * Math.Sin(progress * Math.PI);
        }
        // 3. Rampa vespertina descendente (de Fin de Horas Pico sPeakEnd al Ocaso sEnd)
        else
        {
            double duration = (sEnd - sPeakEnd).TotalHours;
            if (duration <= 0.01) return 0f;
            double elapsed = (nowTime - sPeakEnd).TotalHours;
            double progress = Math.Clamp(elapsed / duration, 0.0, 1.0);
            double curve = Math.Cos(progress * (Math.PI / 2.0));
            sunCurveFactor = 0.95 * curve;
        }

        float effectiveWeather = Math.Clamp(weatherFactor, 0.03f, 1.0f);
        return (float)(peakWatts * Math.Clamp(sunCurveFactor, 0.0, 1.0) * effectiveWeather);
    }

    /// <summary>
    /// Estima el incremento porcentual de batería por generación solar mientras la PC estuvo apagada o suspendida.
    /// Integra en pasos de 5 minutos (máx. 72h) asumiendo carga solar con la PC apagada (0 W PC).
    /// </summary>
    public static float EstimateOfflineBatteryDeltaPercent(MonitorConfig config, DateTime fromUtc, DateTime toUtc, float weatherFactor = 0.85f)
    {
        if (!config.SolarEnabled || config.SolarPanelsPeakWatts <= 0f) return 0f;
        if (toUtc <= fromUtc) return 0f;

        double totalMinutes = Math.Min((toUtc - fromUtc).TotalMinutes, 72.0 * 60.0);
        if (totalMinutes < 5.0) return 0f;

        float voltage = Math.Max(1f, config.BatteryVoltage);
        float totalGrossWh = config.BatteryCapacityAh > 0 ? (voltage * config.BatteryCapacityAh) : config.BatteryCapacityWh;
        if (totalGrossWh <= 0f) totalGrossWh = 1200f;

        const double stepMinutes = 5.0;
        double chargedWh = 0.0;
        DateTime cursorLocal = toUtc.AddMinutes(-totalMinutes).ToLocalTime();
        DateTime endLocal = toUtc.ToLocalTime();

        while (cursorLocal < endLocal)
        {
            float pvW = CalculateLivePvWattsAt(config, cursorLocal.TimeOfDay, weatherFactor);
            if (pvW > 5f)
            {
                // Rendimiento de carga solar hacia el banco (~85% neto considerando controlador MPPT/PWM)
                chargedWh += (pvW * 0.85) * (stepMinutes / 60.0);
            }
            cursorLocal = cursorLocal.AddMinutes(stepMinutes);
        }

        return (float)Math.Clamp((chargedWh / totalGrossWh) * 100.0, 0.0, 100.0);
    }
}
