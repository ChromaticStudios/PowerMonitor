using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace PowerMonitor.Services;

/// <summary>
/// Aplica optimizaciones al proceso actual para reducir impacto en juegos y FPS.
/// Soporta arranque suave (progressive warmup) para evitar sobrecargar CPUs viejas o en frío al encender la PC.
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
    /// 1. Inicia en prioridad Normal para garantizar carga completa y suave de XAML, DirectX y sensores.
    /// 2. Aplica rampa progresiva a BelowNormal y EcoQoS tras 15 segundos para no consumir recursos innecesarios.
    /// </summary>
    public static void Apply(bool progressiveWarmup = false)
    {
        var proc = System.Diagnostics.Process.GetCurrentProcess();

        try
        {
            // Arrancar siempre en prioridad Normal para evitar degradación de renderizado en WPF y demoras de driver
            proc.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal;
        }
        catch { }

        // Aplicar optimizaciones en segundo plano y EcoQoS tras estabilizar el arranque
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(15000);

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

                proc.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            }
            catch { }
        });
    }

    /// <summary>
    /// Cuando el modo es Alta/MuyAlta/UltraAlta el usuario espera más precisión,
    /// subimos a Normal o High para que las muestras no se retrasen por throttling.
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
