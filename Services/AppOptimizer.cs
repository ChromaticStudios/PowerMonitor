using System.Runtime.InteropServices;

namespace PowerMonitor.Services;

/// <summary>
/// Aplica optimizaciones al proceso actual para reducir impacto en juegos y FPS.
/// </summary>
public static class AppOptimizer
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 1;
    private const int ProcessPowerThrottling = 4;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess, int ProcessInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE info, uint size);

    /// <summary>
    /// 1. Prioridad BelowNormal (cero impacto en FPS).
    /// 2. EcoQoS en Win11 → aparece como "Eficiente" en Task Manager.
    /// 3. Afinidad a E-cores en híbridos Intel 12th+ (≥8 cores lógicos).
    /// </summary>
    public static void Apply()
    {
        var proc = System.Diagnostics.Process.GetCurrentProcess();

        try { proc.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; }
        catch { /* sandbox / restricción → ignorar */ }

        // EcoQoS: solo Win11 22000+
        var v = Environment.OSVersion.Version;
        if (v.Major >= 10 && v.Build >= 22000)
        {
            try
            {
                var state = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                    ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                    StateMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED
                };
                SetProcessInformation(
                    proc.Handle, ProcessPowerThrottling,
                    ref state, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
            }
            catch { }
        }

        // Afinidad: mitad superior del CPU (E-cores) solo si hay ≥8 cores
        int cores = Environment.ProcessorCount;
        if (cores >= 8)
        {
            try
            {
                long mask = 0;
                for (int i = cores / 2; i < cores; i++)
                    mask |= 1L << i;
                if (mask > 0)
                    proc.ProcessorAffinity = new nint(mask);
            }
            catch { }
        }
    }

    /// <summary>
    /// Cuando el modo es Alta/MuyAlta/UltraAlta el usuario espera más precisión,
    /// subimos a Normal o High para que las muestras no se retrasen por throttling.
    /// UltraEspecifica (x3) y UltraAlta → Prioridad High
    /// Alta/MuyAlta → Prioridad Normal
    /// Bajo/Medio → BelowNormal (eficiente)
    /// </summary>
    public static void SetHighAccuracyPriority(bool enable)
    {
        try
        {
            var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.PriorityClass = enable
                ? System.Diagnostics.ProcessPriorityClass.Normal
                : System.Diagnostics.ProcessPriorityClass.BelowNormal;
        }
        catch { }
    }

    /// <summary>
    /// Ultra precisión especial (x3) sube a High para máxima exactitud
    /// </summary>
    public static void SetUltraSpecificPriority(bool enable)
    {
        try
        {
            var proc = System.Diagnostics.Process.GetCurrentProcess();
            proc.PriorityClass = enable
                ? System.Diagnostics.ProcessPriorityClass.High
                : System.Diagnostics.ProcessPriorityClass.BelowNormal;
        }
        catch { }
    }
}