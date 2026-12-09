using System;

namespace PowerMonitor.Services;

/// <summary>
/// Payload serializado como JSON que recibe JARVIS, CLI y API HTTP local.
/// { get; set; } para que System.Text.Json deserialice sin source generator.
/// </summary>
public sealed class HardwarePayload
{
    public DateTime Timestamp        { get; set; }
    public string   CpuName          { get; set; } = "";
    public string   GpuName          { get; set; } = "";
    public float?   CpuWatts         { get; set; }
    public float?   GpuWatts         { get; set; }
    public float    DiskWatts        { get; set; }
    public float    BasalWatts       { get; set; }
    public float    DramWatts        { get; set; }
    public float    MotherboardWatts { get; set; }
    public float    FansWatts        { get; set; }
    public float    UsbWatts         { get; set; }
    public float    MiscWatts        { get; set; }
    public float    MonitorWatts     { get; set; }
    public float    TotalWatts       { get; set; }
    public float?   CpuTempC         { get; set; }
    public float?   GpuTempC         { get; set; }
    public bool     GpuIsIgpu        { get; set; }
    public string   Uptime           { get; set; } = "";
    public string   TopProcess       { get; set; } = "";

    // ── Modo Solar y Batería ─────────────────────────────────────────────────
    public bool     SolarEnabled              { get; set; }
    public bool     IsSolarActive             { get; set; }
    public bool     IsOnBattery               { get; set; }
    public float?   BatteryPercent            { get; set; }
    public float?   BatteryRemainingWh        { get; set; }
    public float?   BatteryTotalWh            { get; set; }
    public string   BatteryRemainingDisplay   { get; set; } = "";
    public string   BatteryAutonomyDisplay    { get; set; } = "";
    public float?   EstimatedRemainingHours   { get; set; }
    public int?     EstimatedRemainingMinutes { get; set; }
    public float?   SolarGenerationWatts      { get; set; }
    public float?   NetBatteryPowerWatts      { get; set; }
    public bool     IsSolarSurplus            { get; set; }
    public string   SolarBalanceDisplay       { get; set; } = "";
    public string   SolarStatusTitle          { get; set; } = "";
    public string   WeatherCondition          { get; set; } = "";
    public float    WeatherSolarFactor        { get; set; } = 1.0f;
}

/// <summary>
/// Respuesta JSON enfocada en Modo Solar y Autonomía de Batería para IA, Sandboxes y CMD.
/// </summary>
public sealed class BatteryStatusPayload
{
    public DateTime Timestamp                 { get; set; }
    public bool     SolarEnabled              { get; set; }
    public bool     IsSolarActive             { get; set; }
    public bool     IsOnBattery               { get; set; }
    public float?   BatteryPercent            { get; set; }
    public float?   BatteryRemainingWh        { get; set; }
    public float?   BatteryTotalWh            { get; set; }
    public float?   EstimatedRemainingHours   { get; set; }
    public int?     EstimatedRemainingMinutes { get; set; }
    public string   BatteryAutonomyDisplay    { get; set; } = "";
    public string   BatteryRemainingDisplay   { get; set; } = "";
    public string   SolarStatusTitle          { get; set; } = "";
    public float?   SolarGenerationWatts      { get; set; }
    public float?   NetBatteryPowerWatts      { get; set; }
    public bool     IsSolarSurplus            { get; set; }
    public string   SolarBalanceDisplay       { get; set; } = "";
    public float    TotalConsumptionWatts     { get; set; }
    public string   WeatherCondition          { get; set; } = "";
    public float    WeatherSolarFactor        { get; set; } = 1.0f;

    public static BatteryStatusPayload FromHardware(HardwarePayload p) => new()
    {
        Timestamp                 = p.Timestamp,
        SolarEnabled              = p.SolarEnabled,
        IsSolarActive             = p.IsSolarActive,
        IsOnBattery               = p.IsOnBattery,
        BatteryPercent            = p.BatteryPercent,
        BatteryRemainingWh        = p.BatteryRemainingWh,
        BatteryTotalWh            = p.BatteryTotalWh,
        EstimatedRemainingHours   = p.EstimatedRemainingHours,
        EstimatedRemainingMinutes = p.EstimatedRemainingMinutes,
        BatteryAutonomyDisplay    = p.BatteryAutonomyDisplay,
        BatteryRemainingDisplay   = p.BatteryRemainingDisplay,
        SolarStatusTitle          = p.SolarStatusTitle,
        SolarGenerationWatts      = p.SolarGenerationWatts,
        NetBatteryPowerWatts      = p.NetBatteryPowerWatts,
        IsSolarSurplus            = p.IsSolarSurplus,
        SolarBalanceDisplay       = p.SolarBalanceDisplay,
        TotalConsumptionWatts     = p.TotalWatts,
        WeatherCondition          = p.WeatherCondition,
        WeatherSolarFactor        = p.WeatherSolarFactor,
    };
}
