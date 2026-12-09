using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PowerMonitor.Services;

/// <summary>
/// Gestiona prioridades de proceso, estado de limitación energética (EcoQoS)
/// y afinidad de núcleos (redirigiendo procesos vampiro a E-cores o núcleos secundarios).
/// </summary>
public static class ProcessPowerManager
{
    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint PROCESS_SET_QUOTA = 0x0100;

    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 1;
    private const int ProcessPowerThrottling = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int ProcessInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(
        IntPtr hProcess, int ProcessInformationClass,
        out PROCESS_POWER_THROTTLING_STATE info, uint size);

    private static readonly System.Collections.Generic.HashSet<string> _throttledProcesses = new(StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Calcula la máscara de afinidad de núcleos eficientes (E-cores o mitad superior de hilos).
    /// En arquitecturas híbridas (Intel 12th+), los E-cores están al final.
    /// En procesadores tradicionales, libera los núcleos 0..3 (donde corren juegos y tareas interactivas).
    /// </summary>
    public static IntPtr GetEfficiencyAffinityMask()
    {
        int total = Environment.ProcessorCount;
        if (total <= 2)
        {
            return (IntPtr)((1L << total) - 1);
        }

        int effStart = total >= 8 ? total / 2 : Math.Max(1, total - 2);
        long mask = 0;
        for (int i = effStart; i < total; i++)
        {
            mask |= (1L << i);
        }
        return (IntPtr)mask;
    }

    /// <summary>
    /// Retorna la máscara de afinidad con todos los núcleos lógicos habilitados.
    /// </summary>
    public static IntPtr GetFullAffinityMask()
    {
        int total = Math.Min(Environment.ProcessorCount, 64);
        if (total == 64) return (IntPtr)(-1L);
        return (IntPtr)((1L << total) - 1);
    }

    public static bool SetCoreAffinity(int pid, IntPtr affinityMask)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.ProcessorAffinity = affinityMask;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ApplyEcoQoS(int pid, bool enable)
    {
        IntPtr hProcess = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (hProcess == IntPtr.Zero) return false;

        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                StateMask = enable ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
            };

            return SetProcessInformation(hProcess, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    public static bool SetPriority(int pid, ProcessPriorityClass priority)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.PriorityClass = priority;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ThrottleProcess(int pid, bool routeToEfficiencyCores = true)
    {
        bool pOk = SetPriority(pid, ProcessPriorityClass.BelowNormal);
        bool qOk = ApplyEcoQoS(pid, true);
        bool aOk = false;
        if (routeToEfficiencyCores)
        {
            aOk = SetCoreAffinity(pid, GetEfficiencyAffinityMask());
        }
        return pOk || qOk || aOk;
    }

    public static bool RestoreProcess(int pid)
    {
        bool pOk = SetPriority(pid, ProcessPriorityClass.Normal);
        bool qOk = ApplyEcoQoS(pid, false);
        bool aOk = SetCoreAffinity(pid, GetFullAffinityMask());
        return pOk || qOk || aOk;
    }

    public static int BoostGameProcesses(string gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return 0;
        int count = 0;
        string clean = gameName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? gameName[..^4] : gameName;

        try
        {
            var procs = Process.GetProcesses();
            foreach (var p in procs)
            {
                try
                {
                    if (p.ProcessName.Contains(clean, StringComparison.OrdinalIgnoreCase))
                    {
                        if (p.PriorityClass != ProcessPriorityClass.High)
                        {
                            p.PriorityClass = ProcessPriorityClass.High;
                        }
                        ApplyEcoQoS(p.Id, false);
                        p.ProcessorAffinity = GetFullAffinityMask();
                        count++;
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch { }

        return count;
    }

    public static int ThrottleByName(string processName, bool routeToEfficiencyCores = true)
    {
        if (string.IsNullOrWhiteSpace(processName)) return 0;
        int count = 0;
        string clean = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;

        try
        {
            var procs = Process.GetProcessesByName(clean);
            foreach (var p in procs)
            {
                try
                {
                    ThrottleProcess(p.Id, routeToEfficiencyCores);
                    _throttledProcesses.Add(clean);
                    count++;
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch { }

        return count;
    }

    /// <summary>
    /// Comprueba si un proceso individual tiene actualmente activo el modo EcoQoS.
    /// </summary>
    public static bool IsEcoQoSActive(int pid)
    {
        IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (hProcess == IntPtr.Zero) return false;

        try
        {
            var state = new PROCESS_POWER_THROTTLING_STATE
            {
                Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION
            };

            if (GetProcessInformation(hProcess, ProcessPowerThrottling, out state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
            {
                return (state.StateMask & PROCESS_POWER_THROTTLING_EXECUTION_SPEED) != 0;
            }
        }
        catch { }
        finally
        {
            CloseHandle(hProcess);
        }

        return false;
    }

    /// <summary>
    /// Comprueba si los procesos con dicho nombre ya se encuentran en Modo Eficiencia (EcoQoS o prioridad reducida).
    /// Evita mostrar botones redundantes de limitación cuando el sistema o el usuario ya lo limitaron.
    /// </summary>
    public static bool IsProcessNameEcoQoS(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        string clean = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName[..^4] : processName;

        if (_throttledProcesses.Contains(clean)) return true;

        try
        {
            var procs = Process.GetProcessesByName(clean);
            if (procs.Length == 0) return false;

            int ecoCount = 0;
            foreach (var p in procs)
            {
                try
                {
                    if (IsEcoQoSActive(p.Id) || p.PriorityClass == ProcessPriorityClass.Idle || p.PriorityClass == ProcessPriorityClass.BelowNormal)
                    {
                        ecoCount++;
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }

            if (ecoCount > 0 && ecoCount >= procs.Length / 2)
            {
                _throttledProcesses.Add(clean);
                return true;
            }
        }
        catch { }

        return false;
    }
}
