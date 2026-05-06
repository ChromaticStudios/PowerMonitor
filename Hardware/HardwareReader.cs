using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Management;
using LibreHardwareMonitor.Hardware;
using PowerMonitor.Config;

namespace PowerMonitor.Hardware;

/// <summary>
/// Snapshot completo de una lectura. BasalWatts está en el snapshot, NO en el reader,
/// porque varía por lectura (modo Alta promedia varios valores de basal también).
/// </summary>
public readonly record struct SensorSnapshot(
    float? CpuWatts,
    float? GpuWatts,
    float DiskWatts,
    float BasalWatts,       // RAM + chipset + fans (calculado dinámicamente)
    float? CpuTempC,         // Temperatura package del CPU
    float? GpuTempC,         // Temperatura GPU
    bool GpuIncludedInCpu, // true = iGPU, no sumar GPU por separado
    string CpuModelName,
    string GpuModelName)
{
    /// <summary>
    /// Total real = componentes internos × factor PSU (si está configurado).
    /// El factor PSU se aplica fuera en el ViewModel para no circular.
    /// Aquí solo sumamos los componentes.
    /// </summary>
    public float TotalWatts =>
        (CpuWatts ?? 0f) + (GpuWatts ?? 0f) + DiskWatts + BasalWatts;
}

public sealed class HardwareReader : IDisposable
{
    private readonly MonitorConfig _config;
    private Computer? _computer;
    private readonly UpdateVisitor _visitor = new();
    private bool _hasDiscGpu = false;
    private string _cpuName = "CPU";
    private string _gpuName = "GPU";
    private float _lastBasal = 0f;

    // ⚡ Cache pesado: WMI (USB + hubs) para no recalcular en cada tick/lectura
    private DateTime _lastUsbCalc = DateTime.MinValue;
    private float _cachedUsbW = 0f;
    private const int USB_CACHE_SECONDS = 20;

    // ⚡ Cache temp CPU: si LHM devuelve null/0 intermitente, evitamos "saltos"
    private DateTime _lastCpuTempValidAt = DateTime.MinValue;
    private float _cachedCpuTempC = 0f;
    private const int CPU_TEMP_CACHE_SECONDS = 10;

    public bool HasDiscreteGpu => _hasDiscGpu;
    public string CpuModelName => _cpuName;
    public string GpuModelName => _gpuName;
    public float BasalWatts => _lastBasal;

