using System.Diagnostics;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using PowerMonitor.Config;

namespace PowerMonitor.Hardware;

public readonly record struct BasalBreakdown(
    float DramWatts,
    float MotherboardWatts,
    float FansWatts,
    float UsbWatts,
    float MiscWatts,
    float MonitorWatts = 0f)
{
    public float Total => DramWatts + MotherboardWatts + FansWatts + UsbWatts + MiscWatts + MonitorWatts;
}

public readonly record struct SensorSnapshot(
    float? CpuWatts,
    float? GpuWatts,
    float DiskWatts,
    float BasalWatts,
    BasalBreakdown BasalDetail,
    float? CpuTempC,
    float? GpuTempC,
    bool GpuIncludedInCpu,
    string CpuModelName,
    string GpuModelName)
{
    public float TotalWatts =>
        (CpuWatts ?? 0f) + (GpuWatts ?? 0f) + DiskWatts + BasalWatts;
}

public sealed class HardwareReader : IDisposable
{
    private readonly MonitorConfig _config;
    private readonly object _hwLock = new();
    private Computer? _computer;
    private readonly UpdateVisitor _visitor = new();
    private DateTime _lastSnapAt = DateTime.MinValue;
    private SensorSnapshot? _cachedSnap;
    private bool _hasDiscGpu = false;
    private string _cpuName = "CPU";
    private string _gpuName = "GPU";
    private float _lastBasal = 0f;
    private BasalBreakdown _lastBreakdown = new(3.5f, 5.0f, 2.5f, 2.0f, 1.5f, 0f);

    // Caches de configuración de plataforma
    private readonly bool _isLaptop;
    private readonly float _installedRamGb;

    // Cache USB (lectura veloz vía Registry sin WMI)
    private DateTime _lastUsbCalc = DateTime.MinValue;
    private float _cachedUsbW = 0f;
    private const int USB_CACHE_SECONDS = 60;

    // Cache temp CPU: evita "saltos" si LHM devuelve null intermitente
    private DateTime _lastCpuTempValidAt = DateTime.MinValue;
    private float _cachedCpuTempC = 0f;
    private const int CPU_TEMP_CACHE_SECONDS = 10;

    public bool HasDiscreteGpu => _hasDiscGpu;
    public string CpuModelName => _cpuName;
    public string GpuModelName => _gpuName;
    public float BasalWatts => _lastBasal;
    public BasalBreakdown BasalDetail => _lastBreakdown;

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

    private static bool DetectLaptop()
    {
        GetSystemPowerStatus(out var s);
        return s.BatteryFlag != 128;
    }

    // ─────────────────────────────────────────────────────────────────────────

    public HardwareReader(MonitorConfig config)
    {
        _config = config;
        _isLaptop = DetectLaptop();

        if (GetPhysicallyInstalledSystemMemory(out ulong ramKb) && ramKb > 0)
            _installedRamGb = (float)(ramKb / 1_048_576.0);
        else
            _installedRamGb = 16f;

        InitLhm();
    }

    private DateTime _lastInitAttempt = DateTime.MinValue;

    private bool NeedsHardwareReinit()
    {
        if (_computer is null) return true;
        try
        {
            if (_computer.Hardware.Count == 0) return true;
            bool hasCpu = false;
            foreach (var hw in _computer.Hardware)
            {
                if (hw.HardwareType == HardwareType.Cpu) { hasCpu = true; break; }
            }
            return !hasCpu;
        }
        catch { return true; }
    }

    public void EnsureHardwareInitialized()
    {
        lock (_hwLock)
        {
            EnsureHardwareInitializedLocked();
        }
    }

