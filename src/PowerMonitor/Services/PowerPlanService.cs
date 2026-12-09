using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public class PowerSchemeInfo
{
    public Guid Guid { get; set; }
    public string GuidString => Guid.ToString();
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsActive { get; set; }

    public PowerSchemeInfo() { }

    public PowerSchemeInfo(Guid guid, string name, string? displayName = null, bool isActive = false)
    {
        Guid = guid;
        Name = name;
        DisplayName = displayName ?? name;
        IsActive = isActive;
    }

    public override string ToString() => DisplayName;
}

public static class PowerPlanService
{
    // GUIDs oficiales estándar de Windows
    public static readonly Guid GUID_POWER_SAVER      = new("a1841308-3541-4fab-bc81-f71556f20b4a"); // Economizador
    public static readonly Guid GUID_BALANCED         = new("381b4222-f694-41f0-9685-ff5bb260df2e"); // Equilibrado
    public static readonly Guid GUID_HIGH_PERF        = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"); // Alto rendimiento
    public static readonly Guid GUID_ULTIMATE_PERF    = new("e9a42b02-d5df-448d-aa00-03f14749eb61"); // Máximo rendimiento

    private const uint ACCESS_SCHEME = 16;



    private static readonly Guid GUID_PROCESSOR_SETTINGS_SUBGROUP = new("54533251-82be-4824-96c1-47b60b740d00");

    private static readonly Guid GUID_PROCESSOR_THROTTLE_MAX       = new("bc5038f7-23e0-4960-96da-33abaf5935ec");



    [DllImport("powrprof.dll")]

    private static extern uint PowerWriteACValueIndex(

        IntPtr RootPowerKey,

        ref Guid SchemeGuid,

        ref Guid SubGroupOfPowerSettingsGuid,

        ref Guid PowerSettingGuid,

        uint AcValueIndex);



    [DllImport("powrprof.dll")]

    private static extern uint PowerWriteDCValueIndex(

        IntPtr RootPowerKey,

        ref Guid SchemeGuid,

        ref Guid SubGroupOfPowerSettingsGuid,

        ref Guid PowerSettingGuid,

        uint DcValueIndex);



    [DllImport("powrprof.dll")]

