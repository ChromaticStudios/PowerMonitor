using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PowerMonitor.Services;

public static class ProcessPowerManager
{
    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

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
    private static extern bool CloseHandle(IntPtr handle);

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

    public static bool ThrottleProcess(int pid)
    {
        bool pOk = SetPriority(pid, ProcessPriorityClass.BelowNormal);
        bool qOk = ApplyEcoQoS(pid, true);
        return pOk || qOk;
    }

    public static bool RestoreProcess(int pid)
    {
        bool pOk = SetPriority(pid, ProcessPriorityClass.Normal);
        bool qOk = ApplyEcoQoS(pid, false);
        return pOk || qOk;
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
                        if (p.PriorityClass != ProcessPriorityClass.AboveNormal && p.PriorityClass != ProcessPriorityClass.High)
                        {
                            p.PriorityClass = ProcessPriorityClass.AboveNormal;
                            ApplyEcoQoS(p.Id, false); // Quitar cualquier limitación de velocidad
                            count++;
                        }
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

    public static int ThrottleByName(string processName)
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
                    ThrottleProcess(p.Id);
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
}
