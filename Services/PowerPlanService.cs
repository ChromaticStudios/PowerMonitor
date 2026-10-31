using System;
using System.Runtime.InteropServices;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public static class PowerPlanService
{
    // GUIDs oficiales estándar de Windows
    public static readonly Guid GUID_POWER_SAVER      = new("a1841308-3541-4fab-bc81-f71556f20b4a"); // Economizador
    public static readonly Guid GUID_BALANCED         = new("381b4222-f694-41f0-9685-ff5bb260df2e"); // Equilibrado
    public static readonly Guid GUID_HIGH_PERF        = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); // Alto rendimiento
    public static readonly Guid GUID_ULTIMATE_PERF    = new("e9a42b02-d5df-448d-aa00-03f14749eb61"); // Máximo rendimiento

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr pActivePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint PowerReadFriendlyName(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        IntPtr subGroupOfPowerSettingsGuid,
        IntPtr powerSettingGuid,
        [Out] char[] buffer,
        ref uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static (Guid Guid, string Name) GetActiveScheme()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr pGuid) == 0 && pGuid != IntPtr.Zero)
            {
                var guid = Marshal.PtrToStructure<Guid>(pGuid);
                LocalFree(pGuid);

                string name = GetSchemeFriendlyName(guid);
                return (guid, name);
            }
        }
        catch { }

        return (GUID_BALANCED, "Equilibrado");
    }

    public static string GetSchemeFriendlyName(Guid schemeGuid)
    {
        try
        {
            uint bufferSize = 256;
            char[] buffer = new char[256];
            uint res = PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, buffer, ref bufferSize);
            if (res == 0 && bufferSize > 0)
            {
                return new string(buffer, 0, (int)(bufferSize / sizeof(char))).TrimEnd('\0', ' ');
            }
        }
        catch { }

        if (schemeGuid == GUID_POWER_SAVER) return "Economizador";
        if (schemeGuid == GUID_BALANCED) return "Equilibrado";
        if (schemeGuid == GUID_HIGH_PERF) return "Alto rendimiento";
        if (schemeGuid == GUID_ULTIMATE_PERF) return "Ultimate Performance";

        return "Personalizado";
    }

    public static bool IsEcoModeActive()
    {
        var (guid, name) = GetActiveScheme();
        if (guid == GUID_POWER_SAVER) return true;
        if (name.Contains("Economizador", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Power Saver", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Ahorro", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static bool SetScheme(Guid schemeGuid)
    {
        try
        {
            return PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetScheme(string guidString)
    {
        if (Guid.TryParse(guidString, out var g))
            return SetScheme(g);
        return false;
    }

    public static bool SetActiveScheme(string guidString) => SetScheme(guidString);
    public static bool SetActiveScheme(Guid guid) => SetScheme(guid);

    public static bool EnableEcoMode(MonitorConfig config)
    {
        var (currentGuid, _) = GetActiveScheme();
        if (currentGuid != GUID_POWER_SAVER)
        {
            // Guardar el plan previo del usuario para poder restaurarlo exactamente
            config.PreviousPowerSchemeGuid = currentGuid.ToString();
        }

        return SetScheme(GUID_POWER_SAVER);
    }

    public static bool DisableEcoMode(MonitorConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.PreviousPowerSchemeGuid) &&
            Guid.TryParse(config.PreviousPowerSchemeGuid, out var prevGuid))
        {
            if (prevGuid != GUID_POWER_SAVER)
            {
                bool ok = SetScheme(prevGuid);
                config.PreviousPowerSchemeGuid = "";
                return ok;
            }
        }

        // Si no había plan previo guardado o era inválido, restaurar Equilibrado estándar
        return SetScheme(GUID_BALANCED);
    }

    public static bool ToggleEcoMode(MonitorConfig config)
    {
        if (IsEcoModeActive())
        {
            return DisableEcoMode(config);
        }
        else
        {
            return EnableEcoMode(config);
        }
    }
}
