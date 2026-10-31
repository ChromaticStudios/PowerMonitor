using System;
using System.Collections.Generic;
using System.Linq;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public static class PowerPlanScheduler
{
    private static PowerPlanScheduleRule? _lastAppliedRule = null;
    private static Guid _lastAppliedGuid = Guid.Empty;

    public static void ResetTracking()
    {
        _lastAppliedRule = null;
        _lastAppliedGuid = Guid.Empty;
    }

    public static PowerPlanScheduleRule? GetActiveRule(IEnumerable<PowerPlanScheduleRule> rules, TimeSpan now)
    {
        var list = rules.OrderBy(r => r.GetTimeOfDay()).ToList();
        if (list.Count == 0) return null;

        var match = list.LastOrDefault(r => r.GetTimeOfDay() <= now);
        if (match != null) return match;

        return list.Last();
    }

    public static Guid ResolveGuid(PowerPlanScheduleRule rule, string? customGuid = null)
    {
        // 1. Si la regla tiene un GUID explícito guardado
        if (!string.IsNullOrWhiteSpace(rule.PlanGuid) && Guid.TryParse(rule.PlanGuid, out var g))
        {
            return g;
        }

        // 2. Si PlanType es un GUID válido
        if (!string.IsNullOrWhiteSpace(rule.PlanType) && Guid.TryParse(rule.PlanType, out var ptGuid))
        {
            return ptGuid;
        }

        // 3. Buscar en los planes reales instalados en este Windows por coincidencia de nombre
        var schemes = PowerPlanService.GetInstalledSchemes();
        foreach (var s in schemes)
        {
            if (s.Name.Equals(rule.PlanType, StringComparison.OrdinalIgnoreCase))
                return s.Guid;
        }

        // 4. Mapeo estándar para planes canónicos
        return rule.PlanType.ToLowerInvariant() switch
        {
            "eco" or "powersaver" or "economizador" => PowerPlanService.GUID_POWER_SAVER,
            "high" or "alto" or "alto rendimiento" => PowerPlanService.GUID_HIGH_PERF,
            "ultimate" or "maximo" or "máximo rendimiento" or "ultimate performance" => PowerPlanService.GUID_ULTIMATE_PERF,
            "custom" when !string.IsNullOrEmpty(customGuid) && Guid.TryParse(customGuid, out var cg) => cg,
            _ => PowerPlanService.GUID_BALANCED
        };
    }

    /// <summary>
    /// Evalúa la regla horaria activa.
    /// FIX DE NOTIFICACIONES SPAM: Compara la regla actual con _lastAppliedRule.
    /// Sólo ejecuta la acción y devuelve TRUE una única vez cuando cambia el intervalo horario.
    /// Si hay un juego activo (isGamingActive == true), el modo gamer tiene máxima prioridad y no se degrada.
    /// </summary>
    public static bool EvaluateAndApply(MonitorConfig config, bool isGamingActive, out string appliedPlanName)
    {
        appliedPlanName = "";
        if (!config.HourlyScheduleEnabled || config.PowerPlanSchedules == null || config.PowerPlanSchedules.Count == 0)
        {
            _lastAppliedRule = null;
            return false;
        }

        // 🎮 Jerarquía: Un juego activo anula el cambio de planes hacia abajo
        if (isGamingActive)
        {
            return false;
        }

        var activeRule = GetActiveRule(config.PowerPlanSchedules, DateTime.Now.TimeOfDay);
        if (activeRule == null) return false;

        // Si ya aplicamos esta misma regla horaria, NO hacer nada ni spamear notificaciones
        if (_lastAppliedRule != null &&
            _lastAppliedRule.StartTime == activeRule.StartTime &&
            _lastAppliedRule.PlanType == activeRule.PlanType &&
            _lastAppliedRule.PlanGuid == activeRule.PlanGuid &&
            _lastAppliedRule.TargetHz == activeRule.TargetHz)
        {
            return false;
        }

        _lastAppliedRule = activeRule;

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
        Guid targetGuid = ResolveGuid(activeRule, config.PreviousPowerSchemeGuid);
        var (currentGuid, currentName) = PowerPlanService.GetActiveScheme();

        if (currentGuid != targetGuid)
        {
            bool ok = PowerPlanService.SetScheme(targetGuid);
            _lastAppliedGuid = targetGuid;
            appliedPlanName = string.IsNullOrWhiteSpace(activeRule.Label)
                ? PowerPlanService.GetSchemeFriendlyName(targetGuid)
                : activeRule.Label;
            return ok;
        }

        appliedPlanName = currentName;
        return false;
    }
}
