using System.Diagnostics;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using PowerMonitor.Config;

namespace PowerMonitor.Hardware;

/// <summary>
/// Snapshot de una lectura completa del sistema.
/// IMPORTANTE: el campo GpuIncludedInCpu=true indica que la GPU integrada
/// ya está contada dentro de CpuWatts (RAPL Package incluye el uncore/iGPU).
/// En ese caso GpuWatts es null y no hay double-counting.
/// </summary>
public readonly record struct SensorSnapshot(
    float? CpuWatts,
    float? GpuWatts,          // null si iGPU sin dGPU (ya incluida en CPU Package)
    float DiskWatts,
    float BasalWatts,
    bool GpuIncludedInCpu,  // true → mostrar "Incluida en CPU" en UI
    string CpuModelName,
    string GpuModelName)
{
    /// <summary>
    /// Total = CPU + GPU_discreta (si existe) + Discos + Basal.
    /// La iGPU integrada ya está en CpuWatts si GpuIncludedInCpu=true.
    /// </summary>
    public float TotalWatts =>
        (CpuWatts ?? 0f) + (GpuWatts ?? 0f) + DiskWatts + BasalWatts;
}

public sealed class HardwareReader : IDisposable
{
    private readonly MonitorConfig _config;
    private float _basalWatts;
    private Computer? _computer;
    private readonly UpdateVisitor _visitor = new();

    // Cache de hardware detectado en warm-up
    private bool _hasDiscreteGpu = false;
    private string _cpuName = "CPU";
    private string _gpuName = "GPU";

    // ── Win32: detectar batería para saber si es laptop ───────────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        /// <summary>128 = sin batería (desktop). Cualquier otro = portátil.</summary>
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    // ─────────────────────────────────────────────────────────────────────────

    public HardwareReader(MonitorConfig config)
    {
        _config = config;
        _basalWatts = 0f;

        InitLhm();
    }

    // ── Propiedades públicas (leídas por el ViewModel para mostrar info) ──────
    public float BasalWatts => _basalWatts;
    public string CpuModelName => _cpuName;
    public string GpuModelName => _gpuName;
    public bool HasDiscreteGpu => _hasDiscreteGpu;

    // ── API pública ───────────────────────────────────────────────────────────

    /// <summary>
    /// Lectura rápida, 1 muestra. Usada por el timer de UI (cada 1s).
    /// No bloquea: llámalo desde Task.Run() para no trabar la UI.
    /// </summary>
    public SensorSnapshot ReadCurrentWatts() => ReadSingleSample();

    /// <summary>
    /// Lectura respetando el modo de precisión. Para guardar en DB.
    /// En modo Alta/MuyAlta puede tardar varios segundos.
    /// </summary>
    public async Task<SensorSnapshot> ReadAsync(CancellationToken ct = default) =>
        _config.Accuracy is AccuracyMode.Alta or AccuracyMode.MuyAlta
            ? await ReadHighAccuracyAsync(ct)
            : ReadSingleSample();

    // ── Inicialización ────────────────────────────────────────────────────────