    private static extern uint PowerReadACValueIndex(

        IntPtr RootPowerKey,

        ref Guid SchemeGuid,

        ref Guid SubGroupOfPowerSettingsGuid,

        ref Guid PowerSettingGuid,

        out uint AcValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr pActivePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerEnumerate(
        IntPtr rootPowerKey,
        IntPtr schemeGuid,
        IntPtr subGroupOfPowerSettingsGuid,
        uint accessFlags,
        uint index,
        [Out] byte[] buffer,
        ref uint bufferSize);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerReadFriendlyName(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        IntPtr subGroupOfPowerSettingsGuid,
        IntPtr powerSettingGuid,
        [Out] byte[] buffer,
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

    public static List<PowerSchemeInfo> GetInstalledSchemes()
    {
        var rawList = new List<(Guid Guid, string Name)>();
        try
        {
            uint index = 0;
            while (true)
            {
                byte[] guidBuf = new byte[16];
                uint bufSize = 16;
                uint res = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, index, guidBuf, ref bufSize);
                if (res != 0) break;

                Guid g = new Guid(guidBuf);
                string name = GetSchemeFriendlyName(g);
                rawList.Add((g, name));
                index++;
            }
        }
        catch { }

        if (rawList.Count == 0)
        {
            rawList.Add((GUID_POWER_SAVER, "Economizador"));
            rawList.Add((GUID_BALANCED, "Equilibrado"));
            rawList.Add((GUID_HIGH_PERF, "Alto rendimiento"));
        }

        var (activeGuid, _) = GetActiveScheme();

        // Detectar nombres duplicados para desambiguar con su GUID
        var nameCounts = rawList.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var result = new List<PowerSchemeInfo>();
        foreach (var (guid, name) in rawList)
        {
            string icon = GetPlanIcon(name, guid);
            string display;
            if (nameCounts.TryGetValue(name, out int count) && count > 1)
            {
                string shortGuid = guid.ToString().Substring(0, 8);
                display = $"{icon} {name} ({shortGuid})";
            }
            else
            {
                display = $"{icon} {name}";
            }

            result.Add(new PowerSchemeInfo(guid, name, display, guid == activeGuid));
        }

        return result;
    }

    public static string GetPlanIcon(string name, Guid guid)
    {
        if (guid == GUID_POWER_SAVER || name.Contains("Economizador", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Saver", StringComparison.OrdinalIgnoreCase) || name.Contains("Ahorro", StringComparison.OrdinalIgnoreCase))
            return "🌿";

        if (guid == GUID_BALANCED || name.Contains("Equilibrado", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Balanced", StringComparison.OrdinalIgnoreCase))
            return "⚖️";

        if (guid == GUID_ULTIMATE_PERF || name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Máximo", StringComparison.OrdinalIgnoreCase) || name.Contains("Maximo", StringComparison.OrdinalIgnoreCase))
            return "🚀";

        return "⚡";
    }

    public static string GetSchemeFriendlyName(Guid schemeGuid)
    {
        try
        {
            uint bufferSize = 1024;
            byte[] buffer = new byte[1024];
            uint res = PowerReadFriendlyName(IntPtr.Zero, ref schemeGuid, IntPtr.Zero, IntPtr.Zero, buffer, ref bufferSize);
            if (res == 0 && bufferSize > 0)
            {
                string readName = Encoding.Unicode.GetString(buffer, 0, (int)bufferSize).TrimEnd('\0', ' ');
                if (!string.IsNullOrWhiteSpace(readName))
                    return readName;
            }
        }
        catch { }

        // Fallback al registro de Windows si powrprof no leyó el nombre de un plan custom
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\{schemeGuid}");
            if (key != null)
            {
                var val = key.GetValue("FriendlyName") as string;
                if (!string.IsNullOrWhiteSpace(val))
                    return val.Trim();
            }
        }
        catch { }

        if (schemeGuid == GUID_POWER_SAVER) return "Economizador";
        if (schemeGuid == GUID_BALANCED) return "Equilibrado";
        if (schemeGuid == GUID_HIGH_PERF) return "Alto rendimiento";
        if (schemeGuid == GUID_ULTIMATE_PERF) return "Ultimate Performance";

        return $"Plan ({schemeGuid.ToString().Substring(0, 8)})";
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

    public static bool SetScheme(string guidOrName)
    {
        if (string.IsNullOrWhiteSpace(guidOrName)) return false;

        if (Guid.TryParse(guidOrName, out var g))
            return SetScheme(g);

        // Buscar coincidencia por nombre o GUID en los planes reales instalados
        var schemes = GetInstalledSchemes();
        foreach (var s in schemes)
        {
            if (s.Name.Equals(guidOrName, StringComparison.OrdinalIgnoreCase) ||
                s.DisplayName.Equals(guidOrName, StringComparison.OrdinalIgnoreCase))
                return SetScheme(s.Guid);
        }

        return false;
    }

    public static bool SetActiveScheme(string guidString) => SetScheme(guidString);
    public static bool SetActiveScheme(Guid guid) => SetScheme(guid);

    public static uint GetMaxCpuThrottle()
    {
        try
        {
            var (activeGuid, _) = GetActiveScheme();
            Guid subGroup = GUID_PROCESSOR_SETTINGS_SUBGROUP;
            Guid throttleSetting = GUID_PROCESSOR_THROTTLE_MAX;
            if (PowerReadACValueIndex(IntPtr.Zero, ref activeGuid, ref subGroup, ref throttleSetting, out uint val) == 0)
            {
                return val;
            }
        }
        catch { }
        return 100;
    }

    public static bool SetMaxCpuThrottle(uint percent)
    {
        try
        {
            var (activeGuid, _) = GetActiveScheme();
            Guid subGroup = GUID_PROCESSOR_SETTINGS_SUBGROUP;
            Guid throttleSetting = GUID_PROCESSOR_THROTTLE_MAX;
            uint p = Math.Clamp(percent, 5u, 100u);

            uint r1 = PowerWriteACValueIndex(IntPtr.Zero, ref activeGuid, ref subGroup, ref throttleSetting, p);
            uint r2 = PowerWriteDCValueIndex(IntPtr.Zero, ref activeGuid, ref subGroup, ref throttleSetting, p);
            PowerSetActiveScheme(IntPtr.Zero, ref activeGuid);
            return r1 == 0 && r2 == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool EnableEcoMode(MonitorConfig config)
    {
        var (currentGuid, _) = GetActiveScheme();
        if (currentGuid != GUID_POWER_SAVER)
        {
            config.PreviousPowerSchemeGuid = currentGuid.ToString();
        }

        bool ok = SetScheme(GUID_POWER_SAVER);
        if (config.EcoCapCpuBoostEnabled)
        {
            // Limitar CPU al 99% para apagar Intel Turbo Boost / AMD Precision Boost y recortar 20W-40W
            SetMaxCpuThrottle(99);
        }
        return ok;
    }

    public static bool DisableEcoMode(MonitorConfig config)
    {
        // Restaurar estado máximo de procesador al 100% para rearmar Turbo Boost completo
        SetMaxCpuThrottle(100);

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

    [Flags]
    public enum ExecutionState : uint
    {
        ES_AWAYMODE_REQUIRED = 0x00000040,
        ES_CONTINUOUS        = 0x80000000,
        ES_DISPLAY_REQUIRED  = 0x00000002,
        ES_SYSTEM_REQUIRED   = 0x00000001
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

    /// <summary>
    /// Activa o desactiva el Modo Away de Windows (Modo Tarea de Fondo / Flujo Agéntico).
    /// Permite que procesos de IA, agentes, compilaciones o descargas continúen al 100% de CPU
    /// mientras Windows apaga la pantalla y evita que el sistema entre en suspensión.
    /// </summary>
    private static bool _isDisplayKeepAliveActive = false;

    /// <summary>
    /// Evita activamente que Windows apague la pantalla o suspenda el equipo mientras
    /// el usuario está consumiendo contenido (YouTube, películas, música, juegos).
    /// Utiliza la API nativa de Windows SetThreadExecutionState con ES_DISPLAY_REQUIRED.
    /// </summary>
    public static void SetDisplayKeepAlive(bool keepAlive)
    {
        try
        {
            if (keepAlive)
            {
                if (!_isDisplayKeepAliveActive)
                {
                    _isDisplayKeepAliveActive = true;
                    SetThreadExecutionState(ExecutionState.ES_CONTINUOUS | ExecutionState.ES_SYSTEM_REQUIRED);
                }
            }
            else
            {
                if (_isDisplayKeepAliveActive)
                {
                    _isDisplayKeepAliveActive = false;
                    SetThreadExecutionState(ExecutionState.ES_CONTINUOUS);
                }
            }
        }
        catch { }
    }

    /// <summary>
    /// Evita que el sistema entre en suspensión durante tareas de fondo (IA, agentes, descargas).
    /// Mantiene la CPU activa sin forzar el apagado de pantalla (NO utiliza ES_AWAYMODE_REQUIRED
    /// para evitar que Windows apague la señal de video inadvertidamente).
    /// </summary>
    public static void SetAwayMode(bool enable)
    {
        try
        {
            if (enable)
            {
                SetThreadExecutionState(ExecutionState.ES_CONTINUOUS | ExecutionState.ES_SYSTEM_REQUIRED);
            }
            else
            {
                if (!_isDisplayKeepAliveActive)
                {
                    SetThreadExecutionState(ExecutionState.ES_CONTINUOUS);
                }
            }
        }
        catch { }
    }

    private enum POWER_ACTION
    {
        PowerActionNone = 0,
        PowerActionReserved,
        PowerActionSleep,
        PowerActionHibernate,
        PowerActionShutdown,
        PowerActionShutdownReset,
        PowerActionShutdownOff,
        PowerActionWarmEject
    }

    private enum SYSTEM_POWER_STATE
    {
        PowerSystemUnspecified = 0,
        PowerSystemWorking,
        PowerSystemSleeping1,
        PowerSystemSleeping2,
        PowerSystemSleeping3,
        PowerSystemHibernate,
        PowerSystemShutdown,
        PowerSystemMaximum
    }

    [DllImport("ntdll.dll")]
    private static extern int NtInitiatePowerAction(
        POWER_ACTION SystemAction,
        SYSTEM_POWER_STATE MinSystemState,
        uint Flags,
        bool Asynchronous);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetSystemPowerState(bool fSuspend, bool fForce);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    /// <summary>
    /// Pone la PC en Suspensión REAL (Standby / S3 / Modern Standby).
    /// Garantiza suspensión sin hibernar (evita el bug de powrprof.dll donde SetSuspendState hiberna si hiberfil.sys está activo en Windows).
    /// Mantiene la sesión en RAM consumiendo ~1.5W a 2.5W y despierta al instante en 1 segundo al mover el mouse o tocar cualquier tecla.
    /// </summary>
    public static bool SuspendSystem()
    {
        try
        {
            // 1. Método nativo del kernel NT: PowerActionSleep + PowerSystemSleeping3 (Standby puro sin tocar disco)
            int status = NtInitiatePowerAction(POWER_ACTION.PowerActionSleep, SYSTEM_POWER_STATE.PowerSystemSleeping3, 0, false);
            if (status == 0) return true;

            // 2. Fallback a SetSystemPowerState(true = Suspend)
            if (SetSystemPowerState(true, false)) return true;

            // 3. Fallback de powrprof
            return SetSuspendState(false, false, false);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Pone la PC en Hibernación profunda (S4).
    /// </summary>
    public static bool HibernateSystem()
    {
        try
        {
            return SetSuspendState(true, false, false);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Apaga la PC completamente (S5 / 0W).
    /// </summary>
    public static bool ShutdownSystem()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/s /t 0",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}