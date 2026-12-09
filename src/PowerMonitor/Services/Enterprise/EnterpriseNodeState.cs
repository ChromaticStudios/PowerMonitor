using System;

namespace PowerMonitor.Services.Enterprise;

/// <summary>
/// Estado en tiempo real de cada PC cliente registrada en el servidor de PowerMonitor Enterprise.
/// </summary>
public sealed class EnterpriseNodeState
{
    public string Id { get; }
    public EnterpriseTelemetryPacket LatestPacket { get; set; }
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public double TotalKwhAccumulated { get; set; }
    public long SampleCount { get; set; }
    public float MinWatts { get; set; }
    public float MaxWatts { get; set; }
    public double SumWatts { get; set; }
    public float AverageWatts => SampleCount > 0 ? (float)(SumWatts / SampleCount) : LatestPacket.TotalWatts;

    public EnterpriseNodeState(string id, EnterpriseTelemetryPacket initialPacket)
    {
        Id = id;
        LatestPacket = initialPacket;
        FirstSeenUtc = DateTime.UtcNow;
        LastSeenUtc = DateTime.UtcNow;
        SampleCount = 1;
        MinWatts = initialPacket.TotalWatts;
        MaxWatts = initialPacket.TotalWatts;
        SumWatts = initialPacket.TotalWatts;
    }

    public bool IsOnline => (DateTime.UtcNow - LastSeenUtc).TotalSeconds < 12.0;

    public void Update(EnterpriseTelemetryPacket packet)
    {
        var now = DateTime.UtcNow;
        double elapsedHours = (now - LastSeenUtc).TotalHours;
        if (elapsedHours > 0 && elapsedHours < 1.0)
        {
            // Integración de energía en kWh (Watts / 1000 * horas)
            TotalKwhAccumulated += (packet.TotalWatts / 1000.0) * elapsedHours;
        }

        LatestPacket = packet;
        LastSeenUtc = now;
        SampleCount++;
        if (packet.TotalWatts < MinWatts || MinWatts <= 0.01f) MinWatts = packet.TotalWatts;
        if (packet.TotalWatts > MaxWatts) MaxWatts = packet.TotalWatts;
        SumWatts += packet.TotalWatts;
    }
}
