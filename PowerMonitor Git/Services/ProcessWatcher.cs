using System.Diagnostics;

namespace PowerMonitor.Services;

/// <summary>
/// Detecta qué proceso consume más CPU en tiempo real usando delta de TotalProcessorTime.
/// Sin WMI, sin PerformanceCounter global → overhead mínimo.
/// </summary>
public sealed class ProcessWatcher
{
    private Dictionary<int, TimeSpan> _prevTimes = new();
    private DateTime _prevMeasure = DateTime.UtcNow;

    /// <summary>Devuelve (nombre, %CPU) del proceso más activo, excluyendo el propio.</summary>
    public (string Name, double CpuPercent) GetTopProcess()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _prevMeasure).TotalSeconds;
        _prevMeasure = now;

        if (elapsed < 0.1) return ("---", 0);

        var processes = Process.GetProcesses();
        var current = new Dictionary<int, (string Name, TimeSpan Cpu)>(processes.Length);

        foreach (var p in processes)
        {
            try { current[p.Id] = (p.ProcessName, p.TotalProcessorTime); }
            catch { /* proceso terminó mientras iteramos */ }
        }

        string topName = "---";
        double topPercent = 0;
        int myPid = Environment.ProcessId;

        foreach (var kvp in current)
        {
            int pid = kvp.Key;
            string name = kvp.Value.Name;
            TimeSpan cpu = kvp.Value.Cpu;

            if (pid == myPid) continue;
            if (!_prevTimes.TryGetValue(pid, out var prev)) continue;

            double delta = (cpu - prev).TotalSeconds
                           / (elapsed * Environment.ProcessorCount) * 100;
            if (delta > topPercent)
            {
                topPercent = delta;
                topName = name;
            }
        }

        _prevTimes = current.ToDictionary(x => x.Key, x => x.Value.Cpu);
        return (topName, Math.Min(topPercent, 100));
    }
}