using System;
using System.Collections.Generic;
using System.Linq;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public static class PowerPlanScheduler
{
    public static PowerPlanScheduleRule? GetActiveRule(IEnumerable<PowerPlanScheduleRule> rules, TimeSpan now)
    {
        var list = rules.OrderBy(r => r.GetTimeOfDay()).ToList();
        if (list.Count == 0) return null;

        // Buscar la regla más reciente cuya hora de inicio sea <= a la hora actual
        var match = list.LastOrDefault(r => r.GetTimeOfDay() <= now);
        if (match != null) return match;

        // Si ninguna regla tiene StartTime <= now (ej: son las 03:00 AM y la primera regla arranca a las 09:00),
        // rige la última regla del día anterior (la de la noche)
        return list.Last();
    }

    public static Guid ResolveGuid(string planType, string? customGuid = null)
    {
        return planType.ToLowerInvariant() switch
        {
            "eco" or "powersaver" or "economizador" => PowerPlanService.GUID_POWER_SAVER,
            "high" or "alto" => PowerPlanService.GUID_HIGH_PERF,
            "ultimate" or "maximo" => PowerPlanService.GUID_ULTIMATE_PERF,
            "custom" when !string.IsNullOrEmpty(customGuid) && Guid.TryParse(customGuid, out var cg) => cg,
            _ => PowerPlanService.GUID_BALANCED
        };
    }

    /// <summary>
    /// Evalúa y aplica el plan de energía y la frecuencia de refresco (Hz) correspondientes según la hora actual.
    /// Si un juego está en ejecución (isGamingActive == true), el programador horario NO interfiere para no degradar FPS.
    /// </summary>
    public static bool EvaluateAndApply(MonitorConfig config, bool isGamingActive, out string appliedPlanName)
    {
        appliedPlanName = "";
        if (!config.HourlyScheduleEnabled || config.PowerPlanSchedules == null || config.PowerPlanSchedules.Count == 0)
        {
            return false;
        }

        // 🎮 Jerarquía de prioridad: Si hay un juego activo, el Modo Gamer tiene máxima prioridad sobre el horario.
        if (isGamingActive)
        {
            return false;
        }

        var activeRule = GetActiveRule(config.PowerPlanSchedules, DateTime.Now.TimeOfDay);
        if (activeRule == null) return false;

        // 1. Aplicar frecuencia de refresco (Hz) si está configurada en la regla
        if (activeRule.TargetHz.HasValue && activeRule.TargetHz.Value > 0)
        {
            int curHz = DisplayRefreshService.GetCurrentRefreshRate();
            if (curHz != activeRule.TargetHz.Value)
            {
                DisplayRefreshService.SetRefreshRate(activeRule.TargetHz.Value);
            }
        }

        // 2. Aplicar plan de energía de Windows
        Guid targetGuid = ResolveGuid(activeRule.PlanType, config.PreviousPowerSchemeGuid);
        var (currentGuid, currentName) = PowerPlanService.GetActiveScheme();

        if (currentGuid != targetGuid)
        {
            bool ok = PowerPlanService.SetScheme(targetGuid);
            appliedPlanName = string.IsNullOrWhiteSpace(activeRule.Label) ? activeRule.PlanType : activeRule.Label;
            return ok;
        }

        appliedPlanName = currentName;
        return false;
    }
}
