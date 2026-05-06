using System;
using System.Threading;
using System.Threading.Tasks;
using PowerMonitor.Config;
using PowerMonitor.Data;
using PowerMonitor.Hardware;

namespace PowerMonitor.Services;

/// <summary>
/// Motor de logging en background. Usado en modo consola.
/// En modo WPF, el MainViewModel maneja el loop directamente.
/// </summary>
public sealed class MonitorService
{
    private readonly MonitorConfig _config;
    private readonly DatabaseService _db;

    public MonitorService(MonitorConfig config, DatabaseService db)
    {
        _config = config;
        _db = db;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        Console.WriteLine($"[PowerMonitor] Polling: {_config.PollingIntervalMinutes}min | Precisión: {_config.Accuracy}");

        using var reader = new HardwareReader(_config);

        await TakeAndSaveAsync(reader, ct);

        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(_config.PollingIntervalMinutes), ct); }
            catch (TaskCanceledException) { break; }

            await TakeAndSaveAsync(reader, ct);
        }
    }

    private async Task TakeAndSaveAsync(HardwareReader reader, CancellationToken ct)
    {
        try
        {
            var s = await reader.ReadAsync(ct);
            var r = new PowerReading(
                Timestamp: DateTime.Now,
                CpuWatts: s.CpuWatts,
                GpuWatts: s.GpuWatts,
                DiskWatts: s.DiskWatts,
                BasalWatts: s.BasalWatts,
                TotalWatts: s.TotalWatts,
                Mode: _config.Accuracy.ToString());


            _db.Insert(r);

            Console.WriteLine(
                $"[{r.Timestamp:HH:mm:ss}] " +
                $"Total: {s.TotalWatts,7:F2} W | " +
                $"CPU: {Fmt(s.CpuWatts)} | GPU: {Fmt(s.GpuWatts)} | " +
                $"Disco: {s.DiskWatts:F1} W | Basal: {s.BasalWatts:F0} W");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Console.WriteLine($"[ERROR] {ex.Message}"); }
    }

    private static string Fmt(float? w) => w.HasValue ? $"{w.Value:F2} W" : "N/D";
}