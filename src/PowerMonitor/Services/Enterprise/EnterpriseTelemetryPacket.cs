using System;

namespace PowerMonitor.Services.Enterprise;

/// <summary>
/// Contrato de datos de telemetría transmitido por cada PC cliente hacia el servidor central de PowerMonitor Enterprise.
/// </summary>
public sealed class EnterpriseTelemetryPacket
{
    public string MachineName { get; set; } = Environment.MachineName;
    public string ClientTag { get; set; } = "";
    public string Department { get; set; } = "General";
    public string ClientIp { get; set; } = "";
    
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Uptime { get; set; } = "";

    public string CpuModel { get; set; } = "";
    public string GpuModel { get; set; } = "";
    
    public float? CpuWatts { get; set; }
    public float? GpuWatts { get; set; }
    public float DiskWatts { get; set; }
    public float BasalWatts { get; set; }
    public float TotalWatts { get; set; }
    
    public float? CpuTempC { get; set; }
    public float? GpuTempC { get; set; }
    
    public float PsuFactor { get; set; } = 1.0f;
    public float WallWatts { get; set; }
}