    private void EnsureHardwareInitializedLocked()
    {
        if (!NeedsHardwareReinit()) return;

        // Debounce de 3 segundos entre reintentos para no saturar si los drivers del sistema aún están cargando
        if ((DateTime.UtcNow - _lastInitAttempt).TotalSeconds < 3) return;
        _lastInitAttempt = DateTime.UtcNow;

        try
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
            InitLhm();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[HardwareReader] Reintento de InitLhm: {ex.Message}");
        }
    }

    private void InitLhm()
    {
        try
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsStorageEnabled = true,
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
                    case HardwareType.Cpu:
                        _cpuName = hw.Name;
                        break;
                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                        _hasDiscGpu = true;
                        _gpuName = hw.Name;
                        break;
                    case HardwareType.GpuIntel:
                        if (!_hasDiscGpu) _gpuName = hw.Name;
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[HardwareReader] InitLhm error: {ex.Message}");
        }
    }

    // ── API pública ───────────────────────────────────────────────────────────

    public SensorSnapshot ReadCurrentWatts()
    {
        // Lectura rápida de paso único para el loop de 1s de la UI (fluidez 1Hz garantizada sin caídas de frame ni lag)
        return ReadSingleSample();
    }

    public async Task<SensorSnapshot> ReadAsync(CancellationToken ct = default) =>
        _config.Accuracy switch
        {
            AccuracyMode.Alta or AccuracyMode.MuyAlta => await ReadHighAccuracyAsync(ct),
            AccuracyMode.UltraAlta => await ReadUltraAccuracyAsync(ct),
            _ => ReadSingleSample()
        };

    // ── Modos de lectura ──────────────────────────────────────────────────────

    private async Task<SensorSnapshot> ReadHighAccuracyAsync(CancellationToken ct)
    {
        int n = _config.Accuracy == AccuracyMode.MuyAlta
            ? Math.Max(_config.HighAccuracySamples, 8)
            : _config.HighAccuracySamples;
        return await AverageSamplesAsync(n, 1000, ct);
    }

    private async Task<SensorSnapshot> ReadUltraAccuracyAsync(CancellationToken ct)
    {
        int n = _config.HighAccuracySamples;
        double cpuS = 0, gpuS = 0, diskS = 0, basalS = 0, cpuTS = 0, gpuTS = 0;
        int cpuN = 0, gpuN = 0, cpuTN = 0, gpuTN = 0;
        BasalBreakdown lastBreakdown = _lastBreakdown;

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            double subCpu = 0, subGpu = 0, subDisk = 0, subBasal = 0;
            int subCpuN = 0, subGpuN = 0;

            for (int j = 0; j < 3; j++)
            {
                if (j > 0) await Task.Delay(200, ct);
                var s = ReadSingleSample();
                lastBreakdown = s.BasalDetail;
                if (s.CpuWatts.HasValue) { subCpu += s.CpuWatts.Value; subCpuN++; }
                if (s.GpuWatts.HasValue) { subGpu += s.GpuWatts.Value; subGpuN++; }
                subDisk += s.DiskWatts;
                subBasal += s.BasalWatts;
                if (s.CpuTempC.HasValue) { cpuTS += s.CpuTempC.Value; cpuTN++; }
                if (s.GpuTempC.HasValue) { gpuTS += s.GpuTempC.Value; gpuTN++; }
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
            lastBreakdown,
            cpuTN > 0 ? (float)(cpuTS / cpuTN) : null,
            gpuTN > 0 ? (float)(gpuTS / gpuTN) : null,
            !_hasDiscGpu, _cpuName, _gpuName);
    }

    private async Task<SensorSnapshot> AverageSamplesAsync(int n, int delayMs, CancellationToken ct)
    {
        double cpuS = 0, gpuS = 0, diskS = 0, basalS = 0, cpuTS = 0, gpuTS = 0;
        int cpuN = 0, gpuN = 0, cpuTN = 0, gpuTN = 0;
        BasalBreakdown lastBreakdown = _lastBreakdown;

        for (int i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            var s = ReadSingleSample();
            lastBreakdown = s.BasalDetail;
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
            lastBreakdown,
            cpuTN > 0 ? (float)(cpuTS / cpuTN) : null,
            gpuTN > 0 ? (float)(gpuTS / gpuTN) : null,
            !_hasDiscGpu, _cpuName, _gpuName);
    }

    // ── Lectura única ─────────────────────────────────────────────────────────

    private SensorSnapshot ReadSingleSample()
    {
        lock (_hwLock)
        {
            // Reutilizar snapshot muy reciente (< 350ms) para evitar contención si UI y API consultan a la vez
            if (_cachedSnap.HasValue && (DateTime.UtcNow - _lastSnapAt).TotalMilliseconds < 350)
                return _cachedSnap.Value;

            EnsureHardwareInitializedLocked();

            if (_computer is null)
                return new SensorSnapshot(null, null, 3f, 16f, _lastBreakdown, null, null, !_hasDiscGpu, _cpuName, _gpuName);

            try
            {
                _computer.Accept(_visitor); // un solo Accept batchea todo
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[HardwareReader] Error en Accept: {ex.Message}");
                try { _computer?.Close(); } catch { }
                _computer = null;
                return new SensorSnapshot(null, null, 3f, 16f, _lastBreakdown, null, null, !_hasDiscGpu, _cpuName, _gpuName);
            }

            float? cpuW = null, gpuW = null, cpuTemp = null, gpuTemp = null;
            float diskW = 0f, dramW = 0f, chipsetW = 0f;
            bool foundDram = false, foundChipset = false;

            foreach (var hw in _computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu:
                        if (_cpuName == "CPU") _cpuName = hw.Name;
                        cpuW = FindCpuPackagePower(hw);

                        var tempCandidate = FindCpuPackageTemp(hw);
                        bool cacheValid = (DateTime.UtcNow - _lastCpuTempValidAt).TotalSeconds <= CPU_TEMP_CACHE_SECONDS;

                        if (!tempCandidate.HasValue || tempCandidate.Value <= 5f || tempCandidate.Value >= 140f)
                        {
                            cpuTemp = (cacheValid && _cachedCpuTempC > 5f) ? _cachedCpuTempC : null;
                        }
                        else
                        {
                            cpuTemp = tempCandidate.Value;
                            _cachedCpuTempC = cpuTemp.Value;
                            _lastCpuTempValidAt = DateTime.UtcNow;
                        }

                        foreach (var s in GetAllSensors(hw))
                        {
                            if (s.SensorType == SensorType.Power && s.Value.HasValue && s.Value.Value > 0 &&
                                (s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("DRAM", StringComparison.OrdinalIgnoreCase)))
                            {
                                dramW += s.Value.Value;
                                foundDram = true;
                            }
                        }
                        break;

                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                        gpuW ??= FindGpuPower(hw);
                        gpuTemp ??= FindGpuTemp(hw);
                        break;

                    case HardwareType.GpuIntel:
                        // RAPL Package ya la incluye → no sumar
                        break;

                    case HardwareType.Storage:
                        if (!IsUsbOrRemovable(hw))
                            diskW += ReadDriveWatts(hw);
                        break;

                    case HardwareType.Motherboard:
                        foreach (var s in GetAllSensors(hw))
                        {
                            if (s.SensorType == SensorType.Power && s.Value.HasValue && s.Value.Value > 0 &&
                                (s.Name.Contains("System", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("Chipset", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("PCH", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("Board", StringComparison.OrdinalIgnoreCase)))
                            {
                                chipsetW += s.Value.Value;
                                foundChipset = true;
                            }
                        }
                        break;
                }
            }

            // Si la CPU no devolvió temperatura por RAPL/MSR, buscar en sensores de placa madre (SuperIO)
            if (!cpuTemp.HasValue && _computer != null)
            {
                var mb = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard);
                if (mb != null)
                {
                    var mbSensors = GetAllSensors(mb).Where(s =>
                        s.SensorType == SensorType.Temperature &&
                        s.Value.HasValue && s.Value.Value > 15f && s.Value.Value < 115f);

                    var mbCpuTemp = mbSensors.FirstOrDefault(s =>
                        s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
                        s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                        s.Name.Contains("Socket", StringComparison.OrdinalIgnoreCase));

                    if (mbCpuTemp?.Value is float val)
                    {
                        cpuTemp = val;
                        _cachedCpuTempC = val;
                        _lastCpuTempValidAt = DateTime.UtcNow;
                    }
                }
            }

            if (diskW <= 0f) diskW = 3f;

            // Si el monitor se apaga (EcoScreen o inactividad), su consumo se reduce a ~0.5W (standby)
            float monitorWatts = 0f;
            if (_config.MonitorPowerEstimationEnabled)
            {
                monitorWatts = PowerMonitor.Services.DisplayRefreshService.IsScreenOff ? 0.5f : Math.Max(0f, _config.MonitorWatts);
            }

            var breakdown = CalculateBasalBreakdown(dramW, foundDram, chipsetW, foundChipset, cpuTemp, cpuW, monitorWatts);
            float basal = _config.BasalWattsOverride.HasValue
                ? (_config.BasalWattsOverride.Value + monitorWatts)
                : breakdown.Total;

            _lastBasal = basal;
            _lastBreakdown = breakdown;

            var snap = new SensorSnapshot(cpuW, gpuW, diskW, basal, breakdown, cpuTemp, gpuTemp,
                                          !_hasDiscGpu, _cpuName, _gpuName);
            _cachedSnap = snap;
            _lastSnapAt = DateTime.UtcNow;
            return snap;
        }
    }

    // ── Basal y Desglose Detallado ─────────────────────────────────────────────

    private BasalBreakdown CalculateBasalBreakdown(
        float dramSensorW, bool foundDram,
        float chipsetSensorW, bool foundChipset,
        float? cpuTemp, float? cpuWatts,
        float monitorWatts)
    {
        float dram = CalculateDramPower(dramSensorW, foundDram, cpuWatts);
        float mb = CalculateMotherboardPower(chipsetSensorW, foundChipset);
        var (fans, pump) = CalculateCoolingPower(cpuTemp);
        float cooling = fans + pump;
        float usb = CalculateUsbPower();
        float misc = _isLaptop ? 0.8f : 2.0f; // NIC, audio codec, VRM baseline

        return new BasalBreakdown(dram, mb, cooling, usb, misc, monitorWatts);
    }

    private float CalculateDramPower(float dramSensorW, bool foundDram, float? cpuWatts)
    {
        if (foundDram && dramSensorW > 0.5f)
            return dramSensorW;

        // Estimación física por capacidad de RAM instalada (DDR4/DDR5)
        float baseDram = _installedRamGb switch
        {
            <= 8f => 2.2f,
            <= 16f => 3.8f,
            <= 32f => 6.0f,
            <= 64f => 9.5f,
            _ => 14.0f
        };

        // Escala con actividad de bus de memoria cuando el CPU está bajo carga
        if (cpuWatts.HasValue && cpuWatts.Value > 30f)
        {
            float loadScale = Math.Clamp((cpuWatts.Value - 30f) / 100f, 0f, 1f);
            baseDram += loadScale * (_installedRamGb <= 16f ? 2.5f : 4.5f);
        }

        return _isLaptop ? baseDram * 0.7f : baseDram;
    }

    private float CalculateMotherboardPower(float chipsetSensorW, bool foundChipset)
    {
        if (foundChipset && chipsetSensorW > 0.5f)
            return chipsetSensorW;

        return _isLaptop ? 2.5f : 6.0f;
    }

    private (float FansWatts, float PumpWatts) CalculateCoolingPower(float? cpuTemp)
    {
        float fanW = 0f;
        float pumpW = 0f;
        int fanCount = 0;

        if (_computer is not null)
        {
            try
            {
                foreach (var hw in _computer.Hardware)
                {
                    if (hw.HardwareType != HardwareType.Cpu &&
                        hw.HardwareType != HardwareType.Motherboard) continue;

                    foreach (var s in GetAllSensors(hw))
                    {
                        if (s.SensorType == SensorType.Fan && s.Value.HasValue && s.Value.Value > 100)
                        {
                            float rpm = s.Value.Value;
                            bool isPump = s.Name.Contains("Pump", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Contains("Liquid", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Contains("AIO", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Contains("Water", StringComparison.OrdinalIgnoreCase);

                            if (isPump)
                            {
                                // Bombas AIO típicas consumen entre 3.0W (idle) y 7.0W (full)
                                pumpW += Math.Clamp(2.8f + (rpm / 3500f) * 3.2f, 3.0f, 7.5f);
                            }
                            else
                            {
                                fanCount++;
                                // Física cuadrática aerodinámica y electromagnética:
                                // A bajas RPM (<= 600 RPM): ~0.35W por fan (silencioso/idle)
                                // A medias RPM (1000 RPM): ~1.0W por fan
                                // A altas RPM (1800+ RPM): ~2.6W - 3.8W por fan
                                float singleFanW = 0.20f + MathF.Pow(rpm / 1000f, 1.8f) * 0.75f;
                                fanW += Math.Clamp(singleFanW, 0.25f, 4.2f);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // Si no se detectaron sensores de ventilador RPM (típico en notebooks o ventiladores conectados a fuente/Molex)
        if (fanCount == 0 && pumpW == 0f)
        {
            // Respetar baja carga y temperatura del CPU:
            // Si la temperatura es baja (<= 35°C), ventiladores giran al mínimo o se detienen (Zero RPM mode)
            if (_isLaptop)
            {
                // Notebook: idle ~0.25W (ventiladores casi apagados); a 80°C ~2.5W
                float tempFactor = cpuTemp.HasValue
                    ? MathF.Pow(Math.Clamp((cpuTemp.Value - 35f) / 45f, 0f, 1f), 1.6f)
                    : 0.12f;
                fanW = 0.25f + tempFactor * 2.25f;
            }
            else
            {
                // Desktop: idle ~0.70W (2-3 ventiladores a 500 RPM whisper-quiet); a 80°C ~4.8W
                float tempFactor = cpuTemp.HasValue
                    ? MathF.Pow(Math.Clamp((cpuTemp.Value - 35f) / 45f, 0f, 1f), 1.6f)
                    : 0.15f;
                fanW = 0.70f + tempFactor * 4.10f;
            }
        }

        return (fanW, pumpW);
    }

    /// <summary>
    /// Enumeración veloz y liviana de periféricos USB activos vía Windows Registry.
    /// Consume ~0 ms y 0 KB de RAM, evitando completamente consultas pesadas de WMI.
    /// </summary>
    private float CalculateUsbPower()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastUsbCalc).TotalSeconds < USB_CACHE_SECONDS && _cachedUsbW > 0)
            return _cachedUsbW;

        try
        {
            int hidDevices = 0;
            int storageDevices = 0;
            int otherUsb = 0;

            using var usbKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            if (usbKey != null)
            {
                foreach (var subKeyName in usbKey.GetSubKeyNames())
                {
                    if (subKeyName.StartsWith("ROOT_HUB", StringComparison.OrdinalIgnoreCase)) continue;

                    using var devKey = usbKey.OpenSubKey(subKeyName);
                    if (devKey == null) continue;

                    foreach (var instName in devKey.GetSubKeyNames())
                    {
                        using var instKey = devKey.OpenSubKey(instName);
                        if (instKey == null) continue;

                        // ConfigFlags == 0 indica dispositivo activo y conectado actualmente
                        var configFlags = instKey.GetValue("ConfigFlags");
                        if (configFlags is int flags && flags == 0)
                        {
                            string desc = (instKey.GetValue("DeviceDesc") as string) ?? "";
                            string service = (instKey.GetValue("Service") as string) ?? "";

                            if (service.Contains("HidUsb", StringComparison.OrdinalIgnoreCase) ||
                                desc.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
                                desc.Contains("Mouse", StringComparison.OrdinalIgnoreCase))
                            {
                                hidDevices++;
                            }
                            else if (service.Contains("USBSTOR", StringComparison.OrdinalIgnoreCase) ||
                                     desc.Contains("Storage", StringComparison.OrdinalIgnoreCase) ||
                                     desc.Contains("Disk", StringComparison.OrdinalIgnoreCase))
                            {
                                storageDevices++;
                            }
                            else
                            {
                                otherUsb++;
                            }
                        }
                    }
                }
            }

            // Periféricos gaming / teclado / mouse con RGB: ~0.8W - 1.5W c/u
            // Discos externos / pendrives USB 3.0: ~2.5W c/u
            float usbW = (hidDevices * 0.8f) + (storageDevices * 2.5f) + (otherUsb * 0.5f);
            usbW += _isLaptop ? 0.5f : 1.2f; // Standby de controlador de bus USB

            _cachedUsbW = Math.Clamp(usbW, 1.0f, 15.0f);
        }
        catch
        {
            _cachedUsbW = _isLaptop ? 1.5f : 3.0f;
        }

        _lastUsbCalc = now;
        return _cachedUsbW;
    }

    public static IEnumerable<ISensor> GetAllSensors(IHardware hw)
    {
        foreach (var s in hw.Sensors)
            yield return s;

        foreach (var sub in hw.SubHardware)
        {
            foreach (var s in GetAllSensors(sub))
                yield return s;
        }
    }

    // ── Helpers de sensores (Con Jerarquía de Prioridad Estricta) ──────────────

    private float? FindCpuPackagePower(IHardware cpu)
    {
        var powerSensors = GetAllSensors(cpu)
            .Where(s => s.SensorType == SensorType.Power && s.Value.HasValue && s.Value.Value > 0)
            .ToList();

        if (powerSensors.Count > 0)
        {
            // 1. Prioridad: "CPU Package" o "Package" exacto (Intel RAPL & AMD SMU completo)
            var package = powerSensors.FirstOrDefault(s =>
                s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Equals("Package", StringComparison.OrdinalIgnoreCase));
            if (package != null) return package.Value;

            // 2. Coincidencia que contenga "Package"
            package = powerSensors.FirstOrDefault(s =>
                s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase));
            if (package != null) return package.Value;

            // 3. AMD Ryzen APU / Desktop "Total" o "Processor" (excluyendo sub-cores individuales)
            var total = powerSensors.FirstOrDefault(s =>
                (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                 s.Name.Contains("Processor", StringComparison.OrdinalIgnoreCase)) &&
                !s.Name.Contains("Core #", StringComparison.OrdinalIgnoreCase));
            if (total != null) return total.Value;

            // 4. "CPU Cores" (suma cores) + "SoC"
            var coresTotal = powerSensors.FirstOrDefault(s =>
                s.Name.Equals("CPU Cores", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Equals("Cores", StringComparison.OrdinalIgnoreCase));
            var socPower = powerSensors.FirstOrDefault(s =>
                s.Name.Contains("SoC", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("Uncore", StringComparison.OrdinalIgnoreCase));
            if (coresTotal != null)
            {
                return coresTotal.Value + (socPower?.Value ?? 0f);
            }

            // 5. Suma de cores individuales ("Core #1", "Core #2", etc.)
            var individualCores = powerSensors.Where(s =>
                s.Name.StartsWith("CPU Core #", StringComparison.OrdinalIgnoreCase) ||
                s.Name.StartsWith("Core #", StringComparison.OrdinalIgnoreCase)).ToList();
            if (individualCores.Count > 0)
            {
                float sum = individualCores.Sum(s => s.Value ?? 0f);
                if (socPower != null) sum += socPower.Value ?? 0f;
                return sum;
            }

            // 6. Sensor de potencia genérico razonable (> 1W)
            var generic = powerSensors.FirstOrDefault(s => s.Value > 1f);
            if (generic != null) return generic.Value;
        }

        // Fallback: Placa madre SuperIO CPU Power
        var mbPower = _computer?.Hardware
            .FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard)?
            .Sensors.FirstOrDefault(s => s.SensorType == SensorType.Power &&
                                         s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) &&
                                         s.Value.HasValue && s.Value.Value > 0);
        if (mbPower?.Value > 0) return mbPower.Value;

        // Fallback: Load% × TDP
        var load = GetAllSensors(cpu).FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                  s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
                  s.Name.Contains("CPU Max", StringComparison.OrdinalIgnoreCase)));

        if (load?.Value is float pct)
            return _config.CpuTdpWatts * (0.15f + (pct / 100f) * 0.85f);

        return null;
    }

    private float? FindCpuPackageTemp(IHardware cpu)
    {
        const float TEMP_MIN = 5f;
        const float TEMP_MAX = 145f;

        bool Valid(ISensor s) =>
            s.SensorType == SensorType.Temperature &&
            s.Value.HasValue && s.Value > TEMP_MIN && s.Value < TEMP_MAX;

        var allCpuSensors = GetAllSensors(cpu).Where(Valid).ToList();

        // 1. "Package" — Intel y AMD RAPL
        var package = allCpuSensors.FirstOrDefault(s =>
            s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Equals("Package", StringComparison.OrdinalIgnoreCase));
        if (package != null) return package.Value;

        package = allCpuSensors.FirstOrDefault(s =>
            s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase));
        if (package != null) return package.Value;

        // 2. Intel Alder Lake / Raptor Lake: "Core Max" o "Core Average"
        var coreMax = allCpuSensors.FirstOrDefault(s =>
            s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("CPU Max", StringComparison.OrdinalIgnoreCase));
        if (coreMax != null) return coreMax.Value;

        var coreAvg = allCpuSensors.FirstOrDefault(s =>
            s.Name.Contains("Core Average", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("CPU Average", StringComparison.OrdinalIgnoreCase));
        if (coreAvg != null) return coreAvg.Value;

        // 3. AMD Ryzen: Tdie (temperatura real de die) o CCD
        var tdie = allCpuSensors.FirstOrDefault(s =>
            s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("CCD", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("CPU Tdie", StringComparison.OrdinalIgnoreCase));
        if (tdie != null) return tdie.Value;

        // 4. Tctl
        var tctl = allCpuSensors.FirstOrDefault(s =>
            s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase));
        if (tctl != null) return tctl.Value;

        // 5. Cores individuales ("Core #0", "Core #1", "P-core", "E-core")
        var cores = allCpuSensors.Where(s =>
            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("P-core", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("E-core", StringComparison.OrdinalIgnoreCase)).ToList();
        if (cores.Count > 0)
            return (float)cores.Average(s => s.Value!.Value);

        // 6. Cualquier sensor de temperatura válido en CPU
        if (allCpuSensors.Count > 0)
            return allCpuSensors[0].Value;

        // 7. Fallback: Sensores de placa madre / SuperIO (Nuvoton, ITE, Fintek)
        if (_computer != null)
        {
            var mb = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Motherboard);
            if (mb != null)
            {
                var mbSensors = GetAllSensors(mb).Where(Valid).ToList();
                var mbCpuTemp = mbSensors.FirstOrDefault(s =>
                    s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Contains("Socket", StringComparison.OrdinalIgnoreCase));
                if (mbCpuTemp != null) return mbCpuTemp.Value;
            }
        }

        // 8. Fallback cuando no hay acceso a Ring0/MSR (modo no-elevado): estimación física según Carga %
        var load = GetAllSensors(cpu).FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 (s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
                  s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)));
        if (load?.Value is float cpuLoad)
        {
            float baseTemp = _isLaptop ? 40f : 34f;
            float delta = _isLaptop ? 45f : 38f;
            return MathF.Round(baseTemp + (Math.Clamp(cpuLoad, 0f, 100f) / 100f) * delta, 1);
        }

        return null;
    }

    private static float? FindGpuPower(IHardware gpu)
    {
        var powerSensors = gpu.Sensors
            .Where(s => s.SensorType == SensorType.Power && s.Value.HasValue && s.Value.Value > 0)
            .ToList();

        if (powerSensors.Count == 0) return null;

        // 1. Prioridad: Consumo total de placa ("Board Power", "Total", "GPU Package")
        var total = powerSensors.FirstOrDefault(s =>
            s.Name.Contains("Board", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
            s.Name.Equals("GPU Power", StringComparison.OrdinalIgnoreCase));
        if (total != null) return total.Value;

        // 2. Núcleo GPU
        var core = powerSensors.FirstOrDefault(s =>
            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase));
        if (core != null) return core.Value;

        return powerSensors[0].Value;
    }

    private static float? FindGpuTemp(IHardware gpu)
    {
        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
                s.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) &&
                s.Value > 0 && s.Value < 150)
                return s.Value;

        foreach (var s in gpu.Sensors)
            if (s.SensorType == SensorType.Temperature &&
               (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)) &&
                s.Value > 0 && s.Value < 150)
                return s.Value;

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

        var activity = drive.Sensors.FirstOrDefault(
            s => s.SensorType == SensorType.Load &&
                 s.Name.Contains("Activity", StringComparison.OrdinalIgnoreCase));

        string n = drive.Name.ToUpperInvariant();
        bool isHdd = n.Contains("ST") || n.Contains("WD") || n.Contains("TOSHIBA") ||
                      n.Contains("7200") || n.Contains("5400") || n.Contains("HDD") ||
                      n.Contains("HITACHI");
        bool isNvme = n.Contains("NVME") || n.Contains("M.2") || n.Contains("BC90") ||
                      n.Contains("SK HYNIX") || n.Contains("SAMSUNG") || n.Contains("KIOXIA");

        if (activity?.Value is float act)
        {
            float r = Math.Clamp(act / 100f, 0f, 1f);
            if (isHdd) return 1.5f + r * 6.5f;
            if (isNvme) return 0.5f + r * 5.5f;
            return 0.4f + r * 2.1f;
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

    public void DumpHardwareTree()
    {
        lock (_hwLock)
        {
            if (_computer == null)
            {
                Console.WriteLine("Computer no inicializado.");
                return;
            }

            _computer.Accept(_visitor);

            Console.WriteLine($"Plataforma: {(_isLaptop ? "Notebook / Portátil" : "PC de Escritorio (Desktop)")}");
            Console.WriteLine($"RAM Instalada: {_installedRamGb:F1} GB");
            Console.WriteLine();

            void PrintHw(IHardware hw, int indent)
            {
                string pad = new string(' ', indent * 2);
                Console.WriteLine($"{pad}▸ [{hw.HardwareType}] {hw.Name} (ID: {hw.Identifier})");
                foreach (var s in hw.Sensors)
                {
                    string val = s.Value.HasValue ? $"{s.Value.Value:F1}" : "null";
                    Console.WriteLine($"{pad}    • {s.SensorType,-11} : {s.Name,-28} = {val}");
                }
                foreach (var sub in hw.SubHardware)
                {
                    PrintHw(sub, indent + 1);
                }
            }

            foreach (var hw in _computer.Hardware)
            {
                PrintHw(hw, 0);
            }
        }
    }

    public void Dispose()
    {
        lock (_hwLock)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
    }

    // ── LHM Visitor ──────────────────────────────────────────────────────────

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