    private float AutoDetectBasal()
    {
        // Estimación basal por componentes: motherboard + RAM + ventilación
        // Se usa como base cuando no hay medidor físico de pared.
        float baseBoard = 12f;

        var ramGb = Math.Max(4, (float)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024d * 1024d * 1024d)));
        float ramWatts = MathF.Ceiling(ramGb / 8f) * 1.5f;

        float coolingWatts = EstimateCoolingWattsFromSensors();

        bool laptop = GetSystemPowerStatus(out var ps) && ps.BatteryFlag != 128;
        float laptopPanel = laptop ? 3.5f : 0f;
        float platform = laptop ? 5f : 10f;

        return MathF.Max(14f, baseBoard + ramWatts + coolingWatts + laptopPanel + platform);
    }

    private float EstimateCoolingWattsFromSensors()
    {
        if (_computer is null) return 1.5f;

        int fanLike = 0;
        foreach (var hw in _computer.Hardware)
        {
            foreach (var s in hw.Sensors)
            {
                if (s.SensorType == SensorType.Fan && s.Value.HasValue && s.Value.Value > 0)
                    fanLike++;
            }
        }

        // 1.2W aprox por fan activo en idle (estimación conservadora)
        return Math.Max(1.2f, fanLike * 1.2f);
    }

    private void InitLhm()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = true,
            IsMemoryEnabled = true,
            IsNetworkEnabled = false,
            IsBatteryEnabled = false,
            IsPsuEnabled = false,
        };
        _computer.Open();

        // Warm-up: primera lectura siempre tiene valores estabilizados después de esto
        _computer.Accept(_visitor);

        // Detectar hardware disponible
        WarmUpAndDetect();

        if (_config.BasalWattsOverride.HasValue)
            _basalWatts = _config.BasalWattsOverride.Value;
        else
            _basalWatts = AutoDetectBasal();
    }

    private void WarmUpAndDetect()
    {
        if (_computer is null) return;
        foreach (var hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    _cpuName = hw.Name;
                    break;
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                    _hasDiscreteGpu = true;
                    _gpuName = hw.Name;
                    break;
                case HardwareType.GpuIntel:
                    // Solo asignar nombre si no hay dGPU ya detectada
                    if (!_hasDiscreteGpu) _gpuName = hw.Name;
                    break;
            }
        }
    }

    // ── Modos de lectura ──────────────────────────────────────────────────────

    private async Task<SensorSnapshot> ReadHighAccuracyAsync(CancellationToken ct)
    {
        int n = _config.Accuracy == AccuracyMode.MuyAlta
            ? Math.Max(_config.HighAccuracySamples, 10)
            : _config.HighAccuracySamples;

        double cpuSum = 0, gpuSum = 0, diskSum = 0;
        int cpuN = 0, gpuN = 0;

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            var s = ReadSingleSample();
            if (s.CpuWatts.HasValue) { cpuSum += s.CpuWatts.Value; cpuN++; }
            if (s.GpuWatts.HasValue) { gpuSum += s.GpuWatts.Value; gpuN++; }
            diskSum += s.DiskWatts;
            if (i < n - 1) await Task.Delay(1_000, ct);
        }

        return new SensorSnapshot(
            CpuWatts: cpuN > 0 ? (float)(cpuSum / cpuN) : null,
            GpuWatts: gpuN > 0 ? (float)(gpuSum / gpuN) : null,
            DiskWatts: (float)(diskSum / n),
            BasalWatts: _basalWatts,
            GpuIncludedInCpu: !_hasDiscreteGpu,
            CpuModelName: _cpuName,
            GpuModelName: _gpuName);
    }

    private SensorSnapshot ReadSingleSample()
    {
        if (_computer is null)
            return new SensorSnapshot(null, null, 3f, _basalWatts, !_hasDiscreteGpu, _cpuName, _gpuName);

        _computer.Accept(_visitor);

        float? cpuW = null;
        float? gpuW = null;
        float diskW = 0f;

        foreach (var hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu:
                    cpuW = FindCpuPackagePower(hw);
                    break;

                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                    // GPU discreta → su propio sensor de potencia, sumar al total
                    gpuW ??= hw.Sensors
                        .Where(s => s.SensorType == SensorType.Power && s.Value > 0)
                        .OrderByDescending(s => s.Value)
                        .FirstOrDefault()?.Value;
                    break;

                case HardwareType.GpuIntel:
                    // ⚠ RAPL Package ya incluye el uncore/iGPU en su medición.
                    // Si sumamos aquí también → double counting.
                    // Ignoramos siempre. En UI mostramos "Incluida en CPU".
                    break;

                case HardwareType.Storage:
                    // Solo drives internos (no USB/removibles)
                    if (!IsUsbOrRemovable(hw))
                        diskW += ReadDriveWatts(hw);
                    break;
            }
        }

        // Si no encontramos discos internos, asumir mínimo (1 SSD)
        if (diskW == 0f) diskW = 3f;

        return new SensorSnapshot(
            CpuWatts: cpuW,
            GpuWatts: gpuW,
            DiskWatts: diskW,
            BasalWatts: _basalWatts,
            GpuIncludedInCpu: !_hasDiscreteGpu,
            CpuModelName: _cpuName,
            GpuModelName: _gpuName);
    }

    // ── Helpers de detección ──────────────────────────────────────────────────

    private float? FindCpuPackagePower(IHardware cpu)
    {
        // ─── 1. Sensor RAPL "Package" (más preciso: todo el die) ─────────────
        // Intel: cubre cores + iGPU + ring bus
        // AMD:   equivalente "Package" o "SVI2 TFN"
        foreach (var s in cpu.Sensors)
            if (s.SensorType == SensorType.Power &&
                s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) &&
                s.Value > 0)
                return s.Value;

        // ─── 2. Cualquier sensor de potencia con valor válido ─────────────────
        foreach (var s in cpu.Sensors)
            if (s.SensorType == SensorType.Power && s.Value > 0)
                return s.Value;

        // ─── 3. Fallback: estimar desde Load% × TDP ──────────────────────────
        // Para hardware donde LHM no puede leer RAPL (sin admin, CPU muy vieja)
        var load = cpu.Sensors.FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase));

        if (load?.Value is float pct)
        {
            float tdp = _config.CpuTdpWatts;
            // Modelo: idle ≈ 15% TDP, sube linealmente hasta 100% TDP en plena carga
            return tdp * (0.15f + (pct / 100f) * 0.85f);
        }

        return null;
    }

    /// <summary>
    /// Detecta si un drive es USB o removible para excluirlo del cálculo.
    /// Un disco USB no tiene consumo constante significativo desde el sistema.
    /// </summary>
    private static bool IsUsbOrRemovable(IHardware drive)
    {
        // El Identifier de LHM para discos USB suele contener "usb" en la ruta WMI
        string id = drive.Identifier.ToString().ToLowerInvariant();
        string name = drive.Name.ToLowerInvariant();

        return id.Contains("usb") ||
               name.Contains("usb") ||
               name.Contains("flash") ||
               name.Contains("card reader") ||
               name.Contains("pendrive") ||
               // Discos con letras de unidad "E:", "F:", etc. suelen ser externos
               // pero no podemos saberlo solo del nombre → usamos el identifier
               id.Contains("removable");
    }

    private static float ReadDriveWatts(IHardware drive)
    {
        // Intentar sensor real (NVMe vía SMART, algunos drives sí lo exponen)
        var powerSensor = drive.Sensors
            .FirstOrDefault(s => s.SensorType == SensorType.Power && s.Value > 0);
        if (powerSensor is not null) return powerSensor.Value!.Value;

        // Estimación por modelo/nombre
        return EstimateDriveWatts(drive.Name);
    }

    private static float EstimateDriveWatts(string name)
    {
        string n = name.ToUpperInvariant();

        // Patrones HDD rotacional → 8 W en operación
        if (n.Contains("ST") && (n.Contains("1000") || n.Contains("2000") || n.Contains("3000") || n.Contains("4000")) ||
            n.Contains("WD") && (n.Contains("BLUE") || n.Contains("RED") || n.Contains("BLACK") || n.Contains("GREEN")) ||
            n.Contains("TOSHIBA") || n.Contains("HITACHI") || n.Contains("HGST") ||
            n.Contains("7200") || n.Contains("5400") || n.Contains("RPM"))
            return 8f;

        // Todo lo demás (SSD, NVMe) → 3 W
        return 3f;
    }

    // ── Limpieza ──────────────────────────────────────────────────────────────

    public void Dispose() => _computer?.Close();

    // ── Visitor LHM ──────────────────────────────────────────────────────────

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer c) => c.Traverse(this);
        public void VisitHardware(IHardware hw)
        {
            hw.Update();
            foreach (var sub in hw.SubHardware) sub.Accept(this);
        }
        public void VisitSensor(ISensor s) { }
        public void VisitParameter(IParameter p) { }
    }
}