    // ── Win32 ─────────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag; // 128 = desktop (sin batería)
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = false)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    [DllImport("kernel32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalKb);

    private bool IsLaptop()
    {
        GetSystemPowerStatus(out var s);
        return s.BatteryFlag != 128;
    }

    // ─────────────────────────────────────────────────────────────────────────

    public HardwareReader(MonitorConfig config)
    {
        _config = config;
        InitLhm();
    }

    private void InitLhm()
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsStorageEnabled = true,
            // Motherboard habilitado para leer DRAM power domain y chipset
            IsMotherboardEnabled = true,
            IsMemoryEnabled = false,
            IsNetworkEnabled = false,
            IsBatteryEnabled = false,
            IsPsuEnabled = false,
        };
        _computer.Open();
        _computer.Accept(_visitor); // warm-up

        foreach (var hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                case HardwareType.Cpu: _cpuName = hw.Name; break;
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd: _hasDiscGpu = true; _gpuName = hw.Name; break;
                case HardwareType.GpuIntel: if (!_hasDiscGpu) _gpuName = hw.Name; break;
            }
        }
    }

    // ── API pública ───────────────────────────────────────────────────────────

    /// <summary>
    /// Lectura rápida (1 muestra) para la UI. Llamar desde Task.Run().
    /// Si UltraSpecificPrecision está activo, promediar 3 muestras de CPU y temperatura.
    /// </summary>
    public SensorSnapshot ReadCurrentWatts()
    {
        if (!_config.UltraSpecificPrecision)
            return ReadSingleSample();

        // ⚡ Precisión Ultra Específica: 3 muestras de CPU en 100ms cada una
        var samples = new List<SensorSnapshot>(3);
        for (int i = 0; i < 3; i++)
        {
            samples.Add(ReadSingleSample());
            if (i < 2) Task.Delay(100).Wait(); // Pequeña pausa entre muestras
        }

        // Promediar los 3 snapshots
        float? cpuAvg = null, gpuAvg = null, cpuTempAvg = null, gpuTempAvg = null;
        float diskAvg = 0, basalAvg = 0;

        int cpuCount = 0, gpuCount = 0, cpuTempCount = 0, gpuTempCount = 0;

        foreach (var s in samples)
        {
            if (s.CpuWatts.HasValue) { cpuAvg = (cpuAvg ?? 0) + s.CpuWatts.Value; cpuCount++; }
            if (s.GpuWatts.HasValue) { gpuAvg = (gpuAvg ?? 0) + s.GpuWatts.Value; gpuCount++; }
            if (s.CpuTempC.HasValue) { cpuTempAvg = (cpuTempAvg ?? 0) + s.CpuTempC.Value; cpuTempCount++; }
            if (s.GpuTempC.HasValue) { gpuTempAvg = (gpuTempAvg ?? 0) + s.GpuTempC.Value; gpuTempCount++; }
            diskAvg += s.DiskWatts;
            basalAvg += s.BasalWatts;
        }

        return new SensorSnapshot(
            cpuCount > 0 ? (float)(cpuAvg.Value / cpuCount) : null,
            gpuCount > 0 ? (float)(gpuAvg.Value / gpuCount) : null,
            diskAvg / 3,
            basalAvg / 3,
            cpuTempCount > 0 ? (float)(cpuTempAvg.Value / cpuTempCount) : null,
            gpuTempCount > 0 ? (float)(gpuTempAvg.Value / gpuTempCount) : null,
            !_hasDiscGpu, _cpuName, _gpuName);
    }

    /// <summary>
    /// Lectura completa según modo de precisión. Para guardar en DB.
    /// UltraAlta: cada "muestra" es el promedio de 3 sub-lecturas comparadas.
    /// </summary>
    public async Task<SensorSnapshot> ReadAsync(CancellationToken ct = default) =>
        _config.Accuracy switch
        {
            AccuracyMode.Alta or AccuracyMode.MuyAlta => await ReadHighAccuracyAsync(ct),
            AccuracyMode.UltraAlta => await ReadUltraAccuracyAsync(ct),
            _ => ReadSingleSample()
        };

    // ── Modos de lectura ──────────────────────────────────────────────────────

    /// <summary>Alta/MuyAlta: N muestras con 1s de separación, promediadas.</summary>
    private async Task<SensorSnapshot> ReadHighAccuracyAsync(CancellationToken ct)
    {
        int n = _config.Accuracy == AccuracyMode.MuyAlta
            ? Math.Max(_config.HighAccuracySamples, 8)
            : _config.HighAccuracySamples;

        return await AverageSamplesAsync(n, 1000, ct);
    }

    /// <summary>
    /// UltraAlta: cada muestra es el promedio de 3 sub-lecturas con 200ms separación.
    /// Luego se toman N de esas muestras compuestas y se promedian.
    /// Más exacto, ~3x más lento que Alta.
    /// </summary>
    private async Task<SensorSnapshot> ReadUltraAccuracyAsync(CancellationToken ct)
    {
        int n = _config.HighAccuracySamples;

        double cpuS = 0, gpuS = 0, diskS = 0, basalS = 0;
        double cpuTempS = 0, gpuTempS = 0;
        int cpuN = 0, gpuN = 0, cpuTN = 0, gpuTN = 0;

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();

            // 3 sub-lecturas por muestra
            double subCpu = 0, subGpu = 0, subDisk = 0, subBasal = 0;
            int subCpuN = 0, subGpuN = 0;

            for (int j = 0; j < 3; j++)
            {
                if (j > 0) await Task.Delay(200, ct);
                var s = ReadSingleSample();
                if (s.CpuWatts.HasValue) { subCpu += s.CpuWatts.Value; subCpuN++; }
                if (s.GpuWatts.HasValue) { subGpu += s.GpuWatts.Value; subGpuN++; }
                subDisk += s.DiskWatts;
                subBasal += s.BasalWatts;
                if (s.CpuTempC.HasValue) { cpuTempS += s.CpuTempC.Value; cpuTN++; }
                if (s.GpuTempC.HasValue) { gpuTempS += s.GpuTempC.Value; gpuTN++; }
            }

            if (subCpuN > 0) { cpuS += subCpu / subCpuN; cpuN++; }
            if (subGpuN > 0) { gpuS += subGpu / subGpuN; gpuN++; }
            diskS += subDisk / 3;
            basalS += subBasal / 3;

            if (i < n - 1) await Task.Delay(1000, ct);
        }

        return new SensorSnapshot(
            cpuN > 0 ? (float)(cpuS / cpuN) : null,
            gpuN > 0 ? (float)(gpuS / gpuN) : null,
            (float)(diskS / n),
            (float)(basalS / n),
            cpuTN > 0 ? (float)(cpuTempS / cpuTN) : null,
            gpuTN > 0 ? (float)(gpuTempS / gpuTN) : null,
            !_hasDiscGpu, _cpuName, _gpuName);
    }

    private async Task<SensorSnapshot> AverageSamplesAsync(int n, int delayMs, CancellationToken ct)
    {
        double cpuS = 0, gpuS = 0, diskS = 0, basalS = 0, cpuTS = 0, gpuTS = 0;
        int cpuN = 0, gpuN = 0, cpuTN = 0, gpuTN = 0;

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            var s = ReadSingleSample();
            if (s.CpuWatts.HasValue) { cpuS += s.CpuWatts.Value; cpuN++; }
            if (s.GpuWatts.HasValue) { gpuS += s.GpuWatts.Value; gpuN++; }
            if (s.CpuTempC.HasValue) { cpuTS += s.CpuTempC.Value; cpuTN++; }
            if (s.GpuTempC.HasValue) { gpuTS += s.GpuTempC.Value; gpuTN++; }
            diskS += s.DiskWatts;
            basalS += s.BasalWatts;
            if (i < n - 1) await Task.Delay(delayMs, ct);
        }

        return new SensorSnapshot(
            cpuN > 0 ? (float)(cpuS / cpuN) : null,
            gpuN > 0 ? (float)(gpuS / gpuN) : null,
            (float)(diskS / n),
            (float)(basalS / n),
            cpuTN > 0 ? (float)(cpuTS / cpuTN) : null,
            gpuTN > 0 ? (float)(gpuTS / gpuTN) : null,
            !_hasDiscGpu, _cpuName, _gpuName);
    }

    // ── Lectura única ─────────────────────────────────────────────────────────

    private SensorSnapshot ReadSingleSample()
    {
        if (_computer is null)
            return new SensorSnapshot(null, null, 3f, 16f, null, null, !_hasDiscGpu, _cpuName, _gpuName);

        // SENSOR BATCHING: un solo Accept() actualiza todos los subsistemas habilitados
        _computer.Accept(_visitor);

        float? cpuW = null;
        float? gpuW = null;
        float? cpuTemp = null;
        float? gpuTemp = null;
        float diskW = 0f;
        float dramW = 0f;
        float chipsetW = 0f;
        bool foundDram = false;
        bool foundChipset = false;

        foreach (var hw in _computer.Hardware)
        {
            switch (hw.HardwareType)
            {
                // ── CPU ──────────────────────────────────────────────────────
                case HardwareType.Cpu:
                    cpuW = FindCpuPackagePower(hw);

                    var tempCandidate = FindCpuPackageTemp(hw);

                    // Si LHM falla intermitentemente (null), reutilizar último valor válido reciente
                    bool cacheValid = (DateTime.UtcNow - _lastCpuTempValidAt).TotalSeconds <= CPU_TEMP_CACHE_SECONDS;
                    
                    // ⚡ FIX Bug 1 & 2: Lógica de caché de temperatura CPU más robusta
                    // Si el valor es nulo o está fuera de un rango razonable (0-140°C), intentar usar el caché.
                    if (!tempCandidate.HasValue || tempCandidate.Value <= 5f || tempCandidate.Value >= 140f) // Bug 2: umbral 5f
                    {
                        // Valor ausente o fuera de rango → usar caché si disponible
                        if (cacheValid && _cachedCpuTempC > 5f) // Bug 2: umbral 5f para caché
                            cpuTemp = _cachedCpuTempC;
                        else
                            cpuTemp = null; // fuera de rango y sin caché → N/D honesto
                    }
                    else
                    {
                        // Valor válido → actualizar caché
                        cpuTemp = tempCandidate.Value;
                        _cachedCpuTempC = cpuTemp.Value;
                        _lastCpuTempValidAt = DateTime.UtcNow;
                    }

                    // RAPL Memory/DRAM domain (Intel Haswell+, AMD Zen2+)
                    foreach (var s in hw.Sensors)
                    {
                        if (s.SensorType == SensorType.Power && s.Value > 0 &&
                            (s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
                             s.Name.Contains("DRAM", StringComparison.OrdinalIgnoreCase)))
                        {
                            dramW += s.Value ?? 0f;
                            foundDram = true;
                        }
                    }
                    break;

                // ── GPU discreta (NVIDIA/AMD) ─────────────────────────────────
                case HardwareType.GpuNvidia:
                case HardwareType.GpuAmd:
                    gpuW ??= FindGpuPower(hw);
                    gpuTemp ??= FindGpuTemp(hw);
                    break;

                // ── GPU integrada Intel → NO sumar (RAPL Package ya la incluye)
                case HardwareType.GpuIntel:
                    break;

                // ── Almacenamiento ───────────────────────────────────────────
                case HardwareType.Storage:
                    if (!IsUsbOrRemovable(hw))
                        diskW += ReadDriveWatts(hw);
                    break;

                // ── Motherboard/SuperIO → chipset y potencia de sistema ──────
                case HardwareType.Motherboard:
                    foreach (var sub in hw.SubHardware)
                    {
                        foreach (var s in sub.Sensors)
                        {
                            if (s.SensorType == SensorType.Power && s.Value > 0 &&
                                (s.Name.Contains("System", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("Chipset", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("PCH", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("Board", StringComparison.OrdinalIgnoreCase)))
                            {
                                chipsetW += s.Value ?? 0f;
                                foundChipset = true;
                            }
                        }
                    }
                    break;
            }
        }

        if (diskW <= 0f) diskW = 3f;

        float basal = _config.BasalWattsOverride
            ?? CalculateBasal(dramW, foundDram, chipsetW, foundChipset);

        // Guardar el último basal calculado para exponerlo vía propiedad
        _lastBasal = basal;

        return new SensorSnapshot(cpuW, gpuW, diskW, basal, cpuTemp, gpuTemp,
                                  !_hasDiscGpu, _cpuName, _gpuName);
    }

    // ── Basal inteligente ─────────────────────────────────────────────────────

    /// <summary>
    /// Calcula el consumo de extras (RAM + chipset + fans + USB + misceláneos) desde sensores.
    /// Cuando hay sensores reales disponibles los usa; en caso contrario estima por hardware.
    /// ⚡ MEJORADO: Incluye cálculo dinámico de USB y fans.
    /// </summary>
    private float CalculateBasal(float dramW, bool foundDram, float chipsetW, bool foundChipset)
    {
        float basal = 0f;

        // ── DRAM ─────────────────────────────────────────────────────────────
        if (foundDram && dramW > 0)
        {
            basal += dramW;
        }
        else
        {
            GetPhysicallyInstalledSystemMemory(out ulong ramKb);
            long ramGb = (long)(ramKb / 1_048_576);
            basal += ramGb switch
            {
                <= 4 => 2.5f,
                <= 8 => 3.5f,
                <= 16 => 5.5f,
                <= 32 => 8.0f,
                <= 64 => 12f,
                _ => 16f,
            };
        }

        // ── Chipset / PCH ─────────────────────────────────────────────────────
        if (foundChipset && chipsetW > 0)
        {
            basal += chipsetW;
        }
        else
        {
            bool laptop = IsLaptop();
            basal += laptop ? 3f : 6f;
        }

        // ── Fans (desde sensores RPM) ──────────────────────────────────────────
        // ⚡ NUEVO: Calcular potencia de fans basado en RPM si existen sensores
        basal += CalculateFanPower();

        // ── USB conectados ─────────────────────────────────────────────────────
        // ⚡ NUEVO: Detectar dispositivos USB e incluir consumo
        basal += CalculateUsbPower();

        // ── Periféricos misc (NIC, audio, I/O) ──────────────────────────────────
        basal += IsLaptop() ? 0.5f : 2f;

        return basal;
    }

    /// <summary>
    /// Calcula potencia consumida por ventiladores y sistemas de refrigeración desde sensores RPM.
    /// ⚡ MEJORADO: Incluye liquid cooling y AIO pumps.
    /// </summary>
    private float CalculateFanPower()
    {
        float totalFanW = 0f;
        if (_computer is null) return totalFanW;

        try
        {
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType != HardwareType.Cpu && hw.HardwareType != HardwareType.Motherboard)
                    continue;

                foreach (var s in hw.Sensors)
                {
                    if (s.SensorType == SensorType.Fan && s.Value > 500) // Mínimo 500 RPM
                    {
                        // Base: 0.05W per 1000 RPM
                        float fanWatts = s.Value.Value * 0.00005f;

                        // Detectar AIOs o liquid cooling por nombre del sensor
                        if (s.Name.Contains("Pump", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("Liquid", StringComparison.OrdinalIgnoreCase) ||
                            s.Name.Contains("AIO", StringComparison.OrdinalIgnoreCase))
                        {
                            fanWatts += 3f; // Pumps consumen 3-10W adicionales
                        }

                        totalFanW += Math.Min(fanWatts, 15f); // Cap a 15W por ventilador
                    }
                }
            }
        }
        catch { } // Ignorar errores de sensor

        return Math.Min(totalFanW, 35f); // Cap a 35W total (case: many fans + AIO)
    }

    /// <summary>
    /// Calcula potencia consumida por dispositivos USB conectados.
    /// ⚡ MEJORADO: Detecta dispositivos USB3 vs USB2 y aplica factores diferentes.
    /// </summary>
    private float CalculateUsbPower()
    {
        // cache: evita WMI en cada tick/lectura (reduce CPU/RAM/allocs)
        var now = DateTime.UtcNow;
        if ((now - _lastUsbCalc).TotalSeconds < USB_CACHE_SECONDS)
            return _cachedUsbW;

        try
        {
            var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT Description, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%'");

            int usb2Devices = 0;
            int usb3Devices = 0;

            foreach (var device in searcher.Get())
            {
                string description = device["Description"]?.ToString() ?? "";
                string pnpDeviceId = device["PNPDeviceID"]?.ToString() ?? "";

                // Detectar USB3 vs USB2
                if (pnpDeviceId.Contains("VID_", StringComparison.OrdinalIgnoreCase))
                {
                    if (description.Contains("5.0", StringComparison.OrdinalIgnoreCase) ||
                        description.Contains("USB 3", StringComparison.OrdinalIgnoreCase) ||
                        pnpDeviceId.Contains("USB3", StringComparison.OrdinalIgnoreCase))
                        usb3Devices++;
                    else
                        usb2Devices++;
                }
            }

            // USB2: 0.1W por dispositivo (100mA @ 5V)
            // USB3: 0.9W por dispositivo (max 900mA @ 5V)
            // Hub: +0.5W adicional
            float usbW = (usb2Devices * 0.1f) + (usb3Devices * 0.9f);

            // Agregar consumo de hubs
            int hubs = new System.Management.ManagementObjectSearcher(
                "Select * From Win32_USBHub").Get().Count;
            usbW += Math.Min(hubs * 0.5f, 2f); // Max 2W en hubs

            _cachedUsbW = Math.Min(usbW, 8f); // Max 8W total USB
            _lastUsbCalc = now;
            return _cachedUsbW;
        }
        catch (ManagementException mEx)
        {
            System.Diagnostics.Debug.WriteLine($"[WMI Error] {mEx.Message}");
            _cachedUsbW = 0f;
            _lastUsbCalc = now;
            return 0f;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[USB Calc Error] {ex.Message}");
            _cachedUsbW = 0f;
            _lastUsbCalc = now;
            return 0f; // Si falla WMI, ignorar
        }
    }

    // ── Helpers de sensores ───────────────────────────────────────────────────

    private float? FindCpuPackagePower(IHardware cpu)
    {
        // 1. Sensor "Package" o "Total" (RAPL)
        string[] targets = { "Package", "Total", "CPU Core", "TDP", "Processor", "Power" };
        foreach (var s in cpu.Sensors)
        {
            if (s.SensorType == SensorType.Power && s.Value > 0)
            {
                if (targets.Any(t => s.Name.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    System.Diagnostics.Debug.WriteLine($"[CPU Power] Detectado: {s.Name} = {s.Value}W");
                    return s.Value;
                }
            }
        }

        // 2. Fallback: Suma de Cores
        float coreSum = 0;
        bool foundCore = false;
        foreach (var s in cpu.Sensors)
        {
            if (s.SensorType == SensorType.Power && 
                (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || 
                 s.Name.Contains("IA", StringComparison.OrdinalIgnoreCase)))
            {
                coreSum += s.Value ?? 0f;
                foundCore = true;
            }
        }
        if (foundCore && coreSum > 0) return coreSum;

        // 3. Fallback Motherboard (SuperIO)
        var mbPower = _computer?.Hardware
            .FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard)?
            .Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.Contains("CPU"));
        if (mbPower?.Value > 0) return mbPower.Value;

        // 4. Fallback: estimar por Load% × TDP configurado
        var load = cpu.Sensors.FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) || 
                  s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
                  s.Name.Contains("CPU Max", StringComparison.OrdinalIgnoreCase)));

        if (load?.Value is float pct)
            return _config.CpuTdpWatts * (0.15f + (pct / 100f) * 0.85f);

        return null;
    }

    private static float? FindCpuPackageTemp(IHardware cpu)
    {
        // ⚡ MEJORADO: Búsqueda más exhaustiva para encontrar temperatura real del CPU

        // 1. Sensor "Package" explícito (más confiable)
        foreach (var s in cpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
                s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) && 
                s.Value > 0 && s.Value < 150) // Validar rango razonable
                return s.Value;

        // 2. Core #0 (núcleo principal)
        foreach (var s in cpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
                s.Name.Contains("Core #0", StringComparison.OrdinalIgnoreCase) && 
                s.Value > 0 && s.Value < 150)
                return s.Value;

        // 3. Promedio de todos los cores
        var coreTemps = cpu.Sensors
            .Where(s => s.SensorType == SensorType.Temperature &&
                        s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
                        s.Value > 0 && s.Value < 150)
            .ToList();
        if (coreTemps.Count > 0)
            return (float)coreTemps.Average(s => s.Value);

        // 4. Fallback: cualquier temperatura válida
        foreach (var s in cpu.Sensors)
            if (s.SensorType == SensorType.Temperature && s.Value > 0 && s.Value < 150)
                return s.Value;

        return null;
    }

    private static float? FindGpuPower(IHardware gpu)
    {
        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Power &&
               (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase)) && s.Value > 0)
                return s.Value;

        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Power && s.Value > 0)
                return s.Value;

        return null;
    }

    private static float? FindGpuTemp(IHardware gpu)
    {
        // 1. Sensor "GPU" explícito
        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
                s.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) && 
                s.Value > 0 && s.Value < 150)
                return s.Value;

        // 2. Sensor "Core" o "Memory" (NVIDIA/AMD)
        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
                (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                 s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)) &&
                s.Value > 0 && s.Value < 150)
                return s.Value;

        // 3. Cualquier temperatura válida
        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Temperature && s.Value > 0 && s.Value < 150)
                return s.Value;

        return null;
    }

    private static bool IsUsbOrRemovable(IHardware drive)
    {
        string id = drive.Identifier.ToString().ToLowerInvariant();
        string name = drive.Name.ToLowerInvariant();
        return id.Contains("usb") || name.Contains("usb") ||
               name.Contains("flash") || name.Contains("card reader") ||
               id.Contains("removable");
    }

    private static float ReadDriveWatts(IHardware drive)
    {
        var ps = drive.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Value > 0);
        if (ps is not null) return ps.Value ?? 0f;

        // Sensor de actividad de disco: si está activo, consume más
        var activity = drive.Sensors.FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 s.Name.Contains("Activity", StringComparison.OrdinalIgnoreCase));

        string n = drive.Name.ToUpperInvariant();
        bool isHdd = n.Contains("ST") || n.Contains("WD") || n.Contains("TOSHIBA") ||
                        n.Contains("7200") || n.Contains("5400") || n.Contains("HDD") || n.Contains("HITACHI");
        bool isNvme = n.Contains("NVME") || n.Contains("M.2") || n.Contains("BC90") ||
                        n.Contains("SK HYNIX") || n.Contains("SAMSUNG") || n.Contains("KIOXIA");

        if (activity?.Value is float act)
        {
            float r = Math.Clamp(act / 100f, 0f, 1f);
            if (isHdd) return 1.5f + r * 6.5f;   // 1.5W idle → 8W activo
            if (isNvme) return 0.5f + r * 5.5f;   // 0.5W idle → 6W activo
            return 0.4f + r * 2.1f;                  // SATA SSD
        }

        if (isHdd) return 6.5f;
        if (isNvme) return 3f;
        return 2f;
    }

    // ── Self-monitoring ───────────────────────────────────────────────────────

    private TimeSpan _prevProcCpu = TimeSpan.Zero;
    private DateTime _prevProcTime = DateTime.UtcNow;

    public (float CpuPercent, float RamMb) GetSelfUsage()
    {
        try
        {
            var proc = Process.GetCurrentProcess();
            var now = DateTime.UtcNow;
            var cpu = proc.TotalProcessorTime;
            double elapsed = (now - _prevProcTime).TotalSeconds;

            float cpuPct = 0f;
            if (elapsed > 0.1 && _prevProcCpu > TimeSpan.Zero)
                cpuPct = (float)((cpu - _prevProcCpu).TotalSeconds
                         / (elapsed * Environment.ProcessorCount) * 100);

            _prevProcCpu = cpu;
            _prevProcTime = now;

            return (Math.Min(cpuPct, 100f), proc.WorkingSet64 / 1_048_576f);
        }
        catch { return (0f, 0f); }
    }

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
