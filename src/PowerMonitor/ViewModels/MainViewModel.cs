using System.Collections.ObjectModel;



using System.ComponentModel;



using System.Runtime.CompilerServices;



using System.Windows;



using System.Windows.Threading;



using LiveChartsCore;



using LiveChartsCore.Defaults;



using LiveChartsCore.SkiaSharpView;



using LiveChartsCore.SkiaSharpView.Painting;



using SkiaSharp;



using PowerMonitor.Config;



using PowerMonitor.Data;



using PowerMonitor.Hardware;



using PowerMonitor.Helpers;



using PowerMonitor.Services;



namespace PowerMonitor.ViewModels;



public sealed class MainViewModel : INotifyPropertyChanged, IDisposable



{



    // ── Dependencias ──────────────────────────────────────────────────────────



    private readonly MonitorConfig _config;



    private readonly DatabaseService _db;



    private readonly ReadingsRepository _repo;



    private readonly HardwareReader _reader;



    private readonly ProcessWatcher _procWatcher = new();



    private readonly DiscordRpcService _discord;



    private readonly RtssService _rtss = new();



    private readonly InverterWifiClient _inverterClient;



    private readonly WeatherAlertService _weatherService;



private DateTime _criticalPostponedUntil = DateTime.MinValue;



    private DateTime _sleepTimerPostponedUntil = DateTime.MinValue;



    private string _previousHighPerfPlanGuid = "";



    private readonly DispatcherTimer _uiTimer;



    private readonly DispatcherTimer _statsTimer;



    private readonly string _configPath;



    private HardwarePipeServer? _pipeServer;
    private LocalApiServer? _localApiServer;
    private SolarBatterySnapshot? _lastSolarSnapshot;



    // ── Estado interno ────────────────────────────────────────────────────────



    private bool _reading;



    private DateTime _lastDbSave = DateTime.MinValue;



    private float _emaWatts = 0f;



    private int _samplesCount = 0;



    private DateTime _suspendedUntil = DateTime.MinValue;



    private float _alertAccumMins = 0f;



    private bool _alertFired;



    private float _cpuTempAccumSec = 0f;



    private float _gpuTempAccumSec = 0f;



    private bool _cpuTempAlertFired = false;



    private bool _gpuTempAlertFired = false;



    // ── Optimización ─────────────────────────────────────────────────────────



    private bool _isWindowVisible = true;



    private bool _isOverlayVisible = false;



    public bool IsOverlayVisible



    {



        get => _isOverlayVisible;



        set => Set(ref _isOverlayVisible, value);



    }



    private SensorSnapshot _lastSnapshot;



    private DateTime _lastTopProcessUpdate = DateTime.MinValue;



    private string _currentTab = "Dashboard";



    // Histórico: track de cuándo se cargó por última vez para refresh periódico



    private string _lastLoadedPeriod = "Hoy";



    private DateTime _lastHistoryLoad = DateTime.MinValue;



    public string CurrentTab



    {



        get => _currentTab;



        set



        {



            if (Set(ref _currentTab, value))



            {



                if (value != "Configuración")



                {



                    _config.ActiveTab = value;



                    _config.Save(_configPath);



                }



                if (value == "Tiempo Real" && _config.ShowRealtimePanel)



                {



                    SyncRealtimeChartFromBuffer();



                }



                else if (value == "Histórico")



                {



                    LoadHistoricalChart(_selectedPeriod, force: true);



                }



            }



        }



    }



    // ── Gráfico tiempo real ───────────────────────────────────────────────────



    private readonly ObservableCollection<DateTimePoint> _rtTotal = new();



    private readonly ObservableCollection<DateTimePoint> _rtCpu = new();



    private readonly ObservableCollection<DateTimePoint> _rtGpu = new();



    private readonly ObservableCollection<DateTimePoint> _rtBasal = new();



    private readonly List<(DateTime Time, float Total, float? Cpu, float? Gpu, float Basal)> _rtBuffer = new(RT_MAX);



    private const int RT_MAX = 120; // 2 minutos a 1 punto/segundo



    // ── Sesión en vivo (picos y valles) ──────────────────────────────────────



    private float _sessionMaxWatts = 0f;



    private float _sessionMinWatts = float.MaxValue;



    // ── Gráfico histórico ─────────────────────────────────────────────────────



    private readonly ObservableCollection<DateTimePoint> _histAvg = new();



    private readonly ObservableCollection<DateTimePoint> _histMin = new();



    private readonly ObservableCollection<DateTimePoint> _histMax = new();



    public Action? RequestMinimizeToTray { get; set; }



    public Action? RequestShowWindow { get; set; }



    public Action? RequestClose { get; set; }



    public Action? RequestToggleOverlay { get; set; }



    public event EventHandler<(string Title, string Message, bool IsWarning)>? ShowNotificationRequested;



    // ─────────────────────────────────────────────────────────────────────────



    public MainViewModel(MonitorConfig config, DatabaseService db, string configPath)



    {



        _config = config;



        _db = db;



        _repo = new ReadingsRepository(db);



        _configPath = configPath;



        _reader = new HardwareReader(config);



        _inverterClient = new InverterWifiClient(config);



        _inverterClient.OnTelemetryReceived += () =>



        {



            OnPropertyChanged(nameof(InverterWifiStatus));



        };



        if (config.InverterWifiEnabled) _inverterClient.Start();



        // Las reglas se inicializan más abajo tras escanear los planes reales instalados



        if (config.CustomGameExecutables != null)



        {



            foreach (var g in config.CustomGameExecutables)



            {



                CustomGameExecutables.Add(g);



                _procWatcher.CustomGameExes.Add(g);



            }



        }



        if (config.CustomAgentExecutables != null)



        {



            foreach (var a in config.CustomAgentExecutables)



            {



                CustomAgentExecutables.Add(a);



                _procWatcher.CustomAgentExes.Add(a);



            }



        }



        _discord = new DiscordRpcService(config);



        _discord.StatusChanged += _ => OnPropertyChanged(nameof(DiscordStatusText));



        if (config.SavedEmaWatts > 0)



        {



            _emaWatts = config.SavedEmaWatts;



            _samplesCount = Math.Min(config.SavedEmaCount, 20);



        }



        if (_config.UltraSpecificPrecision) AppOptimizer.SetUltraSpecificPriority(true);



        if (_config.DiscordRpcEnabled) _discord.Enable();



        GpuIncludedInCpu = !_reader.HasDiscreteGpu;



        GpuLabel = _reader.HasDiscreteGpu ? "GPU" : "GPU (iGPU)";



        BasalDisplay = $"{_reader.BasalWatts:F2} W";



        _basalDetail = _reader.BasalDetail;



        foreach (var scheme in PowerPlanService.GetInstalledSchemes())



        {



            InstalledPowerPlans.Add(scheme);



        }



        AvailableRefreshRateOptions.Clear();



        foreach (var opt in DisplayRefreshService.GetSupportedRefreshRateOptions(includeNoChange: true))



            AvailableRefreshRateOptions.Add(opt);



        SupportedRefreshRateOptions.Clear();



        foreach (var opt in DisplayRefreshService.GetSupportedRefreshRateOptions(includeNoChange: false))



            SupportedRefreshRateOptions.Add(opt);



        if (config.PowerPlanSchedules != null)



        {



            foreach (var rule in config.PowerPlanSchedules)



            {



                var existingMatch = InstalledPowerPlans.FirstOrDefault(p => p.GuidString.Equals(rule.PlanGuid, StringComparison.OrdinalIgnoreCase));
                if (existingMatch == null)
                {
                    var resolved = PowerPlanScheduler.ResolveGuid(rule);
                    rule.PlanGuid = resolved.ToString();
                    existingMatch = InstalledPowerPlans.FirstOrDefault(p => p.Guid == resolved);
                }

                if (existingMatch != null)
                {
                    rule.PlanType = existingMatch.Name;
                }

                AttachScheduleRule(rule);

                PowerPlanSchedules.Add(rule);



            }



        }



        var (initGuid, initPlanName) = PowerPlanService.GetActiveScheme();



        _currentPowerPlanName = initPlanName;



        _selectedPowerPlanGuid = initGuid.ToString();



        _isEcoModeActive = PowerPlanService.IsEcoModeActive();



        if (SupportedRefreshRates.Count > 0 && !SupportedRefreshRates.Contains(_config.IdleTargetHz))



        {



            _config.IdleTargetHz = SupportedRefreshRates.Contains(60) ? 60 : SupportedRefreshRates.Where(h => h > 0).DefaultIfEmpty(60).Min();



            OnPropertyChanged(nameof(IdleTargetHz));



        }



        BuildChartSeries();



        BuildCommands();



        UpdateRtssPreview();



        _uiTimer = new DispatcherTimer(DispatcherPriority.Normal)



        {



            Interval = TimeSpan.FromSeconds(1)



        };



        _uiTimer.Tick += OnTick;



        _uiTimer.Start();



        _statsTimer = new DispatcherTimer(DispatcherPriority.Normal)



        {



            Interval = TimeSpan.FromSeconds(60)



        };



        _statsTimer.Tick += (_, _) => RefreshHistoricalStats();



        _statsTimer.Start();



        LoadHistoricalChart(string.IsNullOrWhiteSpace(_config.SelectedPeriod) ? "Hoy" : _config.SelectedPeriod);



        // Servidor Named Pipe para IPC (Single Instance 'SHOW'/'CLOSE' y telemetría)



        _pipeServer = new HardwarePipeServer(
            getSnapshot: () => _lastSnapshot.TotalWatts > 0f ? _lastSnapshot : _reader.ReadCurrentWatts(),
            getUptime: () => UptimeDisplay,
            getTopProcess: () => TopProcessDisplay,
            isTelemetryEnabled: () => _config.PipeServerEnabled,
            getSolarSnapshot: () => _lastSolarSnapshot,
            getWeatherSnapshot: () => WeatherAlertService.GetEffectiveWeather(_config, _weatherService?.CurrentWeather));

        _pipeServer.Start();

        _localApiServer = new LocalApiServer(
            buildPayload: () => _pipeServer.BuildPayload(),
            isTelemetryEnabled: () => _config.LocalApiEnabled,
            port: LocalApiServer.DEFAULT_PORT);
        _localApiServer.Start();

        _weatherService = new WeatherAlertService();
        SyncEffectiveWeatherUI();

        // Estimar recarga solar ocurrida mientras la PC estuvo apagada (evita que la batería quede clavada en 0% al día siguiente)
        if (_config.SolarEnabled && !_config.InverterWifiEnabled && _config.LastBatterySavedUtc.HasValue)
        {
            var effW = WeatherAlertService.GetEffectiveWeather(_config, null);
            float offlineDelta = SolarBatteryService.EstimateOfflineBatteryDeltaPercent(
                _config, _config.LastBatterySavedUtc.Value, DateTime.UtcNow, effW.SolarGenerationFactor);
            if (offlineDelta > 0.1f)
            {
                _config.CurrentBatteryPercent = Math.Clamp(_config.CurrentBatteryPercent + offlineDelta, 0f, 100f);
            }
            _config.LastBatterySavedUtc = DateTime.UtcNow;
        }
        else if (_config.SolarEnabled && !_config.LastBatterySavedUtc.HasValue)
        {
            _config.LastBatterySavedUtc = DateTime.UtcNow;
        }

        _weatherService.WeatherUpdated += (s, snap) =>
        {
            var effective = WeatherAlertService.GetEffectiveWeather(_config, snap);
            WeatherBadgeText = effective.BadgeText;
            WeatherDescription = effective.Description;
            IsStormActive = effective.IsStorm;

            if (effective.IsStorm && _config.StormAutoEcoEnabled && !IsEcoModeActive && !IsGamingActive)



            {



                PowerPlanService.EnableEcoMode(_config);



                var (_, activeName) = PowerPlanService.GetActiveScheme();



                CurrentPowerPlanName = activeName;



                IsEcoModeActive = true;



                ShowNotificationRequested?.Invoke(this, (



                    "⛈️ Protocolo de Tormenta Solar",



                    "Tormenta / nublado severo detectado. Modo Economizador activado para proteger las baterías.",



                    true));



            }



        };



        if (_config.WeatherAlertsEnabled)



        {



            _weatherService.Start(_config);



        }



    }



    // ═════════════════════════════════════════════════════════════════════════



    // Propiedades DASHBOARD



    // ═════════════════════════════════════════════════════════════════════════



    private float _totalWatts;



    private string _cpuDisplay = "---";



    private string _gpuDisplay = "---";



    private string _cpuTempDisplay = "---";



    private string _gpuTempDisplay = "---";



    private string _diskDisplay = "---";



    private string _basalDisplay = "---";



    private string _topProcess = "---";



    private string _uptime = "---";



    private string _monthlyCost = "---";



    private string _co2 = "---";



    private bool _budgetExceeded;



    private string _avgWatts = "---";



    private string _lastSave = "Nunca";



    private bool _isSuspended;



    private string _status = "Activo";



    private BasalBreakdown _basalDetail;



    public float TotalWatts { get => _totalWatts; private set => Set(ref _totalWatts, value); }



    public string CpuDisplay { get => _cpuDisplay; private set => Set(ref _cpuDisplay, value); }



    public string GpuDisplay { get => _gpuDisplay; private set => Set(ref _gpuDisplay, value); }



    public string CpuTempDisplay { get => _cpuTempDisplay; private set => Set(ref _cpuTempDisplay, value); }



    public string GpuTempDisplay { get => _gpuTempDisplay; private set => Set(ref _gpuTempDisplay, value); }



    public string DiskDisplay { get => _diskDisplay; private set => Set(ref _diskDisplay, value); }



    public string BasalDisplay { get => _basalDisplay; private set => Set(ref _basalDisplay, value); }



    public string TopProcessDisplay { get => _topProcess; private set => Set(ref _topProcess, value); }



    public string UptimeDisplay { get => _uptime; private set => Set(ref _uptime, value); }



    public string MonthlyCostDisplay { get => _monthlyCost; private set => Set(ref _monthlyCost, value); }



    public string Co2Display { get => _co2; private set => Set(ref _co2, value); }



    public bool IsBudgetExceeded { get => _budgetExceeded; private set => Set(ref _budgetExceeded, value); }



    public string AvgWattsDisplay { get => _avgWatts; private set => Set(ref _avgWatts, value); }



    public string LastSaveDisplay { get => _lastSave; private set => Set(ref _lastSave, value); }



    public bool IsSuspended { get => _isSuspended; set => Set(ref _isSuspended, value); }



    public string StatusDisplay { get => _status; private set => Set(ref _status, value); }



    public string AppVersionDisplay



    {



        get



        {



            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;



            return ver != null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "v0.3.7";



        }



    }



    public string AppBuildInfoDisplay => $"PowerMonitor {AppVersionDisplay} Release (64-bit) — Edición Oficial";



    public BasalBreakdown BasalDetail { get => _basalDetail; private set => Set(ref _basalDetail, value); }



    public string DramDisplay => $"{_basalDetail.DramWatts:F2} W";



    public string MotherboardDisplay => $"{_basalDetail.MotherboardWatts:F2} W";



    public string FansDisplay => $"{_basalDetail.FansWatts:F2} W";



    public string UsbDisplay => $"{_basalDetail.UsbWatts:F2} W";



    public string MiscDisplay => $"{_basalDetail.MiscWatts:F2} W";



    public string MonitorDisplay => PowerMonitor.Services.DisplayRefreshService.IsScreenOff



        ? "0.50 W (Reposo / Apagada)"



        : $"{_basalDetail.MonitorWatts:F2} W";



    public bool HasMonitorInBasal => _basalDetail.MonitorWatts > 0f;



    public string BasalTooltip =>



        $"Desglose Basal Estimado:\n" +



        $"• RAM (DRAM): {_basalDetail.DramWatts:F2} W\n" +



        $"• Placa / Chipset: {_basalDetail.MotherboardWatts:F2} W\n" +



        $"• Refrigeración / Fans: {_basalDetail.FansWatts:F2} W\n" +



        $"• Periféricos USB: {_basalDetail.UsbWatts:F2} W\n" +



        $"• Red / Audio / VRM: {_basalDetail.MiscWatts:F2} W\n" +



        (_basalDetail.MonitorWatts > 0f ? (PowerMonitor.Services.DisplayRefreshService.IsScreenOff ? "• Monitor / Pantalla: 0.50 W (Reposo / Apagada)\n" : $"• Monitor / Pantalla: {_basalDetail.MonitorWatts:F2} W\n") : "") +



        $"Total Basal: {_basalDetail.Total:F2} W";



    public bool IsBasalExpanded



    {



        get => _config.IsBasalExpanded;



        set



        {



            if (_config.IsBasalExpanded != value)



            {



                _config.IsBasalExpanded = value;



                OnPropertyChanged();



                OnPropertyChanged(nameof(BasalToggleHint));



                _config.Save(_configPath);



            }



        }



    }



    public string BasalToggleHint => IsBasalExpanded ? "▲ Clic p/ ocultar" : "▼ Clic p/ desglose";



    public bool GpuIncludedInCpu { get; }



    public string GpuLabel { get; }



    public PsuEfficiency SelectedPsuEfficiency



    {



        get => _config.PsuEfficiency;



        set



        {



            if (_config.PsuEfficiency != value)



            {



                _config.PsuEfficiency = value;



                if (value != PsuEfficiency.Custom)



                {



                    _config.CustomPsuEfficiencyPercent = null;



                }



                else if (!_config.CustomPsuEfficiencyPercent.HasValue || _config.CustomPsuEfficiencyPercent.Value <= 0)



                {



                    _config.CustomPsuEfficiencyPercent = 80f; // Default 80% al elegir personalizado



                }



                OnPropertyChanged();



                OnPropertyChanged(nameof(IsCustomPsuVisible));



                OnPropertyChanged(nameof(CustomPsuPercentText));



                OnPropertyChanged(nameof(WallWattsDisplay));



                RefreshCost();



                _config.Save(_configPath);



            }



        }



    }



    public bool IsCustomPsuVisible => _config.PsuEfficiency == PsuEfficiency.Custom || (_config.CustomPsuEfficiencyPercent.HasValue && _config.CustomPsuEfficiencyPercent.Value > 0);



    public string CustomPsuPercentText



    {



        get => (_config.CustomPsuEfficiencyPercent ?? 80f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);



        set



        {



            if (float.TryParse(value.Replace(',', '.'), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out float pct))



            {



                _config.CustomPsuEfficiencyPercent = Math.Clamp(pct, 40f, 100f);



                _config.PsuEfficiency = PsuEfficiency.Custom;



                OnPropertyChanged();



                OnPropertyChanged(nameof(IsCustomPsuVisible));



                OnPropertyChanged(nameof(WallWattsDisplay));



                RefreshCost();



                _config.Save(_configPath);



            }



        }



    }



    public string WallWattsDisplay => _config.GetPsuFactor() <= 1.001f



        ? $"{_totalWatts:F1} W"



        : $"{(_totalWatts * _config.GetPsuFactor()):F1} W (Pared)";



    // ═════════════════════════════════════════════════════════════════════════



    // Propiedades GRÁFICOS



    // ═════════════════════════════════════════════════════════════════════════



    public ISeries[] RealtimeSeries { get; private set; } = [];



    public ISeries[] HistoricalSeries { get; private set; } = [];



    public Axis[] RealtimeXAxes { get; private set; } = [];



    public Axis[] RealtimeYAxes { get; private set; } = [];



    public Axis[] HistoricalXAxes { get; private set; } = [];



    public Axis[] HistoricalYAxes { get; private set; } = [];



    private string _selectedPeriod = "Hoy";



    public string SelectedPeriod



    {



        get => _selectedPeriod;



        set



        {



            if (Set(ref _selectedPeriod, value))



            {



                _config.SelectedPeriod = value;



                _config.Save(_configPath);



                LoadHistoricalChart(value, force: true);



            }



        }



    }



    private string _periodMin = "---", _periodMax = "---", _periodAvg = "---";



    public string PeriodMin { get => _periodMin; private set => Set(ref _periodMin, value); }



    public string PeriodMax { get => _periodMax; private set => Set(ref _periodMax, value); }



    public string PeriodAvg { get => _periodAvg; private set => Set(ref _periodAvg, value); }



    // ═════════════════════════════════════════════════════════════════════════



    // Propiedades CONFIG



    // ═════════════════════════════════════════════════════════════════════════



    public string PollingInterval



    {



        get => _config.PollingIntervalMinutes.ToString();



        set



        {



            if (int.TryParse(value, out var mins) && mins > 0)



            {



                _config.PollingIntervalMinutes = mins;



                OnPropertyChanged();



                _config.Save(_configPath);



            }



        }



    }



    public bool PipeServerEnabled
    {
        get => _config.PipeServerEnabled;
        set
        {
            _config.PipeServerEnabled = value;
            OnPropertyChanged();
            _config.Save(_configPath);
        }
    }

    public bool LocalApiEnabled
    {
        get => _config.LocalApiEnabled;
        set
        {
            if (_config.LocalApiEnabled == value) return;
            _config.LocalApiEnabled = value;
            if (value) _localApiServer?.Start();
            else _localApiServer?.Stop();
            OnPropertyChanged();
            _config.Save(_configPath);
        }
    }



    public AccuracyMode SelectedAccuracy



    {



        get => _config.Accuracy;



        set



        {



            _config.Accuracy = value;



            OnPropertyChanged();



            _config.Save(_configPath);



            AppOptimizer.SetHighAccuracyPriority(value is AccuracyMode.Alta or AccuracyMode.MuyAlta or AccuracyMode.UltraAlta);



            if (value == AccuracyMode.UltraAlta && !_config.UltraSpecificPrecision)



            {



                UltraSpecificPrecision = true;



            }



        }



    }



    public bool UltraSpecificPrecision



    {



        get => _config.UltraSpecificPrecision;



        set



        {



            if (_config.UltraSpecificPrecision != value)



            {



                _config.UltraSpecificPrecision = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                AppOptimizer.SetUltraSpecificPriority(value);



                if (value && _config.Accuracy != AccuracyMode.UltraAlta)



                {



                    SelectedAccuracy = AccuracyMode.UltraAlta;



                }



                else if (!value && _config.Accuracy == AccuracyMode.UltraAlta)



                {



                    SelectedAccuracy = AccuracyMode.MuyAlta;



                }



            }



        }



    }



    public float PricePerKwh



    {



        get => _config.PricePerKwh;



        set



        {



            _config.PricePerKwh = Math.Max(0f, value);



            OnPropertyChanged();



            OnPropertyChanged(nameof(PriceDisplay));



            RefreshCost();



            _config.Save(_configPath);



        }



    }



    public string PriceDisplay =>



        _config.PricePerKwh <= 0f ? "Desactivado" : $"{_config.CurrencySymbol} {_config.PricePerKwh:F2}";



    public string CurrencySymbol



    {



        get => _config.CurrencySymbol;



        set



        {



            _config.CurrencySymbol = value;



            OnPropertyChanged();



            OnPropertyChanged(nameof(PriceDisplay));



            RefreshCost();



            _config.Save(_configPath);



        }



    }



    public bool ShowCostPanel



    {



        get => _config.ShowCostPanel;



        set { _config.ShowCostPanel = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool UseTieredPricing



    {



        get => _config.UseTieredPricing;



        set { _config.UseTieredPricing = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }



    public float Tier1ThresholdKwh



    {



        get => _config.Tier1ThresholdKwh;



        set { _config.Tier1ThresholdKwh = Math.Max(10f, value); OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }



    public float Tier2PricePerKwh



    {



        get => _config.Tier2PricePerKwh;



        set { _config.Tier2PricePerKwh = Math.Max(0f, value); OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }



    public bool TempAlertEnabled



    {



        get => _config.TempAlertEnabled;



        set { _config.TempAlertEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float CpuTempAlertC



    {



        get => _config.CpuTempAlertC;



        set { _config.CpuTempAlertC = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float GpuTempAlertC



    {



        get => _config.GpuTempAlertC;



        set { _config.GpuTempAlertC = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int TempAlertDurationSec



    {



        get => _config.TempAlertDurationSec;



        set { _config.TempAlertDurationSec = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float? MonthlyBudget



    {



        get => _config.MonthlyBudget;



        set



        {



            _config.MonthlyBudget = (value.HasValue && value.Value > 0f) ? value.Value : null;



            OnPropertyChanged();



            RefreshCost();



            _config.Save(_configPath);



        }



    }



    public float AlertThresholdWatts



    {



        get => _config.AlertThresholdWatts;



        set { _config.AlertThresholdWatts = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool AlertEnabled



    {



        get => _config.AlertEnabled;



        set { _config.AlertEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool DiscordRpcEnabled



    {



        get => _config.DiscordRpcEnabled;



        set



        {



            _config.DiscordRpcEnabled = value; OnPropertyChanged(); _config.Save(_configPath);



            if (value) _discord.Enable(); else _discord.Disable();



            OnPropertyChanged(nameof(DiscordStatusText));



        }



    }



    public string DiscordStatusText => _discord.StatusText;



    public string DiscordActivityType



    {



        get => string.IsNullOrWhiteSpace(_config.DiscordActivityType) ? "Watching" : _config.DiscordActivityType;



        set



        {



            if (_config.DiscordActivityType != value)



            {



                _config.DiscordActivityType = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                _discord.UpdateActivityType();



            }



        }



    }



    public int DiscordUpdateIntervalSeconds



    {



        get => _config.DiscordUpdateIntervalSeconds;



        set { _config.DiscordUpdateIntervalSeconds = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string DiscordDetailFormat



    {



        get => _config.DiscordDetailFormat;



        set { _config.DiscordDetailFormat = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string DiscordStateFormat



    {



        get => _config.DiscordStateFormat;



        set { _config.DiscordStateFormat = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float Co2Factor



    {



        get => _config.Co2FactorKgPerKwh;



        set { _config.Co2FactorKgPerKwh = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool GamingModeEnabled



    {



        get => _config.GamingModeEnabled;



        set { _config.GamingModeEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool GamingModeAutoDetect



    {



        get => _config.GamingModeAutoDetect;



        set { _config.GamingModeAutoDetect = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool AutoStartEnabled



    {



        get => _config.AutoStartEnabled;



        set



        {



            _config.AutoStartEnabled = value;



            PowerMonitor.Helpers.SystemHelper.SetAutoStart(value, _config.StartMinimized, _config.StartupDelaySeconds);



            OnPropertyChanged(); _config.Save(_configPath);



        }



    }



    public bool StartMinimized



    {



        get => _config.StartMinimized;



        set



        {



            if (_config.StartMinimized != value)



            {



                _config.StartMinimized = value;



                OnPropertyChanged();



                if (_config.AutoStartEnabled)



                    PowerMonitor.Helpers.SystemHelper.SetAutoStart(true, value, _config.StartupDelaySeconds);



                _config.Save(_configPath);



            }



        }



    }



    public int StartupDelaySeconds



    {



        get => _config.StartupDelaySeconds;



        set



        {



            int clamped = Math.Clamp(value, 0, 300);



            if (_config.StartupDelaySeconds != clamped)



            {



                _config.StartupDelaySeconds = clamped;



                OnPropertyChanged();



                if (_config.AutoStartEnabled)



                    PowerMonitor.Helpers.SystemHelper.SetAutoStart(true, _config.StartMinimized, clamped);



                _config.Save(_configPath);



            }



        }



    }



    public bool ProgressiveWarmupEnabled



    {



        get => _config.ProgressiveWarmupEnabled;



        set



        {



            if (_config.ProgressiveWarmupEnabled != value)



            {



                _config.ProgressiveWarmupEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



            }



        }



    }



    public bool LowResourceMode



    {



        get => _config.LowResourceMode;



        set



        {



            if (_config.LowResourceMode != value)



            {



                _config.LowResourceMode = value;



                OnPropertyChanged();



                OnPropertyChanged(nameof(ChartAnimationSpeed));



                _config.Save(_configPath);



            }



        }



    }



    public TimeSpan ChartAnimationSpeed => LowResourceMode ? TimeSpan.Zero : TimeSpan.FromMilliseconds(500);



    public bool AlwaysOnTop



    {



        get => _config.AlwaysOnTop;



        set



        {



            _config.AlwaysOnTop = value;



            OnPropertyChanged();



            AlwaysOnTopChanged?.Invoke(this, value);



            OnPropertyChanged(nameof(AlwaysOnTopTooltip));



            _config.Save(_configPath);



        }



    }



    public string AlwaysOnTopTooltip => AlwaysOnTop



        ? "Desfijar de primer plano (Actualmente fijada arriba)"



        : "Fijar ventana arriba (Siempre visible)";



    public bool MinimizeToTray



    {



        get => _config.MinimizeToTray;



        set { _config.MinimizeToTray = value; OnPropertyChanged(); _config.Save(_configPath); }



    }

    public bool AutoMinimizeWhenHidden
    {
        get => _config.AutoMinimizeWhenHidden;
        set { _config.AutoMinimizeWhenHidden = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public int AutoMinimizeMinutes
    {
        get => _config.AutoMinimizeMinutes;
        set { _config.AutoMinimizeMinutes = value; OnPropertyChanged(); _config.Save(_configPath); }
    }



    public bool ShowRealtimePanel



    {



        get => _config.ShowRealtimePanel;



        set { _config.ShowRealtimePanel = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    // ── Energía Solar & Baterías (0.3.0) ──────────────────────────────────────



    private float _solarSavingsTodayKwh = 0f;
    private DateTime _solarSavingsDate = DateTime.Today;



    private DateTime _lastSolarSampleTime = DateTime.MinValue;



    private bool _solarAlertFired = false;



    private string _solarStatusTitle = "Solar Desactivado";



    private string _solarAutonomyDisplay = "---";



    private string _inverterLoadDisplay = "---";



    private float _inverterLoadPercent = 0f;



    private string _solarSavingsDisplay = "---";



    private bool _isSolarActive = false;



    public bool SolarEnabled



    {



        get => _config.SolarEnabled;



        set



        {



            if (_config.SolarEnabled != value)



            {



                _config.SolarEnabled = value;



                OnPropertyChanged();



                OnPropertyChanged(nameof(IsSolarCardVisible));



                RefreshCost();



                _config.Save(_configPath);



            }



        }



    }



    public bool IsSolarCardVisible => SolarEnabled;



    public float BatteryCapacityWh



    {



        get => _config.BatteryCapacityWh;



        set { _config.BatteryCapacityWh = Math.Max(100f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float InverterMaxWatts



    {



        get => _config.InverterMaxWatts;



        set { _config.InverterMaxWatts = Math.Max(100f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string SolarStartTime



    {



        get => _config.SolarStartTime;



        set { _config.SolarStartTime = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }

    public string SolarPeakStartTime
    {
        get => _config.SolarPeakStartTime;
        set { _config.SolarPeakStartTime = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }
    }

    public string SolarPeakEndTime
    {
        get => _config.SolarPeakEndTime;
        set { _config.SolarPeakEndTime = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }
    }



    public string SolarEndTime



    {



        get => _config.SolarEndTime;



        set { _config.SolarEndTime = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }



    public bool ZeroCostDuringSolarHours



    {



        get => _config.ZeroCostDuringSolarHours;



        set { _config.ZeroCostDuringSolarHours = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }



    }



    public bool BatteryAlertEnabled



    {



        get => _config.BatteryAlertEnabled;



        set { _config.BatteryAlertEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float BatteryAlertWatts



    {



        get => _config.BatteryAlertWatts;



        set { _config.BatteryAlertWatts = Math.Max(50f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string SolarStatusTitle



    {



        get => _solarStatusTitle;



        private set => Set(ref _solarStatusTitle, value);



    }



    public string SolarAutonomyDisplay



    {



        get => _solarAutonomyDisplay;



        private set => Set(ref _solarAutonomyDisplay, value);



    }

    public string SolarAutonomyHeader => (IsSolarSurplus && IsSolarActive) ? "COBERTURA SOLAR" : "AUTONOMÍA EN BATERÍA";



    public string InverterLoadDisplay



    {



        get => _inverterLoadDisplay;



        private set => Set(ref _inverterLoadDisplay, value);



    }



    public float InverterLoadPercent



    {



        get => _inverterLoadPercent;



        set => Set(ref _inverterLoadPercent, value);



    }



    public string SolarSavingsDisplay



    {



        get => _solarSavingsDisplay;



        private set => Set(ref _solarSavingsDisplay, value);



    }



    public bool IsSolarActive



    {



        get => _isSolarActive;



        private set => Set(ref _isSolarActive, value);



    }



    // ── Modo Eco Solar & Planes de Energía (0.3.0) ───────────────────────────



    private bool _isEcoModeActive;



    public bool IsEcoModeActive



    {



        get => _isEcoModeActive;



        private set => Set(ref _isEcoModeActive, value);



    }



    private string _currentPowerPlanName = "Cargando...";



    public string CurrentPowerPlanName



    {



        get => _currentPowerPlanName;



        private set => Set(ref _currentPowerPlanName, value);



    }



    public bool AutoEcoSolarEnabled



    {



        get => _config.AutoEcoSolarEnabled;



        set



        {



            if (_config.AutoEcoSolarEnabled != value)



            {



                _config.AutoEcoSolarEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



            }



        }



    }



    private string _energyVampireNotice = "";



    public string EnergyVampireNotice



    {



        get => _energyVampireNotice;



        private set



        {



            if (Set(ref _energyVampireNotice, value))



            {



                OnPropertyChanged(nameof(HasEnergyVampireNotice));



            }



        }



    }



    public bool HasEnergyVampireNotice => !string.IsNullOrEmpty(_energyVampireNotice);



    private bool _canThrottleCurrentVampire = false;



    public bool CanThrottleCurrentVampire



    {



        get => _canThrottleCurrentVampire;



        private set => Set(ref _canThrottleCurrentVampire, value);



    }



    public RelayCommand ToggleEcoModeCommand { get; private set; } = null!;



    // ── Optimización de Procesos & Boost Gamer (0.3.0) ──────────────────────



    public bool GamePriorityBoostEnabled



    {



        get => _config.GamePriorityBoostEnabled;



        set { _config.GamePriorityBoostEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool AutoThrottleVampiresEnabled



    {



        get => _config.AutoThrottleVampiresEnabled;



        set { _config.AutoThrottleVampiresEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    // ── Programador Horario de Planes de Energía (0.3.0) ────────────────────



    public bool HourlyScheduleEnabled



    {



        get => _config.HourlyScheduleEnabled;



        set { _config.HourlyScheduleEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public ObservableCollection<PowerPlanScheduleRule> PowerPlanSchedules { get; } = new();



    public ObservableCollection<PowerSchemeInfo> InstalledPowerPlans { get; } = new();



    public ObservableCollection<RefreshRateOption> AvailableRefreshRateOptions { get; } = new();



    public ObservableCollection<RefreshRateOption> SupportedRefreshRateOptions { get; } = new();



    private string _selectedPowerPlanGuid = "";



    public string SelectedPowerPlanGuid



    {



        get => _selectedPowerPlanGuid;



        set



        {



            if (Set(ref _selectedPowerPlanGuid, value) && !string.IsNullOrEmpty(value) && Guid.TryParse(value, out var g))



            {



                _manualEcoOverride = true;



                PowerPlanService.SetScheme(g);



                var (_, name) = PowerPlanService.GetActiveScheme();



                CurrentPowerPlanName = name;



                IsEcoModeActive = PowerPlanService.IsEcoModeActive();



                _config.Save(_configPath);



            }



        }



    }



    public RelayCommand SwitchPowerPlanCommand { get; private set; } = null!;



    public bool ShowTitleBarPowerPlan



    {



        get => _config.ShowTitleBarPowerPlan;



        set { _config.ShowTitleBarPowerPlan = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float BatteryVoltage



    {



        get => _config.BatteryVoltage;



        set { _config.BatteryVoltage = Math.Max(1f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float BatteryCapacityAh



    {



        get => _config.BatteryCapacityAh;



        set { _config.BatteryCapacityAh = Math.Max(1f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string BatteryChemistry



    {



        get => _config.BatteryChemistry;



        set { _config.BatteryChemistry = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string BatteryDisplayUnit



    {



        get => _config.BatteryDisplayUnit;



        set { _config.BatteryDisplayUnit = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    private string _batteryUsedDisplay = "---";



    public string BatteryUsedDisplay { get => _batteryUsedDisplay; private set => Set(ref _batteryUsedDisplay, value); }



    private string _batteryRemainingDisplay = "---";



    public string BatteryRemainingDisplay { get => _batteryRemainingDisplay; private set => Set(ref _batteryRemainingDisplay, value); }



    private string _batteryChemistryNotice = "";



    public string BatteryChemistryNotice { get => _batteryChemistryNotice; private set => Set(ref _batteryChemistryNotice, value); }



    public float CurrentBatteryPercent



    {



        get => _config.CurrentBatteryPercent;



        set



        {



            _config.CurrentBatteryPercent = Math.Clamp(value, 0f, 100f);
            _config.LastBatterySavedUtc = DateTime.UtcNow;
            _sessionBatteryUsedWh = 0f;
            _sessionBatteryChargedWh = 0f;
            _prevNetBatteryPowerWatts = null;
            OnPropertyChanged();
            _config.Save(_configPath);



        }



    }



    public float InverterEfficiencyPercent



    {



        get => _config.InverterEfficiencyPercent;



        set



        {



            _config.InverterEfficiencyPercent = Math.Clamp(value, 50f, 99f);



            OnPropertyChanged();



            _config.Save(_configPath);



        }



    }



    public float InverterIdleWatts



    {



        get => _config.InverterIdleWatts;



        set



        {



            _config.InverterIdleWatts = Math.Max(0f, value);



            OnPropertyChanged();



            _config.Save(_configPath);



        }



    }



    public float SolarPanelsPeakWatts



    {



        get => _config.SolarPanelsPeakWatts;



        set



        {



            _config.SolarPanelsPeakWatts = Math.Max(0f, value);



            _config.SolarDailyEstimatedKwh = (_config.SolarPanelsPeakWatts * _config.SolarPeakSunHours) / 1000f;



            OnPropertyChanged();



            OnPropertyChanged(nameof(SolarDailyEstimatedKwh));



            _config.Save(_configPath);



        }



    }



    public float SolarPeakSunHours



    {



        get => _config.SolarPeakSunHours;



        set



        {



            _config.SolarPeakSunHours = Math.Max(0.5f, value);



            _config.SolarDailyEstimatedKwh = (_config.SolarPanelsPeakWatts * _config.SolarPeakSunHours) / 1000f;



            OnPropertyChanged();



            OnPropertyChanged(nameof(SolarDailyEstimatedKwh));



            _config.Save(_configPath);



        }



    }



    public float SolarDailyEstimatedKwh



    {



        get => _config.SolarDailyEstimatedKwh;



        set



        {



            _config.SolarDailyEstimatedKwh = Math.Max(0f, value);



            OnPropertyChanged();



            _config.Save(_configPath);



        }



    }



    private float _batteryPercentValue = 100f;



    public float BatteryPercentValue { get => _batteryPercentValue; private set => Set(ref _batteryPercentValue, value); }



    private string _batteryDrainWattsDisplay = "---";



    public string BatteryDrainWattsDisplay { get => _batteryDrainWattsDisplay; private set => Set(ref _batteryDrainWattsDisplay, value); }



    private string _solarBalanceDisplay = "---";



    public string SolarBalanceDisplay { get => _solarBalanceDisplay; private set => Set(ref _solarBalanceDisplay, value); }



    private bool _isSolarSurplus = true;



    public bool IsSolarSurplus { get => _isSolarSurplus; private set => Set(ref _isSolarSurplus, value); }



    private string _solarGenerationDailyDisplay = "---";



    public string SolarGenerationDailyDisplay { get => _solarGenerationDailyDisplay; private set => Set(ref _solarGenerationDailyDisplay, value); }



    public RelayCommand SetBatteryPercentCommand { get; private set; } = null!;



    public RelayCommand AdjustBatteryPercentCommand { get; private set; } = null!;



    public string ScheduledSavingsDisplay => $"{_config.ScheduledSavingsKwh:F3} kWh ({CurrencySymbol} {_config.ScheduledSavingsKwh * _config.PricePerKwh:N2})";



    public bool MonitorPowerEstimationEnabled



    {



        get => _config.MonitorPowerEstimationEnabled;



        set { _config.MonitorPowerEstimationEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public float MonitorWatts



    {



        get => _config.MonitorWatts;



        set { _config.MonitorWatts = Math.Max(0f, value); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public RelayCommand ResetScheduledSavingsCommand { get; private set; } = null!;



    public RelayCommand ResumeAutoEcoCommand { get; private set; } = null!;



    // ── Inversor Solar WiFi / Home Assistant (0.3.0) ─────────────────────────



    public bool InverterWifiEnabled



    {



        get => _config.InverterWifiEnabled;



        set



        {



            if (_config.InverterWifiEnabled != value)



            {



                _config.InverterWifiEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                if (value) _inverterClient.Start();



                else _inverterClient.Stop();



            }



        }



    }



    public string InverterWifiEndpointUrl



    {



        get => _config.InverterWifiEndpointUrl;



        set { _config.InverterWifiEndpointUrl = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string InverterWifiAuthToken



    {



        get => _config.InverterWifiAuthToken;



        set { _config.InverterWifiAuthToken = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string InverterWifiStatus => _inverterClient.StatusMessage;



    public RelayCommand ThrottleCurrentVampireCommand { get; private set; } = null!;



    public RelayCommand AddScheduleRuleCommand { get; private set; } = null!;



    public RelayCommand RemoveScheduleRuleCommand { get; private set; } = null!;



    public RelayCommand AddCustomGameCommand { get; private set; } = null!;



    public RelayCommand RemoveCustomGameCommand { get; private set; } = null!;



    public RelayCommand AddDetectedToCustomCommand { get; private set; } = null!;



    public bool AutoCoreAffinityEnabled



    {



        get => _config.AutoCoreAffinityEnabled;



        set { _config.AutoCoreAffinityEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool RtssShowOnlyInGame



    {



        get => _config.RtssShowOnlyInGame;



        set



        {



            if (_config.RtssShowOnlyInGame != value)



            {



                _config.RtssShowOnlyInGame = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                if (value && !_isGamingActive) _rtss.ClearOsd();



            }



        }



    }



    public ObservableCollection<string> CustomGameExecutables { get; } = new();



    public ObservableCollection<string> DetectedGamesHistory { get; } = new();



    public bool HasNoDetectedGames => DetectedGamesHistory.Count == 0;



    public string ActiveGameStatusText => IsGamingActive



        ? $"🟢 En ejecución: {ActiveGameName}"



        : (DetectedGamesHistory.Count > 0 ? $"🎮 {DetectedGamesHistory.Count} juego(s) reconocido(s)" : "Sin juegos activos");



    public string NewCustomGameName



    {



        get => _newCustomGameName;



        set => Set(ref _newCustomGameName, value);



    }



    public bool EcoCapCpuBoostEnabled



    {



        get => _config.EcoCapCpuBoostEnabled;



        set { _config.EcoCapCpuBoostEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool EcoScreenTimeoutEnabled



    {



        get => _config.EcoScreenTimeoutEnabled;



        set { _config.EcoScreenTimeoutEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int EcoScreenTimeoutMinutes



    {



        get => _config.EcoScreenTimeoutMinutes;



        set { _config.EcoScreenTimeoutMinutes = Math.Clamp(value, 1, 120); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool BatteryCriticalActionEnabled



    {



        get => _config.BatteryCriticalActionEnabled;



        set { _config.BatteryCriticalActionEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string BatteryCriticalAction



    {



        get => _config.BatteryCriticalAction;



        set { _config.BatteryCriticalAction = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int BatteryCriticalCountdownSeconds



    {



        get => _config.BatteryCriticalCountdownSeconds;



        set { _config.BatteryCriticalCountdownSeconds = Math.Clamp(value, 5, 120); OnPropertyChanged(); _config.Save(_configPath); }



    }



    private bool _isCriticalBatteryCountdownActive;



    public bool IsCriticalBatteryCountdownActive



    {



        get => _isCriticalBatteryCountdownActive;



        set => Set(ref _isCriticalBatteryCountdownActive, value);



    }



    private int _criticalBatteryCountdownRemaining = 30;



    public int CriticalBatteryCountdownRemaining



    {



        get => _criticalBatteryCountdownRemaining;



        set => Set(ref _criticalBatteryCountdownRemaining, value);



    }



    private string _criticalBatteryWarningText = "";



    public string CriticalBatteryWarningText



    {



        get => _criticalBatteryWarningText;



        set => Set(ref _criticalBatteryWarningText, value);



    }



public RelayCommand CancelCriticalBatteryCommand { get; private set; } = null!;



    public bool ScreenAudioKeepAliveEnabled



    {



        get => _config.ScreenAudioKeepAliveEnabled;



        set { _config.ScreenAudioKeepAliveEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool InactivitySleepTimerEnabled



    {



        get => _config.InactivitySleepTimerEnabled;



        set { _config.InactivitySleepTimerEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int InactivitySleepTimerMinutes



    {



        get => _config.InactivitySleepTimerMinutes;



        set { _config.InactivitySleepTimerMinutes = Math.Clamp(value, 1, 1440); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public string InactivitySleepAction



    {



        get => _config.InactivitySleepAction;



        set { _config.InactivitySleepAction = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    private bool _isSleepTimerCountdownActive;



    public bool IsSleepTimerCountdownActive



    {



        get => _isSleepTimerCountdownActive;



        set => Set(ref _isSleepTimerCountdownActive, value);



    }



    private int _sleepTimerCountdownRemaining = 30;



    public int SleepTimerCountdownRemaining



    {



        get => _sleepTimerCountdownRemaining;



        set => Set(ref _sleepTimerCountdownRemaining, value);



    }



    private string _sleepTimerWarningText = "";



    public string SleepTimerWarningText



    {



        get => _sleepTimerWarningText;



        set => Set(ref _sleepTimerWarningText, value);



    }



    public RelayCommand CancelSleepTimerCommand { get; private set; } = null!;



    public bool AutoDropToBalancedOnLowUsage



    {



        get => _config.AutoDropToBalancedOnLowUsage;



        set { _config.AutoDropToBalancedOnLowUsage = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool WeatherAlertsEnabled



    {



        get => _config.WeatherAlertsEnabled;



        set



        {



            if (_config.WeatherAlertsEnabled != value)



            {



                _config.WeatherAlertsEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                if (value) _weatherService.Start(_config);



                else _weatherService.Stop();



            }



        }



    }



    public double WeatherLatitude



    {



        get => _config.WeatherLatitude;



        set { _config.WeatherLatitude = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public double WeatherLongitude



    {



        get => _config.WeatherLongitude;



        set { _config.WeatherLongitude = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool StormAutoEcoEnabled



    {



        get => _config.StormAutoEcoEnabled;



        set { _config.StormAutoEcoEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    private string _weatherBadgeText = "☀️ Clima Despejado";



    public string WeatherBadgeText



    {



        get => _weatherBadgeText;



        set => Set(ref _weatherBadgeText, value);



    }



    private string _weatherDescription = "Cielo despejado sin riesgo de tormentas";



    public string WeatherDescription



    {



        get => _weatherDescription;



        set => Set(ref _weatherDescription, value);



    }



    private bool _isStormActive;



    public bool IsStormActive



    {



        get => _isStormActive;



        set => Set(ref _isStormActive, value);



    }



    public string ManualWeatherCondition
    {
        get => _config.ManualWeatherCondition ?? "Auto";
        set
        {
            if (_config.ManualWeatherCondition != value)
            {
                _config.ManualWeatherCondition = string.IsNullOrWhiteSpace(value) ? "Auto" : value;
                _config.Save(_configPath);
                OnPropertyChanged();
                SyncEffectiveWeatherUI();
            }
        }
    }

    private void SyncEffectiveWeatherUI()
    {
        var effective = WeatherAlertService.GetEffectiveWeather(_config, _weatherService?.CurrentWeather);
        WeatherBadgeText = effective.BadgeText;
        WeatherDescription = effective.Description;
        IsStormActive = effective.IsStorm;
    }

    public RelayCommand RefreshWeatherCommand { get; private set; } = null!;
    public RelayCommand SetWeatherConditionCommand { get; private set; } = null!;



    public float BatteryCriticalPercent



    {



        get => _config.BatteryCriticalPercent;



        set { _config.BatteryCriticalPercent = Math.Clamp(value, 5f, 50f); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool IdlePowerSaveEnabled



    {



        get => _config.IdlePowerSaveEnabled;



        set { _config.IdlePowerSaveEnabled = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int IdleMinutesThreshold



    {



        get => _config.IdleMinutesThreshold;



        set { _config.IdleMinutesThreshold = Math.Clamp(value, 1, 120); OnPropertyChanged(); _config.Save(_configPath); }



    }



    public int IdleTargetHz



    {



        get => _config.IdleTargetHz;



        set { _config.IdleTargetHz = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public bool IdleSwitchToEcoPlan



    {



        get => _config.IdleSwitchToEcoPlan;



        set { _config.IdleSwitchToEcoPlan = value; OnPropertyChanged(); _config.Save(_configPath); }



    }



    public List<int> SupportedRefreshRates => DisplayRefreshService.GetSupportedRefreshRates();



    public bool RtssOsdEnabled



    {



        get => _config.RtssOsdEnabled;



        set



        {



            if (_config.RtssOsdEnabled != value)



            {



                _config.RtssOsdEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                if (!value) _rtss.ClearOsd();



                else TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssVerticalLayout



    {



        get => _config.RtssVerticalLayout;



        set



        {



            if (_config.RtssVerticalLayout != value)



            {



                _config.RtssVerticalLayout = value;



                if (!_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                OnPropertyChanged(nameof(RtssHorizontalLayout));



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssHorizontalLayout



    {



        get => !_config.RtssVerticalLayout;



        set



        {



            if (value) RtssVerticalLayout = false;



            else RtssVerticalLayout = true;



        }



    }



    public bool RtssShowTotalWatts



    {



        get => _config.RtssShowTotalWatts;



        set



        {



            if (_config.RtssShowTotalWatts != value)



            {



                _config.RtssShowTotalWatts = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssShowGpu



    {



        get => _config.RtssShowGpu;



        set



        {



            if (_config.RtssShowGpu != value)



            {



                _config.RtssShowGpu = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssShowCpu



    {



        get => _config.RtssShowCpu;



        set



        {



            if (_config.RtssShowCpu != value)



            {



                _config.RtssShowCpu = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssShowTemperatures



    {



        get => _config.RtssShowTemperatures;



        set



        {



            if (_config.RtssShowTemperatures != value)



            {



                _config.RtssShowTemperatures = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssShowBasal



    {



        get => _config.RtssShowBasal;



        set



        {



            if (_config.RtssShowBasal != value)



            {



                _config.RtssShowBasal = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool ShowFpsInOsd



    {



        get => _config.ShowFpsInOsd;



        set



        {



            if (_config.ShowFpsInOsd != value)



            {



                _config.ShowFpsInOsd = value;



                if (value && !_config.RtssOsdEnabled)



                {



                    _config.RtssOsdEnabled = true;



                    OnPropertyChanged(nameof(RtssOsdEnabled));



                }



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public bool RtssCustomFormatEnabled



    {



        get => _config.RtssCustomFormatEnabled;



        set



        {



            if (_config.RtssCustomFormatEnabled != value)



            {



                _config.RtssCustomFormatEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    public string RtssCustomFormat



    {



        get => _config.RtssCustomFormat;



        set



        {



            if (_config.RtssCustomFormat != value)



            {



                _config.RtssCustomFormat = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                TriggerRtssUpdate();



                UpdateRtssPreview();



            }



        }



    }



    private string _rtssPreviewText = "";



    public string RtssPreviewText



    {



        get => _rtssPreviewText;



        private set { _rtssPreviewText = value; OnPropertyChanged(); }



    }



    public void UpdateRtssPreview()



    {



        var metrics = _rtss.CurrentGamingMetrics;



        if (!metrics.IsActive)



        {



            float simWatts = _totalWatts > 0 ? _totalWatts : 65.5f;



            metrics = new GamingMetrics(true, "Juego3D.exe", 60f, 60f / Math.Max(1f, simWatts), 0.016f, 915f);



        }



        float sampleWatts = _totalWatts > 0 ? _totalWatts : 65.5f;



        float? sampleCpu = _lastSnapshot.CpuWatts ?? 18.2f;



        float? sampleGpu = _lastSnapshot.GpuWatts ?? 9.0f;



        float? sampleCpuTemp = _lastSnapshot.CpuTempC ?? 45.0f;



        float? sampleGpuTemp = _lastSnapshot.GpuTempC ?? 52.0f;



        float? sampleBasal = _lastSnapshot.BasalWatts > 0 ? _lastSnapshot.BasalWatts : 14.5f;



        string osdRaw = RtssService.BuildOsdText(



            sampleWatts,



            sampleCpu,



            sampleGpu,



            sampleCpuTemp,



            sampleGpuTemp,



            sampleBasal,



            metrics,



            _config);



        RtssPreviewText = RtssService.StripRtssTags(osdRaw);



    }



    private void TriggerRtssUpdate(bool force = false)



    {



        if (!_config.RtssOsdEnabled && !force) return;



        float sampleWatts = _totalWatts > 0 ? _totalWatts : 65.5f;



        float? sampleCpu = _lastSnapshot.CpuWatts;



        float? sampleGpu = _lastSnapshot.GpuWatts;



        float? sampleCpuTemp = _lastSnapshot.CpuTempC;



        float? sampleGpuTemp = _lastSnapshot.GpuTempC;



        float? sampleBasal = _lastSnapshot.BasalWatts > 0 ? _lastSnapshot.BasalWatts : null;



        _rtss.UpdateOsd(sampleWatts, sampleCpu, sampleGpu, sampleCpuTemp, sampleGpuTemp, sampleBasal, _config);



    }



    private float _currentFps;



    public float CurrentFps



    {



        get => _currentFps;



        private set => Set(ref _currentFps, value);



    }



    private float _fpsPerWatt;



    public float FpsPerWatt



    {



        get => _fpsPerWatt;



        private set => Set(ref _fpsPerWatt, value);



    }



    private float _joulesPerFrame;



    public float JoulesPerFrame



    {



        get => _joulesPerFrame;



        private set => Set(ref _joulesPerFrame, value);



    }



    private float _fpsPerKilowatt;



    public float FpsPerKilowatt



    {



        get => _fpsPerKilowatt;



        private set => Set(ref _fpsPerKilowatt, value);



    }



    private bool _isGamingActive;



    public bool IsGamingActive



    {



        get => _isGamingActive;



        private set



        {



            if (Set(ref _isGamingActive, value))



            {



                OnPropertyChanged(nameof(IsGamingActiveVisibility));



                OnPropertyChanged(nameof(ActiveGameStatusText));



            }



        }



    }



    public Visibility IsGamingActiveVisibility => _isGamingActive ? Visibility.Visible : Visibility.Collapsed;



    private string _activeGameName = "";



    public string ActiveGameName



    {



        get => _activeGameName;



        private set => Set(ref _activeGameName, value);



    }



    private string _gamingEfficiencySummary = "";



    public string GamingEfficiencySummary



    {



        get => _gamingEfficiencySummary;



        private set => Set(ref _gamingEfficiencySummary, value);



    }



    public bool TaskbarWidgetEnabled



    {



        get => _config.TaskbarWidgetEnabled;



        set



        {



            if (_config.TaskbarWidgetEnabled != value)



            {



                _config.TaskbarWidgetEnabled = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                TaskbarWidgetToggled?.Invoke(value);



            }



        }



    }



    public string CurrentTheme



    {



        get => _config.Theme;



        set



        {



            if (_config.Theme != value)



            {



                _config.Theme = value;



                OnPropertyChanged();



                _config.Save(_configPath);



                ThemeChanged?.Invoke(value);



            }



        }



    }



    // ═════════════════════════════════════════════════════════════════════════



    // Eventos / Comandos



    // ═════════════════════════════════════════════════════════════════════════



    public event EventHandler<bool>? AlwaysOnTopChanged;



    public event Action<float>? WattsUpdated;



    public event Action<string>? ThemeChanged;



    public event Action<bool>? TaskbarWidgetToggled;



    public RelayCommand SaveSettingsCommand { get; private set; } = null!;



    public RelayCommand ExportCsvCommand { get; private set; } = null!;



    public RelayCommand SelectPeriodCommand { get; private set; } = null!;



    public RelayCommand SuspendCommand { get; private set; } = null!;



    public RelayCommand ResumeCommand { get; private set; } = null!;



    public RelayCommand ToggleOverlayCommand { get; private set; } = null!;



    public RelayCommand ToggleAlwaysOnTopCommand { get; private set; } = null!;



    public RelayCommand CleanupDbCommand { get; private set; } = null!;



    public RelayCommand ToggleBasalExpandedCommand { get; private set; } = null!;



    public RelayCommand CopyCurrentWattsCommand { get; private set; } = null!;



    public RelayCommand TestRtssCommand { get; private set; } = null!;



    public RelayCommand ClearRtssCommand { get; private set; } = null!;



    public RelayCommand CheckUpdateCommand { get; private set; } = null!;



    public RelayCommand LaunchUninstallerCommand { get; private set; } = null!;



    private bool _isGamingDetected = false;



    private bool _manualEcoOverride = false;



    private float _sessionBatteryUsedWh = 0f;



    private float _sessionBatteryChargedWh = 0f;



    private float? _prevNetBatteryPowerWatts = null;



    private DateTime _lastBatteryTick = DateTime.MinValue;



    private DateTime _lastBatterySaveTime = DateTime.MinValue;



    private bool _isIdleModeActive = false;



    private bool _isBackgroundTaskModeActive = false;



    private Guid _preBackgroundTaskSchemeGuid = Guid.Empty;



    private int _preBackgroundTaskHz = 0;



    public bool IsBackgroundTaskModeActive



    {



        get => _isBackgroundTaskModeActive;



        set { _isBackgroundTaskModeActive = value; OnPropertyChanged(); OnPropertyChanged(nameof(BackgroundTaskModeBtnText)); }



    }



    public string BackgroundTaskModeBtnText => IsBackgroundTaskModeActive ? "🤖 Tarea Activa" : "🤖 Tarea de Fondo";



    public RelayCommand ToggleBackgroundTaskModeCommand { get; private set; } = null!;



    public void ToggleBackgroundTaskMode(bool? forceState = null)



    {



        bool targetState = forceState ?? !IsBackgroundTaskModeActive;



        if (targetState)



        {



            IsBackgroundTaskModeActive = true;



            PowerPlanService.SetAwayMode(true);



            var (curGuid, _) = PowerPlanService.GetActiveScheme();



            _preBackgroundTaskSchemeGuid = curGuid;



            _preBackgroundTaskHz = DisplayRefreshService.GetCurrentRefreshRate();



            PowerPlanService.EnableEcoMode(_config);



            var rates = DisplayRefreshService.GetSupportedRefreshRates();



            int lowestHz = rates.Count > 0 ? rates[0] : 30;



            // Refresco nativo sin cambio forzado de Hz



            DisplayRefreshService.TurnOffScreen(force: true);



            ShowNotificationRequested?.Invoke(this, ("🤖 Modo Tarea de Fondo Activado",



                "Pantalla en reposo y CPU en Economizador. Tus scripts, agentes de IA o descargas corren al 100% con consumo mínimo (15W-20W).", false));



        }



        else



        {



            IsBackgroundTaskModeActive = false;



            PowerPlanService.SetAwayMode(false);



            if (_preBackgroundTaskSchemeGuid != Guid.Empty)



            {



                PowerPlanService.SetActiveScheme(_preBackgroundTaskSchemeGuid);



            }



            ShowNotificationRequested?.Invoke(this, ("🤖 Modo Tarea de Fondo Finalizado",



                $"Plan ({CurrentPowerPlanName}) restaurado.", false));



        }



    }



    private bool _isAgenticWorkflowActive = false;



    private bool _wasAgentWorking = false;



    private bool _isAgenticBannerVisible = false;



    private bool _isAgenticCompletedBanner = false;



    private DateTime _agentBannerShownTime = DateTime.MinValue;



    private string _detectedAgentName = "";



    private double _detectedAgentCpuPercent = 0.0;



    private string _agenticWorkflowStatusText = "";



    public bool IsAgenticWorkflowActive



    {



        get => _isAgenticWorkflowActive && _config.AgenticWorkflowDetectionEnabled;



        set { _isAgenticWorkflowActive = value; OnPropertyChanged(); }



    }



    public bool IsAgenticBannerVisible



    {



        get => _isAgenticBannerVisible && _config.AgenticWorkflowDetectionEnabled;



        set { _isAgenticBannerVisible = value; OnPropertyChanged(); }



    }



    public bool IsAgenticCompletedBanner



    {



        get => _isAgenticCompletedBanner;



        set { _isAgenticCompletedBanner = value; OnPropertyChanged(); }



    }



    public ObservableCollection<string> CustomAgentExecutables { get; } = new();



    private string _newCustomAgentName = "";



    public string NewCustomAgentName



    {



        get => _newCustomAgentName;



        set { _newCustomAgentName = value; OnPropertyChanged(); }



    }



    public RelayCommand DismissAgentBannerCommand { get; private set; } = null!;



    public RelayCommand AddCustomAgentCommand { get; private set; } = null!;



    public RelayCommand RemoveCustomAgentCommand { get; private set; } = null!;



    public string DetectedAgentName



    {



        get => _detectedAgentName;



        set { _detectedAgentName = value; OnPropertyChanged(); }



    }



    public double DetectedAgentCpuPercent



    {



        get => _detectedAgentCpuPercent;



        set { _detectedAgentCpuPercent = value; OnPropertyChanged(); }



    }



    public string AgenticWorkflowStatusText



    {



        get => _agenticWorkflowStatusText;



        set { _agenticWorkflowStatusText = value; OnPropertyChanged(); }



    }



    public bool AgenticWorkflowDetectionEnabled



    {



        get => _config.AgenticWorkflowDetectionEnabled;



        set { _config.AgenticWorkflowDetectionEnabled = value; _config.Save(_configPath); OnPropertyChanged(); OnPropertyChanged(nameof(IsAgenticWorkflowActive)); }



    }



    public bool AgenticPreventSleepEnabled



    {



        get => _config.AgenticPreventSleepEnabled;



        set { _config.AgenticPreventSleepEnabled = value; _config.Save(_configPath); OnPropertyChanged(); }



    }



    public bool AgenticAutoTurnOffScreenOnIdle



    {



        get => _config.AgenticAutoTurnOffScreenOnIdle;



        set { _config.AgenticAutoTurnOffScreenOnIdle = value; _config.Save(_configPath); OnPropertyChanged(); }



    }



    public int AgenticIdleScreenOffMinutes



    {



        get => _config.AgenticIdleScreenOffMinutes;



        set { _config.AgenticIdleScreenOffMinutes = Math.Clamp(value, 1, 60); _config.Save(_configPath); OnPropertyChanged(); }



    }



    public bool AgenticNotifyOnCompletion



    {



        get => _config.AgenticNotifyOnCompletion;



        set { _config.AgenticNotifyOnCompletion = value; _config.Save(_configPath); OnPropertyChanged(); }



    }



    private bool _hasTurnedOffScreenForIdle = false;







    private string? _originalPlanGuidBeforeIdle = null;



    private string _newCustomGameName = "";



    private void AttachScheduleRule(PowerPlanScheduleRule rule)
    {
        rule.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(PowerPlanScheduleRule.PlanGuid))
            {
                var match = InstalledPowerPlans.FirstOrDefault(p => p.GuidString.Equals(rule.PlanGuid, StringComparison.OrdinalIgnoreCase));
                if (match != null && rule.PlanType != match.Name)
                {
                    rule.PlanType = match.Name;
                    return;
                }
            }

            PowerPlanScheduler.ResetTracking();
            _config.PowerPlanSchedules = PowerPlanSchedules.ToList();
            _config.Save(_configPath);
        };
    }



    private void BuildCommands()



    {



        CancelCriticalBatteryCommand = new RelayCommand(() =>



        {



            IsCriticalBatteryCountdownActive = false;



            _criticalPostponedUntil = DateTime.UtcNow.AddMinutes(15);



        });



        CancelSleepTimerCommand = new RelayCommand(() =>



        {



            IsSleepTimerCountdownActive = false;



            _sleepTimerPostponedUntil = DateTime.UtcNow.AddMinutes(30);



        });



        ToggleBackgroundTaskModeCommand = new RelayCommand(() => ToggleBackgroundTaskMode());



        DismissAgentBannerCommand = new RelayCommand(() =>



        {



            IsAgenticBannerVisible = false;



        });



        AddCustomAgentCommand = new RelayCommand(() =>



        {



            if (string.IsNullOrWhiteSpace(NewCustomAgentName)) return;



            string clean = NewCustomAgentName.Trim();



            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))



                clean = clean[..^4];



            if (!CustomAgentExecutables.Contains(clean, StringComparer.OrdinalIgnoreCase))



            {



                CustomAgentExecutables.Add(clean);



                _procWatcher.CustomAgentExes.Add(clean);



                _config.CustomAgentExecutables = CustomAgentExecutables.ToList();



                _config.Save(_configPath);



            }



            NewCustomAgentName = "";



        });



        RemoveCustomAgentCommand = new RelayCommand(p =>



        {



            if (p is string agent && CustomAgentExecutables.Remove(agent))



            {



                _procWatcher.CustomAgentExes.Remove(agent);



                _config.CustomAgentExecutables = CustomAgentExecutables.ToList();



                _config.Save(_configPath);



            }



        });



        SaveSettingsCommand = new RelayCommand(() =>



        {



            _config.PowerPlanSchedules = PowerPlanSchedules.ToList();



            _config.CustomGameExecutables = CustomGameExecutables.ToList();



            _config.CustomAgentExecutables = CustomAgentExecutables.ToList();



            _config.Save(_configPath);



            LastSaveDisplay = $"Config guardada {DateTime.Now:HH:mm:ss}";



        });



        ExportCsvCommand = new RelayCommand(() =>



        {



            var dlg = new Microsoft.Win32.SaveFileDialog



            {



                Filter = "CSV|*.csv",



                FileName = $"PowerMonitor_{DateTime.Now:yyyyMMdd}.csv"



            };



            if (dlg.ShowDialog() == true)



            {



                int lastDays = SelectedPeriod == "Semana" ? 7 : SelectedPeriod == "Mes" ? 30 : 1;



                _repo.ExportCsv(dlg.FileName, lastDays, _config.GetCurrentPrice(), _config.CurrencySymbol);



                ShowNotificationRequested?.Invoke(this, ("Exportación Exitosa", $"Archivo generado en:\n{dlg.FileName}", false));



            }



        });



        SelectPeriodCommand = new RelayCommand(p =>



        {



            if (p is string period) SelectedPeriod = period;



        });



        SuspendCommand = new RelayCommand(p =>



        {



            int minutes = p is string s && int.TryParse(s, out var m) ? m : 0;



            _suspendedUntil = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : DateTime.MaxValue;



            IsSuspended = true;



            StatusDisplay = minutes > 0 ? $"Suspendido {minutes} min" : "Suspendido";



        });



        ResumeCommand = new RelayCommand(() =>



        {



            _suspendedUntil = DateTime.MinValue;



            IsSuspended = false;



            StatusDisplay = "Activo";



        });



        ToggleOverlayCommand = new RelayCommand(() => RequestToggleOverlay?.Invoke());



        ToggleAlwaysOnTopCommand = new RelayCommand(() => AlwaysOnTop = !AlwaysOnTop);



        CleanupDbCommand = new RelayCommand(() =>



        {



            int deleted = _db.CleanupOldReadings(90);



            ShowNotificationRequested?.Invoke(this, ("Mantenimiento de BD", $"Se purgaron {deleted} lecturas antiguas (>90 días) y se optimizó la base de datos.", false));



        });



        ToggleBasalExpandedCommand = new RelayCommand(() => IsBasalExpanded = !IsBasalExpanded);



        CopyCurrentWattsCommand = new RelayCommand(() =>



        {



            try



            {



                System.Windows.Clipboard.SetText($"{TotalWatts:F2} W");



                ShowNotificationRequested?.Invoke(this, ("PowerMonitor", $"Copiado al portapapeles: {TotalWatts:F2} W", false));



            }



            catch { }



        });



        TestRtssCommand = new RelayCommand(() =>



        {



            if (!_config.RtssOsdEnabled)



            {



                RtssOsdEnabled = true;



            }



            TriggerRtssUpdate(force: true);



        });



        ClearRtssCommand = new RelayCommand(() => _rtss.ClearOsd());



        CheckUpdateCommand = new RelayCommand(() =>



        {



            var dlg = new Microsoft.Win32.OpenFileDialog



            {



                Filter = "Instalador Windows Installer (*.msi)|*.msi|Todos los archivos (*.*)|*.*",



                Title = "Seleccionar paquete de actualización de PowerMonitor (.msi)"



            };



            if (dlg.ShowDialog() == true)



            {



                var res = System.Windows.MessageBox.Show(



                    $"Â¿Deseas instalar o actualizar PowerMonitor desde:\n\n{dlg.FileName}\n\nâ€¢ VersiÃ³n instalada: {AppVersionDisplay} (x64)\nâ€¢ Se actualizarÃ¡n los ejecutables en Program Files manteniendo tu configuraciÃ³n e historial.\nâ€¢ Nota: Si seleccionas un paquete de una versiÃ³n anterior (downgrade), Windows Installer bloquea la sobreescritura; deberÃ¡s desinstalar la versiÃ³n actual primero.\n\nÂ¿Deseas continuar?",



                    "Actualizar PowerMonitor",



                    System.Windows.MessageBoxButton.YesNo,



                    System.Windows.MessageBoxImage.Question);



                if (res == System.Windows.MessageBoxResult.Yes)



                {



                    try



                    {



                        var psi = new System.Diagnostics.ProcessStartInfo



                        {



                            FileName = "msiexec.exe",



                            Arguments = $"/i \"{dlg.FileName}\" /qb",



                            UseShellExecute = true



                        };



                        System.Diagnostics.Process.Start(psi);



                        System.Windows.Application.Current.Shutdown();



                    }



                    catch (Exception ex)



                    {



                        System.Windows.MessageBox.Show($"Error al ejecutar la actualización: {ex.Message}", "Error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);



                    }



                }



            }



        });



        ToggleEcoModeCommand = new RelayCommand(() =>



        {



            _manualEcoOverride = true; // Pausa automatizaciones para respetar el clic manual del usuario



            PowerPlanService.ToggleEcoMode(_config);



            var (_, name) = PowerPlanService.GetActiveScheme();



            CurrentPowerPlanName = name;



            IsEcoModeActive = PowerPlanService.IsEcoModeActive();



            _config.Save(_configPath);



            string title = IsEcoModeActive ? "🌿 Modo Eco Manual Activado" : "⚡ Rendimiento Manual Restaurado";



            string desc = IsEcoModeActive 



                ? $"Plan 'Economizador' activado manualmente ({name}). Automatizaciones en pausa."



                : $"Plan '{name}' restaurado manualmente. Automatizaciones en pausa.";



            ShowNotificationRequested?.Invoke(this, (title, desc, false));



        });



        ThrottleCurrentVampireCommand = new RelayCommand(() =>



        {



            if (!string.IsNullOrEmpty(_topProcess) && !_topProcess.Contains("Ocioso", StringComparison.OrdinalIgnoreCase))



            {



                string procName = _topProcess.Split(' ')[0];



                int throttled = ProcessPowerManager.ThrottleByName(procName);



                ShowNotificationRequested?.Invoke(this, (



                    "🌿 Proceso en Modo Eficiencia",



                    $"Se aplicó Modo EcoQoS y prioridad reducida a '{procName}' ({throttled} instancias).",



                    false));



                CanThrottleCurrentVampire = false;



                EnergyVampireNotice = $"🌿 Proceso de fondo: {_topProcess} (Modo Eficiencia EcoQoS activo).";



            }



        });



        AdjustBatteryPercentCommand = new RelayCommand(p =>



        {



            float delta = 0f;



            if (p is string s && float.TryParse(s, out var d)) delta = d;



            else if (p is float f) delta = f;



            else if (p is int i) delta = i;



            CurrentBatteryPercent = Math.Clamp(_config.CurrentBatteryPercent + delta, 0f, 100f);



        });



        SetBatteryPercentCommand = new RelayCommand(p =>



        {



            if (p is string s && float.TryParse(s, out var pct))



                CurrentBatteryPercent = pct;



            else if (p is float f)



                CurrentBatteryPercent = f;



            else if (p is int i)



                CurrentBatteryPercent = i;



        });

        SetWeatherConditionCommand = new RelayCommand(p =>
        {
            if (p is string mode && !string.IsNullOrWhiteSpace(mode))
            {
                ManualWeatherCondition = mode;
            }
        });

        RefreshWeatherCommand = new RelayCommand(_ =>
        {
            _ = Task.Run(async () =>
            {
                await _weatherService.RefreshNowAsync(_config);
                SyncEffectiveWeatherUI();
            });
        });



        SwitchPowerPlanCommand = new RelayCommand(p =>



        {



            Guid targetGuid = Guid.Empty;



            if (p is PowerSchemeInfo psi) targetGuid = psi.Guid;



            else if (p is Guid g) targetGuid = g;



            else if (p is string s && Guid.TryParse(s, out var parsed)) targetGuid = parsed;



            if (targetGuid != Guid.Empty)



            {



                _manualEcoOverride = true;



                PowerPlanService.SetScheme(targetGuid);



                var (activeGuid, name) = PowerPlanService.GetActiveScheme();



                CurrentPowerPlanName = name;



                _selectedPowerPlanGuid = activeGuid.ToString();



                OnPropertyChanged(nameof(SelectedPowerPlanGuid));



                IsEcoModeActive = PowerPlanService.IsEcoModeActive();



                _config.Save(_configPath);



            }



        });



        AddScheduleRuleCommand = new RelayCommand(p =>



        {



            var defaultScheme = InstalledPowerPlans.FirstOrDefault(s => s.Guid == PowerPlanService.GUID_BALANCED) 



                                ?? InstalledPowerPlans.FirstOrDefault();



            var defaultGuid = defaultScheme?.GuidString ?? PowerPlanService.GUID_BALANCED.ToString();



            var defaultName = defaultScheme?.Name ?? "Equilibrado";



            var rule = p as PowerPlanScheduleRule ?? new PowerPlanScheduleRule



            {



                StartTime = "12:00",



                PlanGuid = defaultGuid,



                PlanType = defaultName,



                Label = "Horario mediodía",



                TargetHz = null



            };



            AttachScheduleRule(rule);



            PowerPlanSchedules.Add(rule);



            _config.PowerPlanSchedules = PowerPlanSchedules.ToList();



            _config.Save(_configPath);



        });



        RemoveScheduleRuleCommand = new RelayCommand(p =>



        {



            if (p is PowerPlanScheduleRule rule)



            {



                PowerPlanSchedules.Remove(rule);



                _config.PowerPlanSchedules = PowerPlanSchedules.ToList();



                _config.Save(_configPath);



            }



        });



        ResetScheduledSavingsCommand = new RelayCommand(() =>



        {



            _config.ScheduledSavingsKwh = 0.0;



            OnPropertyChanged(nameof(ScheduledSavingsDisplay));



            _config.Save(_configPath);



        });



        ResumeAutoEcoCommand = new RelayCommand(() =>



        {



            _manualEcoOverride = false;



            PowerPlanScheduler.ResetTracking();



            ShowNotificationRequested?.Invoke(this, ("⚡ Modo Automático Reanudado", "El programador horario y reglas solares vuelven a controlar los planes.", false));



        });



        AddCustomGameCommand = new RelayCommand(p =>



        {



            string? name = p as string;



            if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(NewCustomGameName))



            {



                name = NewCustomGameName;



                NewCustomGameName = "";



            }



            if (!string.IsNullOrWhiteSpace(name))



            {



                name = name.Trim();



                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))



                    name += ".exe";



                if (!CustomGameExecutables.Contains(name, StringComparer.OrdinalIgnoreCase))



                {



                    CustomGameExecutables.Add(name);



                    _procWatcher.CustomGameExes.Add(name);



                    _config.CustomGameExecutables = CustomGameExecutables.ToList();



                }



            }



        });



        RemoveCustomGameCommand = new RelayCommand(p =>



        {



            if (p is string name && CustomGameExecutables.Contains(name))



            {



                CustomGameExecutables.Remove(name);



                _procWatcher.CustomGameExes.Remove(name);



                _config.CustomGameExecutables = CustomGameExecutables.ToList();



                _config.Save(_configPath);



            }



        });



        AddDetectedToCustomCommand = new RelayCommand(p =>



        {



            if (p is string g)



            {



                AddCustomGameCommand.Execute(g);



            }



        });



        LaunchUninstallerCommand = new RelayCommand(() =>



        {



            string baseDir = AppDomain.CurrentDomain.BaseDirectory;



            string uninstallerPath = System.IO.Path.Combine(baseDir, "Uninstall.exe");



            if (System.IO.File.Exists(uninstallerPath))



            {



                try



                {



                    var psi = new System.Diagnostics.ProcessStartInfo



                    {



                        FileName = uninstallerPath,



                        UseShellExecute = true



                    };



                    System.Diagnostics.Process.Start(psi);



                }



                catch { }



            }



            else



            {



                var res = System.Windows.MessageBox.Show(



                    "¿Deseas desinstalar PowerMonitor de esta computadora?",



                    "Desinstalar PowerMonitor",



                    System.Windows.MessageBoxButton.YesNo,



                    System.Windows.MessageBoxImage.Warning);



                if (res == System.Windows.MessageBoxResult.Yes)



                {



                    try



                    {



                        var psi = new System.Diagnostics.ProcessStartInfo



                        {



                            FileName = "msiexec.exe",



                            Arguments = "/x {4F2A6D3E-9B8C-4E1A-8F5D-7B2C3D4E5F6A}",



                            UseShellExecute = true



                        };



                        System.Diagnostics.Process.Start(psi);



                        System.Windows.Application.Current.Shutdown();



                    }



                    catch { }



                }



            }



        });



    }



    // ═════════════════════════════════════════════════════════════════════════



    // Loop 1s



    // ═════════════════════════════════════════════════════════════════════════



    private async void OnTick(object? sender, EventArgs e)



    {



        if (_reading) return;



        _reading = true;



        try



        {



            UptimeDisplay = TimeSpan.FromMilliseconds(Environment.TickCount64)



                                    .ToString(@"d\d\ hh\:mm\:ss");



            if (_suspendedUntil > DateTime.Now)



            {



                StatusDisplay = _suspendedUntil == DateTime.MaxValue



                    ? "Suspendido (manual)"



                    : $"Hasta {_suspendedUntil:HH:mm:ss}";



                return;



            }



            if (IsSuspended) ResumeCommand.Execute(null);



            var snap = await Task.Run(() => _reader.ReadCurrentWatts());



            _lastSnapshot = snap;



            // Track picos y valles de la sesión viva



            if (snap.TotalWatts > 0f)



            {



                _sessionMaxWatts = Math.Max(_sessionMaxWatts, snap.TotalWatts);



                if (_sessionMinWatts == float.MaxValue) _sessionMinWatts = snap.TotalWatts;



                else _sessionMinWatts = Math.Min(_sessionMinWatts, snap.TotalWatts);



            }



            // EMA suave (α=0.05) — costo no salta con picos momentáneos



            if (_samplesCount < 20)



                _emaWatts = (_emaWatts * _samplesCount + snap.TotalWatts) / ++_samplesCount;



            else



                _emaWatts = _emaWatts * 0.95f + snap.TotalWatts * 0.05f;



            // Siempre aplicamos el snapshot para que el Mini HUD flotante, widget de barra,



            // tray tooltip y ventana principal tengan telemetría en vivo sin congelarse



            ApplySnapshot(snap);



            if (!_isWindowVisible)



            {



                // Periódicamente (cada 2 min) podar la memoria de trabajo a < 25 MB mientras corre en la bandeja



                if (Environment.TickCount64 - _lastPeriodicTrimTick > 120000)



                {



                    _lastPeriodicTrimTick = Environment.TickCount64;



                    GC.Collect(1, GCCollectionMode.Forced, false, false);



                    try { EmptyWorkingSet(System.Diagnostics.Process.GetCurrentProcess().Handle); } catch { }



                }



            }



            else



            {



                // Buffer liviano en memoria y actualización de gráfica solo si la pestaña está activa y visible



                RecordRealtimePoint(snap);



            }



            // TopProcess con debounce: si la ventana o el HUD están visibles cada 3s; en tray solo si el detector de juegos está activo cada 15s



            double topProcInterval = (_isWindowVisible || _isOverlayVisible) ? 2.0 : 5.0;



            if (_isWindowVisible || _isOverlayVisible || _config.GamingModeAutoDetect)



            {



                if ((DateTime.Now - _lastTopProcessUpdate).TotalSeconds >= topProcInterval)



                {



                    (string pname, double ppct) = _procWatcher.GetTopProcess();

                    TopProcessDisplay = ppct > 1 ? $"{pname} ({ppct:F0}%)" : "Ocioso";



                    // 🤖 Detección en vivo de Flujos Agénticos (Antigravity, Claude Code, OpenCode, Cursor, etc.)



                    bool isAgentWorking = _procWatcher.IsAgenticWorkflowWorking;



                    string? agentName = _procWatcher.DetectedAgent;



                    double agentCpu = _procWatcher.DetectedAgentCpuPercent;



                    if (_config.AgenticWorkflowDetectionEnabled && !string.IsNullOrEmpty(agentName))



                    {



                        DetectedAgentName = agentName;



                        DetectedAgentCpuPercent = agentCpu;



                        if (isAgentWorking)



                        {



                            IsAgenticWorkflowActive = true;



                            AgenticWorkflowStatusText = agentCpu > 0



                                ? $"Trabajando activamente ({agentCpu:F0}% CPU) • Modo Anti-Suspensión activo."



                                : "En espera de respuesta de LLM / red • Modo Anti-Suspensión activo.";



                            // Mostrar el banner cuando inicia la actividad



                            if (!_wasAgentWorking)



                            {



                                IsAgenticBannerVisible = true;



                                IsAgenticCompletedBanner = false;



                                _agentBannerShownTime = DateTime.UtcNow;



                            }



                            else if (IsAgenticBannerVisible && !IsAgenticCompletedBanner)



                            {



                                // Auto-ocultar el mensaje tras 8 segundos para no estorbar la pantalla



                                if ((DateTime.UtcNow - _agentBannerShownTime).TotalSeconds >= 8.0)



                                {



                                    IsAgenticBannerVisible = false;



                                }



                            }



                            if (_config.AgenticPreventSleepEnabled && !_isBackgroundTaskModeActive)



                            {



                                PowerPlanService.SetAwayMode(true);



                            }



                        }



                        else



                        {



                            if (_wasAgentWorking)



                            {



                                if (!_isBackgroundTaskModeActive)



                                {



                                    PowerPlanService.SetAwayMode(false);



                                }



                                // Mostrar banner verde de finalizado durante 6 segundos y auto-ocultar



                                IsAgenticCompletedBanner = true;



                                IsAgenticBannerVisible = true;



                                _agentBannerShownTime = DateTime.UtcNow;



                                AgenticWorkflowStatusText = $"Flujo completado. {agentName} volvió a reposo.";



                                if (_config.AgenticNotifyOnCompletion)



                                {



                                    ShowNotificationRequested?.Invoke(this, ("🤖 Flujo Agéntico Finalizado",



                                        $"El agente {agentName} completó la tarea. El sistema volvió a reposo normal.", false));



                                }



                            }



                            else if (IsAgenticBannerVisible && IsAgenticCompletedBanner)



                            {



                                if ((DateTime.UtcNow - _agentBannerShownTime).TotalSeconds >= 6.0)



                                {



                                    IsAgenticBannerVisible = false;



                                }



                            }



                            IsAgenticWorkflowActive = false;



                            if (!IsAgenticBannerVisible)



                            {



                                AgenticWorkflowStatusText = "Ocioso (Listo para nuevas tareas)";



                            }



                        }



                        _wasAgentWorking = isAgentWorking;



                    }



                    else



                    {



                        if (_wasAgentWorking && !_isBackgroundTaskModeActive)



                        {



                            PowerPlanService.SetAwayMode(false);



                        }



                        _wasAgentWorking = false;



                        IsAgenticWorkflowActive = false;



                        if (IsAgenticBannerVisible && (DateTime.UtcNow - _agentBannerShownTime).TotalSeconds >= 6.0)



                        {



                            IsAgenticBannerVisible = false;



                        }



                    }



                    lock (_procWatcher.DetectedGamesHistory)



                    {



                        foreach (var g in _procWatcher.DetectedGamesHistory)



                        {



                            if (!DetectedGamesHistory.Contains(g))



                            {



                                DetectedGamesHistory.Add(g);



                                OnPropertyChanged(nameof(HasNoDetectedGames));



                                OnPropertyChanged(nameof(ActiveGameStatusText));



                            }



                        }



                    }



                    if (_config.AutoThrottleVampiresEnabled && !_isGamingActive && ppct > 15.0 && pname != "---")



                    {



                        ProcessPowerManager.ThrottleByName(pname, _config.AutoCoreAffinityEnabled);



                    }



                    _lastTopProcessUpdate = DateTime.Now;



                    if (_config.GamingModeAutoDetect)



                    {



                        string? game = _procWatcher.DetectedGame;



                        if (!string.IsNullOrEmpty(game) && !_isGamingDetected)



                        {



                            _isGamingDetected = true;



                            if (_config.GamePriorityBoostEnabled)



                            {



                                int boosted = ProcessPowerManager.BoostGameProcesses(game);



                            }



                            ShowNotificationRequested?.Invoke(this, (



                                "🎮 Modo Gaming Detectado",



                                $"Juego activo: {game}. Prioridad elevada a nivel gamer y lecturas optimizadas.",



                                false));



                        }



                        else if (string.IsNullOrEmpty(game) && _isGamingDetected)



                        {



                            _isGamingDetected = false;



                        }



                    }



                }



            }



            // Guardar en DB según intervalo configurado (respetando segundos personalizados)



            if ((DateTime.Now - _lastDbSave).TotalSeconds >= _config.GetEffectivePollingSeconds())



            {



                var reading = new PowerReading(



                    Timestamp: DateTime.Now,



                    CpuWatts: snap.CpuWatts,



                    GpuWatts: snap.GpuWatts,



                    DiskWatts: snap.DiskWatts,



                    BasalWatts: snap.BasalWatts,



                    TotalWatts: snap.TotalWatts,



                    Mode: _config.Accuracy.ToString());



                await Task.Run(() => _db.Insert(reading));



                _lastDbSave = DateTime.Now;



                LastSaveDisplay = $"DB {_lastDbSave:HH:mm:ss}";



            }



            if (_config.HourlyScheduleEnabled)



            {



                if (PowerPlanScheduler.EvaluateAndApply(_config, IsGamingActive, out string scheduledLabel))



                {



                    var (_, activeName) = PowerPlanService.GetActiveScheme();



                    CurrentPowerPlanName = activeName;



                    IsEcoModeActive = PowerPlanService.IsEcoModeActive();



                    ShowNotificationRequested?.Invoke(this, (



                        "⏰ Programador Horario de Energía",



                        $"Plan cambiado según horario: {scheduledLabel} ({activeName})",



                        false));



                }



            }



            // 🎬 Mantener pantalla despierta en Windows si hay multimedia activa o juego en curso
            bool mediaPlayingNow = _config.ScreenAudioKeepAliveEnabled && DisplayRefreshService.IsAudioOrMediaPlaying();
            bool isMediaOrGameActive = IsGamingActive || mediaPlayingNow;
            PowerPlanService.SetDisplayKeepAlive(isMediaOrGameActive);

            // 💤 Cambio automático a Plan Economizador por Inactividad (silencioso y sin tocar hercios)
            if (_config.IdlePowerSaveEnabled && !IsGamingActive)
            {
                if (mediaPlayingNow)
                {
                    if (_isIdleModeActive)
                    {
                        _isIdleModeActive = false;
                        if (!string.IsNullOrEmpty(_originalPlanGuidBeforeIdle))
                        {
                            PowerPlanService.SetActiveScheme(_originalPlanGuidBeforeIdle);
                            var (_, restoredName) = PowerPlanService.GetActiveScheme();
                            CurrentPowerPlanName = restoredName;
                            IsEcoModeActive = PowerPlanService.IsEcoModeActive();
                        }
                    }
                }
                else
                {
                    double idleSec = DisplayRefreshService.GetIdleSeconds();
                    double thresholdSec = Math.Max(1, _config.IdleMinutesThreshold) * 60.0;

                    if (idleSec >= thresholdSec && !_isIdleModeActive)
                    {
                        _isIdleModeActive = true;
                        var (curGuid, _) = PowerPlanService.GetActiveScheme();
                        _originalPlanGuidBeforeIdle = curGuid.ToString();

                        PowerPlanService.EnableEcoMode(_config);
                        var (_, ecoName) = PowerPlanService.GetActiveScheme();
                        CurrentPowerPlanName = ecoName;
                        IsEcoModeActive = true;
                    }
                    else if (_isIdleModeActive && idleSec < 2.0)
                    {
                        _isIdleModeActive = false;
                        if (!string.IsNullOrEmpty(_originalPlanGuidBeforeIdle))
                        {
                            PowerPlanService.SetActiveScheme(_originalPlanGuidBeforeIdle);
                            var (_, restoredName) = PowerPlanService.GetActiveScheme();
                            CurrentPowerPlanName = restoredName;
                            IsEcoModeActive = PowerPlanService.IsEcoModeActive();
                        }
                    }
                }
            }



            // 🌐 Detección Especial de Pestaña Vacía (about:blank) o Pantalla en Negro



            // Si el usuario deja la PC en about:blank o pantalla en negro, se aplica ahorro rápido (bajar Hz y plan Eco)



            // y se suspende la pantalla de inmediato tras breve inactividad si no se toca nada.



            if (_config.EcoScreenTimeoutEnabled && !IsGamingActive)



            {



                if (mediaPlayingNow)



                {



                    // Video o música activa: Mantener la pantalla encendida siempre



                    _hasTurnedOffScreenForIdle = false;



                }



                else



                {



                    double idleSec = DisplayRefreshService.GetIdleSeconds();



                    double screenTimeoutSec = Math.Max(1, _config.EcoScreenTimeoutMinutes) * 60.0;



                    if (idleSec >= screenTimeoutSec && !_hasTurnedOffScreenForIdle)



                    {



                        _hasTurnedOffScreenForIdle = true;



                        DisplayRefreshService.TurnOffScreen(force: false);



                    }



                    else if (idleSec < 2.0)
                    {
                        _hasTurnedOffScreenForIdle = false;
                        PowerMonitor.Services.DisplayRefreshService.IsScreenOff = false;
                    }



                }



            }



            // 💤 Temporizador de Inactividad Prolongada (Sleep Timer Silencioso)



            if (_config.InactivitySleepTimerEnabled && !IsGamingActive)



            {



                if (DateTime.UtcNow > _sleepTimerPostponedUntil)



                {



                    double idleSec = DisplayRefreshService.GetIdleSeconds();



                    double sleepTimerSec = Math.Max(5, _config.InactivitySleepTimerMinutes) * 60.0;



                    if (idleSec >= sleepTimerSec)



                    {



                        if (!IsSleepTimerCountdownActive)



                        {



                            IsSleepTimerCountdownActive = true;



                            SleepTimerCountdownRemaining = Math.Max(5, _config.InactivitySleepCountdownSeconds);



                            string accionStr = _config.InactivitySleepAction == "Shutdown" ? "apagará" : (_config.InactivitySleepAction == "Hibernate" ? "hibernará" : "suspenderá");



                            SleepTimerWarningText = $"💤 PC INACTIVA ({idleSec / 60:F0} min). El equipo se {accionStr} en {SleepTimerCountdownRemaining}s para ahorrar energía.";



                        }



                        else



                        {



                            SleepTimerCountdownRemaining--;



                            string accionStr = _config.InactivitySleepAction == "Shutdown" ? "apagará" : (_config.InactivitySleepAction == "Hibernate" ? "hibernará" : "suspenderá");



                            SleepTimerWarningText = $"💤 PC INACTIVA ({idleSec / 60:F0} min). El equipo se {accionStr} en {SleepTimerCountdownRemaining}s para ahorrar energía.";



                            if (SleepTimerCountdownRemaining <= 0)



                            {



                                IsSleepTimerCountdownActive = false;



                                _sleepTimerPostponedUntil = DateTime.UtcNow.AddMinutes(30);



                                if (_config.InactivitySleepAction == "Shutdown")



                                {



                                    PowerPlanService.ShutdownSystem();



                                }



                                else if (_config.InactivitySleepAction == "Hibernate")



                                {



                                    PowerPlanService.HibernateSystem();



                                }



                                else



                                {



                                    PowerPlanService.SuspendSystem();



                                }



                            }



                        }



                    }



                    else if (IsSleepTimerCountdownActive && idleSec < 2.0)



                    {



                        IsSleepTimerCountdownActive = false;



                    }



                }



            }



            else if (IsSleepTimerCountdownActive)



            {



                IsSleepTimerCountdownActive = false;



            }



            // 🛡️ Batería Crítica: Cuenta regresiva visual con opción de cancelar antes de suspender



            if (_config.BatteryCriticalActionEnabled && _config.CurrentBatteryPercent <= _config.BatteryCriticalPercent)



            {



                if (DateTime.UtcNow > _criticalPostponedUntil)



                {



                    if (!IsCriticalBatteryCountdownActive)



                    {



                        IsCriticalBatteryCountdownActive = true;



                        CriticalBatteryCountdownRemaining = Math.Max(5, _config.BatteryCriticalCountdownSeconds);



                        string accionStr = _config.BatteryCriticalAction == "Hibernate" ? "hibernará" : "suspenderá";



                        CriticalBatteryWarningText = $"⚠️ BATERÍA CRÍTICA ({_config.CurrentBatteryPercent:F0}%). El equipo se {accionStr} en {CriticalBatteryCountdownRemaining}s para proteger las celdas.";



                    }



                    else



                    {



                        CriticalBatteryCountdownRemaining--;



                        string accionStr = _config.BatteryCriticalAction == "Hibernate" ? "hibernará" : "suspenderá";



                        CriticalBatteryWarningText = $"⚠️ BATERÍA CRÍTICA ({_config.CurrentBatteryPercent:F0}%). El equipo se {accionStr} en {CriticalBatteryCountdownRemaining}s para proteger las celdas.";



                        if (CriticalBatteryCountdownRemaining <= 0)



                        {



                            IsCriticalBatteryCountdownActive = false;



                            _criticalPostponedUntil = DateTime.UtcNow.AddMinutes(5);



                            if (_config.BatteryCriticalAction == "Hibernate")



                            {



                                PowerPlanService.HibernateSystem();



                            }



                            else



                            {



                                PowerPlanService.SuspendSystem();



                            }



                        }



                    }



                }



            }



            else



            {



                if (IsCriticalBatteryCountdownActive)



                {



                    IsCriticalBatteryCountdownActive = false;



                }



            }



            // 🎬 Detección inteligente de Series / Películas / Uso Ligero -> Bajar a Equilibrado



            if (_config.AutoDropToBalancedOnLowUsage && !IsGamingActive)



            {



                bool isMedia = _procWatcher.IsMediaActive;



                bool isLightUsage = snap.TotalWatts < 65f && (snap.CpuWatts ?? 0f) < 30f;



                if (isMedia || isLightUsage)



                {



                    var (curGuid, _) = PowerPlanService.GetActiveScheme();



                    if (curGuid == PowerPlanService.GUID_HIGH_PERF || curGuid == PowerPlanService.GUID_ULTIMATE_PERF)



                    {



                        _previousHighPerfPlanGuid = curGuid.ToString();



                        PowerPlanService.SetScheme(PowerPlanService.GUID_BALANCED);



                        var (_, newName) = PowerPlanService.GetActiveScheme();



                        CurrentPowerPlanName = newName;



                    }



                }



                else if (!string.IsNullOrEmpty(_previousHighPerfPlanGuid))



                {



                    PowerPlanService.SetScheme(_previousHighPerfPlanGuid);



                    _previousHighPerfPlanGuid = "";



                    var (_, restoredName) = PowerPlanService.GetActiveScheme();



                    CurrentPowerPlanName = restoredName;



                }



            }



            else if (IsGamingActive && !string.IsNullOrEmpty(_previousHighPerfPlanGuid))



            {



                PowerPlanService.SetScheme(_previousHighPerfPlanGuid);



                _previousHighPerfPlanGuid = "";



                var (_, restoredName) = PowerPlanService.GetActiveScheme();



                CurrentPowerPlanName = restoredName;



            }



            CheckAlert(snap.TotalWatts);



            CheckTempAlert(snap.CpuTempC, snap.GpuTempC);



            var gm = _rtss.CurrentGamingMetrics;



            CurrentFps = gm.Fps;



            FpsPerWatt = gm.FpsPerWatt;



            JoulesPerFrame = gm.JoulesPerFrame;



            FpsPerKilowatt = gm.FpsPerKilowatt;



            string? watcherGame = _procWatcher.DetectedGame;



            bool isGameNow = gm.IsActive || !string.IsNullOrEmpty(watcherGame);



            IsGamingActive = isGameNow;



            string currentGame = gm.IsActive ? gm.GameName : (watcherGame ?? "");



            ActiveGameName = currentGame;



            if (!string.IsNullOrEmpty(currentGame))



            {



                _procWatcher.RegisterDetectedGame(currentGame);



                if (!DetectedGamesHistory.Contains(currentGame))



                {



                    DetectedGamesHistory.Add(currentGame);



                    OnPropertyChanged(nameof(HasNoDetectedGames));



                    OnPropertyChanged(nameof(ActiveGameStatusText));



                }



            }



            GamingEfficiencySummary = gm.IsActive && gm.Fps > 0



                ? $"{gm.Fps:F0} FPS • {gm.FpsPerWatt:F2} Frames/W"



                : (!string.IsNullOrEmpty(ActiveGameName) ? $"🎮 {ActiveGameName}" : "");



            if (_config.RtssOsdEnabled)



            {



                if (_config.RtssShowOnlyInGame && !isGameNow)



                {



                    _rtss.ClearOsd();



                }



                else



                {



                    _rtss.UpdateOsd(snap.TotalWatts, snap.CpuWatts, snap.GpuWatts, snap.CpuTempC, snap.GpuTempC, snap.BasalWatts, _config);



                }



            }



            if (_isWindowVisible)



            {



                UpdateRtssPreview();



            }



            float cost = (_emaWatts / 1000f * 24f * 30f) * _config.GetCurrentPrice();



            float wallW = snap.TotalWatts * _config.GetPsuFactor();



            _discord.Update(



                snap.TotalWatts,



                snap.CpuWatts,



                snap.GpuWatts,



                cost,



                snap.CpuTempC,



                snap.GpuTempC,



                snap.BasalWatts,



                wallW,



                IsGamingActive ? ActiveGameName : null,



                IsGamingActive ? CurrentFps : 0f,



                IsGamingActive ? FpsPerWatt : 0f,



                snap.CpuModelName,
                snap.GpuModelName,
                _config.SolarEnabled ? _lastSolarSnapshot?.BatteryPercentValue : null,
                _config.SolarEnabled ? _lastSolarSnapshot?.LiveInverterPvWatts : null,
                _config.SolarEnabled ? _lastSolarSnapshot?.AutonomyDisplay : null);



            // Acumular ahorro energético durante horarios programados en Modo Eco



            if (IsEcoModeActive && _config.HourlyScheduleEnabled)



            {



                if (snap.TotalWatts < 75f)



                {



                    double diffW = 75.0 - snap.TotalWatts;



                    _config.ScheduledSavingsKwh += (diffW / 3600.0) / 1000.0;



                    OnPropertyChanged(nameof(ScheduledSavingsDisplay));



                }



            }



            WattsUpdated?.Invoke(snap.TotalWatts);



        }



        finally { _reading = false; }



    }



    [System.Runtime.InteropServices.DllImport("psapi.dll")]



    private static extern int EmptyWorkingSet(IntPtr hwProcess);



    private long _lastPeriodicTrimTick = 0;



    public void SetWindowVisibility(bool isVisible)



    {



        _isWindowVisible = isVisible;



        if (isVisible)



        {



            ApplySnapshot(_lastSnapshot);



            (string pname, double ppct) = _procWatcher.GetTopProcess();



            TopProcessDisplay = ppct > 1 ? $"{pname} ({ppct:F0}%)" : "Ocioso";



        }



    }



    private void ApplySnapshot(in SensorSnapshot s)



    {



        TotalWatts = s.TotalWatts;



        CpuDisplay = s.CpuWatts.HasValue ? $"{s.CpuWatts.Value:F2} W" : "N/D";



        CpuTempDisplay = s.CpuTempC.HasValue ? $"{s.CpuTempC.Value:F0}°C" : "N/D";



        DiskDisplay = $"{s.DiskWatts:F2} W";



        BasalDisplay = $"{s.BasalWatts:F2} W";



        GpuDisplay = s.GpuIncludedInCpu ? "En CPU (RAPL)"



                          : s.GpuWatts.HasValue ? $"{s.GpuWatts.Value:F2} W" : "N/D";



        GpuTempDisplay = s.GpuIncludedInCpu ? "En CPU"



                          : s.GpuTempC.HasValue ? $"{s.GpuTempC.Value:F0}°C" : "N/D";



        BasalDetail = s.BasalDetail;



        OnPropertyChanged(nameof(DramDisplay));



        OnPropertyChanged(nameof(MotherboardDisplay));



        OnPropertyChanged(nameof(FansDisplay));



        OnPropertyChanged(nameof(UsbDisplay));



        OnPropertyChanged(nameof(MiscDisplay));



        OnPropertyChanged(nameof(MonitorDisplay));



        OnPropertyChanged(nameof(HasMonitorInBasal));



        OnPropertyChanged(nameof(BasalTooltip));



        RefreshCost();



        var (activeGuid, activePlanName) = PowerPlanService.GetActiveScheme();



        CurrentPowerPlanName = activePlanName;



        string activeGuidStr = activeGuid.ToString();



        if (_selectedPowerPlanGuid != activeGuidStr)



        {



            _selectedPowerPlanGuid = activeGuidStr;



            OnPropertyChanged(nameof(SelectedPowerPlanGuid));



        }



        IsEcoModeActive = PowerPlanService.IsEcoModeActive();



        if (!_manualEcoOverride && _config.AutoEcoSolarEnabled)



        {



            bool isGaming = _isGamingDetected || !string.IsNullOrEmpty(_procWatcher.DetectedGame);



            if (isGaming)



            {



                if (IsEcoModeActive)



                {



                    PowerPlanService.DisableEcoMode(_config);



                    var (_, restored) = PowerPlanService.GetActiveScheme();



                    CurrentPowerPlanName = restored;



                    IsEcoModeActive = false;



                }



            }



            else if (_config.SolarEnabled && _config.IsSolarHoursNow())



            {



                if (IsEcoModeActive && !string.IsNullOrEmpty(_config.PreviousPowerSchemeGuid))



                {



                    PowerPlanService.DisableEcoMode(_config);



                    var (_, restored) = PowerPlanService.GetActiveScheme();



                    CurrentPowerPlanName = restored;



                    IsEcoModeActive = false;



                }



            }



            else



            {



                // De noche o a batería: activar Economizador para máxima conservación de batería



                if (!IsEcoModeActive)



                {



                    PowerPlanService.EnableEcoMode(_config);



                    var (_, ecoName) = PowerPlanService.GetActiveScheme();



                    CurrentPowerPlanName = ecoName;



                    IsEcoModeActive = true;



                }



            }



        }



        // Detección de vampiros de energía en segundo plano



        if (IsEcoModeActive || (_config.SolarEnabled && !_config.IsSolarHoursNow()))



        {



            if (!string.IsNullOrEmpty(_topProcess) && !_topProcess.Contains("Ocioso", StringComparison.OrdinalIgnoreCase) && !_topProcess.Contains("---"))



            {



                string procName = _topProcess.Split(' ')[0];



                bool alreadyEco = ProcessPowerManager.IsProcessNameEcoQoS(procName);



                if (alreadyEco)



                {



                    EnergyVampireNotice = $"🌿 Proceso de fondo: {_topProcess} (Modo Eficiencia EcoQoS activo).";



                    CanThrottleCurrentVampire = false;



                }



                else



                {



                    EnergyVampireNotice = $"💡 Vampiro energético: {_topProcess} consumiendo CPU de fondo.";



                    CanThrottleCurrentVampire = true;



                }



            }



            else



            {



                EnergyVampireNotice = "";



                CanThrottleCurrentVampire = false;



            }



        }



        else



        {



            EnergyVampireNotice = "";



            CanThrottleCurrentVampire = false;



        }



        if (_config.SolarEnabled)



        {



            if (_config.IsSolarHoursNow())



            {



                if (DateTime.Today != _solarSavingsDate)
                {
                    _solarSavingsTodayKwh = 0f;
                    _solarSavingsDate = DateTime.Today;
                }

                if (_lastSolarSampleTime != DateTime.MinValue)



                {



                    double elapsedHours = (DateTime.Now - _lastSolarSampleTime).TotalHours;



                    if (elapsedHours > 0 && elapsedHours < 0.05)



                    {



                        _solarSavingsTodayKwh += (float)((s.TotalWatts * _config.GetPsuFactor() / 1000f) * elapsedHours);



                    }



                }



                _lastSolarSampleTime = DateTime.Now;



            }



            else



            {



                _lastSolarSampleTime = DateTime.Now;



            }



            DateTime now = DateTime.Now;
            DateTime prevTick = _lastBatteryTick;
            double dtSeconds = (prevTick != DateTime.MinValue) ? (now - prevTick).TotalSeconds : 1.0;
            _lastBatteryTick = now;

            // Si la PC volvió de Suspensión/Hibernación (> 5 min sin ticks), estimar recarga solar durante el reposo
            if (prevTick != DateTime.MinValue && dtSeconds >= 300.0 && !_config.InverterWifiEnabled)
            {
                var wakeWeather = WeatherAlertService.GetEffectiveWeather(_config, _weatherService?.CurrentWeather);
                float sleepDelta = SolarBatteryService.EstimateOfflineBatteryDeltaPercent(
                    _config, prevTick.ToUniversalTime(), now.ToUniversalTime(), wakeWeather.SolarGenerationFactor);
                if (sleepDelta > 0.1f)
                {
                    _config.CurrentBatteryPercent = Math.Clamp(_config.CurrentBatteryPercent + sleepDelta, 0f, 100f);
                }
            }



            // Integración en vivo: sumar energía si hay excedente solar o restar si se extrae de batería



            if (_prevNetBatteryPowerWatts.HasValue && dtSeconds > 0 && dtSeconds < 10.0)



            {



                if (_prevNetBatteryPowerWatts.Value > 0f)



                {



                    float chargedWh = (float)((_prevNetBatteryPowerWatts.Value * dtSeconds) / 3600.0);



                    float vC = Math.Max(1f, _config.BatteryVoltage);



                    float whC = _config.BatteryCapacityAh > 0 ? (vC * _config.BatteryCapacityAh) : _config.BatteryCapacityWh;



                    if (whC <= 0) whC = 1200f;



                    _config.CurrentBatteryPercent = Math.Clamp(_config.CurrentBatteryPercent + (chargedWh / whC) * 100f, 0f, 100f);



                    _sessionBatteryChargedWh += chargedWh;



                }



                else if (_prevNetBatteryPowerWatts.Value < 0f)



                {



                    float drainedWh = (float)((Math.Abs(_prevNetBatteryPowerWatts.Value) * dtSeconds) / 3600.0);



                    _sessionBatteryUsedWh += drainedWh;



                    float vD = Math.Max(1f, _config.BatteryVoltage);



                    float whD = _config.BatteryCapacityAh > 0 ? (vD * _config.BatteryCapacityAh) : _config.BatteryCapacityWh;



                    if (whD <= 0) whD = 1200f;



                    _config.CurrentBatteryPercent = Math.Clamp(_config.CurrentBatteryPercent - (drainedWh / whD) * 100f, 0f, 100f);



                }



            }



            var effectiveWeather = WeatherAlertService.GetEffectiveWeather(_config, _weatherService?.CurrentWeather);
            var solar = SolarBatteryService.Evaluate(
                _config,
                s.TotalWatts,
                _config.GetPsuFactor(),
                _solarSavingsTodayKwh,
                _sessionBatteryUsedWh,
                _sessionBatteryChargedWh,
                _inverterClient.LivePvWatts,
                _inverterClient.LiveBatteryPercent,
                effectiveWeather.SolarGenerationFactor,
                effectiveWeather.BadgeText);
            _lastSolarSnapshot = solar;



            _prevNetBatteryPowerWatts = solar.NetBatteryPowerWatts;



            SolarStatusTitle = solar.StatusTitle;



            SolarAutonomyDisplay = solar.AutonomyDisplay;



            InverterLoadDisplay = solar.InverterLoadDisplay;



            InverterLoadPercent = solar.InverterLoadPercent;



            SolarSavingsDisplay = solar.SolarSavingsDisplay;



            IsSolarActive = solar.IsSolarActive;



            BatteryUsedDisplay = solar.BatteryUsedDisplay;



            BatteryRemainingDisplay = solar.BatteryRemainingDisplay;



            BatteryChemistryNotice = solar.BatteryChemistryNotice;



            BatteryPercentValue = solar.BatteryPercentValue;



            BatteryDrainWattsDisplay = solar.IsSolarSurplus && solar.NetBatteryPowerWatts > 0f
                ? $"⚡ Carga neta: +{solar.NetBatteryPowerWatts:F0} W DC"
                : (solar.NetBatteryPowerWatts < -1f
                    ? $"⚡ Drenaje real: {Math.Abs(solar.NetBatteryPowerWatts):F0} W DC"
                    : "⚡ En reposo (0 W DC)");



            SolarBalanceDisplay = solar.SolarBalanceDisplay;



            IsSolarSurplus = solar.IsSolarSurplus;
            OnPropertyChanged(nameof(SolarAutonomyHeader));



            SolarGenerationDailyDisplay = solar.SolarGenerationDailyDisplay;



            // Persistencia periódica de la carga calculada en la batería (cada 30s)



            if ((now - _lastBatterySaveTime).TotalSeconds >= 30.0)
            {
                _lastBatterySaveTime = now;
                _config.LastBatterySavedUtc = DateTime.UtcNow;
                _config.Save(_configPath);
            }



            if (solar.IsHighDrainAlert)



            {



                if (!_solarAlertFired)



                {



                    _solarAlertFired = true;



                    ShowNotificationRequested?.Invoke(this, ("Alerta de Batería Solar", solar.AlertMessage, true));



                }



            }



            else



            {



                _solarAlertFired = false;



            }



        }



    }



    private void RefreshCost()



    {



        if (_emaWatts <= 0) return;



        float kwhMes = _emaWatts / 1000f * 24f * 30f;



        Co2Display = $"{kwhMes * _config.Co2FactorKgPerKwh:F1} kg CO₂/mes";



        AvgWattsDisplay = $"Prom: {_emaWatts:F1} W";



        if (_config.PricePerKwh <= 0f)



        {



            MonthlyCostDisplay = "Desactivado";



            IsBudgetExceeded = false;



            return;



        }



        float costoMes = _config.CalculateMonthlyCost(kwhMes);



        MonthlyCostDisplay = $"{costoMes:N0} {_config.CurrencySymbol}";



        IsBudgetExceeded = _config.MonthlyBudget.HasValue && _config.MonthlyBudget.Value > 0f && costoMes > _config.MonthlyBudget.Value;



    }



    private void CheckAlert(float watts)



    {



        if (!_config.AlertEnabled) return;



        if (watts >= _config.AlertThresholdWatts)



        {



            _alertAccumMins += 1f / 60f;



            if (!_alertFired && _alertAccumMins >= _config.AlertDurationMinutes)



            {



                _alertFired = true;



                ShowNotificationRequested?.Invoke(this, (



                    "PowerMonitor — Alerta de Consumo",



                    $"⚠ Consumo elevado sostenido: {watts:F0} W superando {_config.AlertThresholdWatts:F0} W por {_config.AlertDurationMinutes}+ min.",



                    true));



            }



        }



        else



        {



            _alertAccumMins = 0;



            _alertFired = false;



        }



    }



    private void CheckTempAlert(float? cpuTemp, float? gpuTemp)



    {



        if (!_config.TempAlertEnabled) return;



        // CPU



        if (cpuTemp.HasValue)



        {



            if (cpuTemp.Value >= _config.CpuTempAlertC)



            {



                _cpuTempAccumSec += 1f;



                if (!_cpuTempAlertFired && _cpuTempAccumSec >= _config.TempAlertDurationSec)



                {



                    _cpuTempAlertFired = true;



                    ShowNotificationRequested?.Invoke(this, (



                        "PowerMonitor — Temperatura CPU",



                        $"🌡 CPU sobrecalentada: {cpuTemp.Value:F0}°C por {_config.TempAlertDurationSec}+ s.",



                        true));



                }



            }



            else



            {



                _cpuTempAccumSec = 0f;



                _cpuTempAlertFired = false;



            }



        }



        // GPU



        if (gpuTemp.HasValue && _reader.HasDiscreteGpu)



        {



            if (gpuTemp.Value >= _config.GpuTempAlertC)



            {



                _gpuTempAccumSec += 1f;



                if (!_gpuTempAlertFired && _gpuTempAccumSec >= _config.TempAlertDurationSec)



                {



                    _gpuTempAlertFired = true;



                    ShowNotificationRequested?.Invoke(this, (



                        "PowerMonitor — Temperatura GPU",



                        $"🌡 GPU sobrecalentada: {gpuTemp.Value:F0}°C por {_config.TempAlertDurationSec}+ s.",



                        true));



                }



            }



            else



            {



                _gpuTempAccumSec = 0f;



                _gpuTempAlertFired = false;



            }



        }



    }



    // ═════════════════════════════════════════════════════════════════════════



    // Gráficos



    // ═════════════════════════════════════════════════════════════════════════



    private void BuildChartSeries()



    {



        var colTotal = SKColor.Parse("#58A6FF");



        var colCpu = SKColor.Parse("#3FB950");



        var colGpu = SKColor.Parse("#F78166");



        var colBasal = SKColor.Parse("#D29922");



        var colGrid = SKColor.Parse("#21262D");



        var colLabel = SKColor.Parse("#8B949E");



        RealtimeSeries = new ISeries[]



        {



            new LineSeries<DateTimePoint>



            {



                Name                  = "Total",



                Values                = _rtTotal,



                Fill                  = new SolidColorPaint(colTotal.WithAlpha(25)),



                Stroke                = new SolidColorPaint(colTotal) { StrokeThickness = 2 },



                GeometrySize          = 0,



                AnimationsSpeed       = TimeSpan.Zero,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



            new LineSeries<DateTimePoint>



            {



                Name                  = "CPU",



                Values                = _rtCpu,



                Fill                  = null,



                Stroke                = new SolidColorPaint(colCpu) { StrokeThickness = 2f },



                GeometrySize          = 0,



                AnimationsSpeed       = TimeSpan.Zero,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



            new LineSeries<DateTimePoint>



            {



                Name                  = "GPU",



                Values                = _rtGpu,



                Fill                  = null,



                Stroke                = new SolidColorPaint(colGpu) { StrokeThickness = 2f },



                GeometrySize          = 0,



                AnimationsSpeed       = TimeSpan.Zero,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



            new LineSeries<DateTimePoint>



            {



                Name                  = "Basal",



                Values                = _rtBasal,



                Fill                  = null,



                Stroke                = new SolidColorPaint(colBasal) { StrokeThickness = 1.5f },



                GeometrySize          = 0,



                AnimationsSpeed       = TimeSpan.Zero,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



        };



        RealtimeXAxes = new Axis[]



        {



            new DateTimeAxis(TimeSpan.FromSeconds(10), d => d.ToString("HH:mm:ss"))



            {



                LabelsPaint     = new SolidColorPaint(colLabel),



                TextSize        = 10,



                SeparatorsPaint = new SolidColorPaint(colGrid),



            }



        };



        RealtimeYAxes = new Axis[]



        {



            new Axis



            {



                Name            = "W",



                MinLimit        = 0,



                LabelsPaint     = new SolidColorPaint(colLabel),



                TextSize        = 10,



                SeparatorsPaint = new SolidColorPaint(colGrid),



                Labeler         = v => $"{v:F0} W",



            }



        };



        HistoricalSeries = new ISeries[]



        {



            new LineSeries<DateTimePoint>



            {



                Name                  = "Promedio",



                Values                = _histAvg,



                LineSmoothness        = 0, // Recta sin overshoot ni valles artificiales



                Fill                  = new SolidColorPaint(colTotal.WithAlpha(20)),



                Stroke                = new SolidColorPaint(colTotal) { StrokeThickness = 2 },



                GeometrySize          = 6,



                GeometryFill          = new SolidColorPaint(colTotal),



                GeometryStroke        = null,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



            new LineSeries<DateTimePoint>



            {



                Name                  = "Mínimo",



                Values                = _histMin,



                LineSmoothness        = 0,



                Fill                  = null,



                Stroke                = new SolidColorPaint(colCpu) { StrokeThickness = 1.5f },



                GeometrySize          = 4,



                GeometryFill          = new SolidColorPaint(colCpu),



                GeometryStroke        = null,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



            new LineSeries<DateTimePoint>



            {



                Name                  = "Máximo",



                Values                = _histMax,



                LineSmoothness        = 0,



                Fill                  = null,



                Stroke                = new SolidColorPaint(colGpu) { StrokeThickness = 1.5f },



                GeometrySize          = 4,



                GeometryFill          = new SolidColorPaint(colGpu),



                GeometryStroke        = null,



                YToolTipLabelFormatter = point => $"{point.Coordinate.PrimaryValue:F2} W",



            },



        };



        HistoricalXAxes = new Axis[]



        {



            new DateTimeAxis(TimeSpan.FromHours(1), d => d.ToString("HH:mm"))



            {



                LabelsPaint     = new SolidColorPaint(colLabel),



                TextSize        = 10,



                SeparatorsPaint = new SolidColorPaint(colGrid),



            }



        };



        HistoricalYAxes = new Axis[]



        {



            new Axis



            {



                MinLimit        = 0,



                LabelsPaint     = new SolidColorPaint(colLabel),



                TextSize        = 10,



                SeparatorsPaint = new SolidColorPaint(colGrid),



                Labeler         = v => $"{v:F0} W",



            }



        };



    }



    private void RecordRealtimePoint(in SensorSnapshot s)
    {
        var now = DateTime.Now;
        var cutoff = now.AddSeconds(-120);
        _rtBuffer.RemoveAll(p => p.Time < cutoff);
        if (_rtBuffer.Count >= RT_MAX) _rtBuffer.RemoveAt(0);
        _rtBuffer.Add((now, s.TotalWatts, s.CpuWatts, s.GpuWatts, s.BasalWatts));

        if (_config.ShowRealtimePanel && _isWindowVisible && _currentTab == "Tiempo Real")
        {
            UpdateRealtimeChart(s);
        }
    }

    private void SyncRealtimeChartFromBuffer()
    {
        var cutoff = DateTime.Now.AddSeconds(-120);
        _rtBuffer.RemoveAll(p => p.Time < cutoff);

        _rtTotal.Clear();
        _rtCpu.Clear();
        _rtGpu.Clear();
        _rtBasal.Clear();

        foreach (var (t, total, cpu, gpu, basal) in _rtBuffer)
        {
            if (t >= cutoff)
            {
                _rtTotal.Add(new DateTimePoint(t, total));
                _rtCpu.Add(new DateTimePoint(t, cpu ?? 0f));
                _rtGpu.Add(new DateTimePoint(t, gpu ?? 0f));
                _rtBasal.Add(new DateTimePoint(t, basal));
            }
        }

        if (_rtTotal.Count > 0 && RealtimeYAxes.Length > 0)
        {
            float maxVisible = (float)_rtTotal.Max(p => p.Value ?? 0.0);
            RealtimeYAxes[0].MaxLimit = Math.Max(120f, maxVisible * 1.25f);
        }
    }

    private void UpdateRealtimeChart(in SensorSnapshot s)
    {
        var now = DateTime.Now;
        var cutoff = now.AddSeconds(-120);

        void AddOrReuse(ObservableCollection<DateTimePoint> col, float? v)
        {
            while (col.Count > 0 && col[0].DateTime < cutoff)
            {
                col.RemoveAt(0);
            }

            if (col.Count >= RT_MAX)
            {
                col.RemoveAt(0);
            }

            col.Add(new DateTimePoint(now, v ?? 0f));
        }

        AddOrReuse(_rtTotal, s.TotalWatts);
        AddOrReuse(_rtCpu, s.CpuWatts);
        AddOrReuse(_rtGpu, s.GpuWatts);
        AddOrReuse(_rtBasal, s.BasalWatts);



        if (_rtTotal.Count > 0 && RealtimeYAxes.Length > 0)



        {



            float maxVisible = (float)_rtTotal.Max(p => p.Value ?? 0.0);



            RealtimeYAxes[0].MaxLimit = Math.Max(120f, maxVisible * 1.25f);



        }



    }



    private void LoadHistoricalChart(string period, bool force = false)



    {



        bool sameRecent = _lastLoadedPeriod == period &&



                          (DateTime.Now - _lastHistoryLoad).TotalMinutes < 5;



        if (!force && sameRecent) return;



        _lastLoadedPeriod = period;



        _lastHistoryLoad = DateTime.Now;



        var data = period switch



        {



            "Semana" => _repo.GetWeekChart(),



            "Mes" => _repo.GetMonthChart(),



            "Año" => _repo.GetYearChart(),



            _ => _repo.GetTodayChart()



        };



        var stats = period switch



        {



            "Semana" => _repo.GetWeekStats(),



            "Mes" => _repo.GetMonthStats(),



            "Año" => _repo.GetYearStats(),



            _ => _repo.GetTodayStats()



        };



        _histAvg.Clear(); _histMin.Clear(); _histMax.Clear();



        if (period == "Semana")



        {



            var dict = data.ToDictionary(p => p.Time.Date, p => p);



            for (int i = 6; i >= 0; i--)



            {



                var day = DateTime.Today.AddDays(-i);



                if (dict.TryGetValue(day, out var p))



                {



                    _histAvg.Add(new DateTimePoint(day.AddHours(12), p.AvgWatts));



                    _histMin.Add(new DateTimePoint(day.AddHours(12), p.MinWatts));



                    _histMax.Add(new DateTimePoint(day.AddHours(12), p.MaxWatts));



                }



                else if (day == DateTime.Today && _sessionMaxWatts > 0)



                {



                    _histAvg.Add(new DateTimePoint(day.AddHours(12), _emaWatts));



                    _histMin.Add(new DateTimePoint(day.AddHours(12), _sessionMinWatts < float.MaxValue ? _sessionMinWatts : _emaWatts));



                    _histMax.Add(new DateTimePoint(day.AddHours(12), _sessionMaxWatts));



                }



            }



        }



        else if (period == "Mes")



        {



            var dict = data.ToDictionary(p => p.Time.Date, p => p);



            for (int i = 29; i >= 0; i--)



            {



                var day = DateTime.Today.AddDays(-i);



                if (dict.TryGetValue(day, out var p))



                {



                    _histAvg.Add(new DateTimePoint(day.AddHours(12), p.AvgWatts));



                    _histMin.Add(new DateTimePoint(day.AddHours(12), p.MinWatts));



                    _histMax.Add(new DateTimePoint(day.AddHours(12), p.MaxWatts));



                }



                else if (day == DateTime.Today && _sessionMaxWatts > 0)



                {



                    _histAvg.Add(new DateTimePoint(day.AddHours(12), _emaWatts));



                    _histMin.Add(new DateTimePoint(day.AddHours(12), _sessionMinWatts < float.MaxValue ? _sessionMinWatts : _emaWatts));



                    _histMax.Add(new DateTimePoint(day.AddHours(12), _sessionMaxWatts));



                }



            }



        }



        else



        {



            var limitDate = period == "Hoy" ? DateTime.Today : DateTime.Today.AddDays(-365);



            foreach (var p in data)



            {



                if (p.Time < limitDate) continue;



                _histAvg.Add(new DateTimePoint(p.Time, p.AvgWatts));



                _histMin.Add(new DateTimePoint(p.Time, p.MinWatts));



                _histMax.Add(new DateTimePoint(p.Time, p.MaxWatts));



            }



        }



        if (period == "Hoy" && _sessionMaxWatts > 0)



        {



            if (_histMax.Count == 0)



            {



                _histAvg.Add(new DateTimePoint(DateTime.Now, _emaWatts));



                _histMin.Add(new DateTimePoint(DateTime.Now, _sessionMinWatts < float.MaxValue ? _sessionMinWatts : _emaWatts));



                _histMax.Add(new DateTimePoint(DateTime.Now, _sessionMaxWatts));



            }



            else if (_histMax[^1].Value < _sessionMaxWatts)



            {



                _histMax[^1].Value = _sessionMaxWatts;



            }



        }



        UpdateHistoricalXAxis(period);



        if (stats.Count > 0 || _sessionMaxWatts > 0)



        {



            float avgVal = stats.Count > 0 ? stats.AvgWatts : _emaWatts;



            float minVal = stats.Count > 0 ? stats.MinWatts : (_sessionMinWatts < float.MaxValue ? _sessionMinWatts : 0f);



            float maxVal = stats.Count > 0 ? stats.MaxWatts : _sessionMaxWatts;



            // Incorporar sesión viva si el rango histórico tiene pocas muestras o min/max colapsan



            if (_sessionMaxWatts > maxVal) maxVal = _sessionMaxWatts;



            if (_sessionMinWatts > 0 && _sessionMinWatts < float.MaxValue && (_sessionMinWatts < minVal || Math.Abs(maxVal - minVal) < 0.1f))



            {



                minVal = _sessionMinWatts;



            }



            PeriodAvg = $"{avgVal:F2} W";



            PeriodMin = $"{minVal:F2} W";



            PeriodMax = $"{maxVal:F2} W";



            double minD = double.MaxValue, maxD = double.MinValue;



            foreach (var col in new[] { _histMin, _histMax, _histAvg })



            {



                foreach (var p in col)



                {



                    if (!p.Value.HasValue) continue;



                    if (p.Value.Value < minD) minD = p.Value.Value;



                    if (p.Value.Value > maxD) maxD = p.Value.Value;



                }



            }



            if (minD == double.MaxValue) { minD = minVal; maxD = maxVal; }



            if (maxD < minD) (minD, maxD) = (maxD, minD);



            float min = (float)minD, max = (float)maxD;



            if (Math.Abs(max - min) < 0.01f)



            {



                float pad = Math.Max(10f, Math.Abs(max) * 0.2f);



                min -= pad; max += pad;



            }



            else



            {



                float pad = Math.Max(5f, (max - min) * 0.15f);



                min = Math.Max(0f, min - pad);



                max = max + pad;



            }



            var colLabel = SKColor.Parse("#8B949E");



            var colGrid = SKColor.Parse("#21262D");



            HistoricalYAxes = new[]



            {



                new Axis



                {



                    Name            = "W",



                    MinLimit        = min,



                    MaxLimit        = max,



                    LabelsPaint     = new SolidColorPaint(colLabel),



                    TextSize        = 10,



                    SeparatorsPaint = new SolidColorPaint(colGrid),



                    Labeler         = v => $"{v:F0} W",



                }



            };



            OnPropertyChanged(nameof(HistoricalYAxes));



        }



        else if (_samplesCount > 0 && period == "Hoy")



        {



            float maxFallback = Math.Max(_emaWatts * 1.1f, _sessionMaxWatts);



            float minFallback = _sessionMinWatts < float.MaxValue ? _sessionMinWatts : _emaWatts * 0.9f;



            PeriodAvg = $"{_emaWatts:F2} W";



            PeriodMin = $"{minFallback:F2} W";



            PeriodMax = $"{maxFallback:F2} W";



        }



        else



        {



            PeriodAvg = PeriodMin = PeriodMax = "Sin datos";



        }



    }



    private void UpdateHistoricalXAxis(string period)



    {



        var colLabel = SKColor.Parse("#8B949E");



        var colGrid = SKColor.Parse("#21262D");



        Axis axis = period switch



        {



            "Hoy" => new DateTimeAxis(TimeSpan.FromHours(1), d => d.ToString("HH:mm"))



            {



                MinLimit = DateTime.Today.Ticks,



                MaxLimit = DateTime.Today.AddDays(1).Ticks



            },



            "Semana" => new DateTimeAxis(TimeSpan.FromDays(1), d => d.ToString("dd/MM"))



            {



                MinLimit = DateTime.Today.AddDays(-6).Ticks,



                MaxLimit = DateTime.Today.AddHours(23).Ticks



            },



            "Año" => new DateTimeAxis(TimeSpan.FromDays(30), d => d.ToString("MMM yyyy"))



            {



                MinLimit = DateTime.Today.AddMonths(-11).Ticks,



                MaxLimit = DateTime.Today.AddDays(1).Ticks



            },



            _ => new DateTimeAxis(TimeSpan.FromDays(2), d => d.ToString("dd/MM"))



            {



                MinLimit = DateTime.Today.AddDays(-29).Ticks,



                MaxLimit = DateTime.Today.AddHours(23).Ticks



            },



        };



        axis.LabelsPaint = new SolidColorPaint(colLabel);



        axis.TextSize = 10;



        axis.SeparatorsPaint = new SolidColorPaint(colGrid);



        HistoricalXAxes = new[] { axis };



        OnPropertyChanged(nameof(HistoricalXAxes));



    }



    private void RefreshHistoricalStats()



    {



        LoadHistoricalChart(_lastLoadedPeriod, force: true);



    }



    // ═════════════════════════════════════════════════════════════════════════



    // Tray helpers



    // ═════════════════════════════════════════════════════════════════════════



    public string GetTrayTooltip() =>



        IsSuspended ? "PowerMonitor (suspendido)" : $"PowerMonitor  ⚡ {TotalWatts:F1} W";



    public MonitorConfig Config => _config;



    // ═════════════════════════════════════════════════════════════════════════



    // INotifyPropertyChanged



    // ═════════════════════════════════════════════════════════════════════════



    public event PropertyChangedEventHandler? PropertyChanged;



    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)



    {



        if (EqualityComparer<T>.Default.Equals(field, value)) return false;



        field = value;



        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));



        return true;



    }



    private void OnPropertyChanged([CallerMemberName] string? name = null) =>



        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));



    public void Dispose() => Dispose(isSystemShutdown: false);

    public void Dispose(bool isSystemShutdown)
    {
        _uiTimer.Stop();
        _statsTimer.Stop();

        try
        {
            // Usar el último snapshot en memoria (0 ms) en lugar de bloquear LibreHardwareMonitor durante el cierre/apagado
            if (_lastSnapshot.TotalWatts > 0f)
            {
                _db.Insert(new PowerReading(
                    Timestamp: DateTime.Now,
                    CpuWatts: _lastSnapshot.CpuWatts,
                    GpuWatts: _lastSnapshot.GpuWatts,
                    DiskWatts: _lastSnapshot.DiskWatts,
                    BasalWatts: _lastSnapshot.BasalWatts,
                    TotalWatts: _lastSnapshot.TotalWatts,
                    Mode: _config.Accuracy.ToString()));
            }
        }
        catch { }

        try
        {
            _config.SavedEmaWatts = _emaWatts;
            _config.SavedEmaCount = _samplesCount;
            if (_config.SolarEnabled) _config.LastBatterySavedUtc = DateTime.UtcNow;
            _config.Save(_configPath);
        }
        catch { }

        try { _localApiServer?.Dispose(); } catch { }
        try { _pipeServer?.Dispose(); } catch { }
        try { _inverterClient.Dispose(); } catch { }
        try { _weatherService.Dispose(); } catch { }
        try { _rtss.Dispose(); } catch { }
        try { _db.Dispose(); } catch { }

        if (!isSystemShutdown)
        {
            try { _reader.Dispose(); } catch { }
            try { _discord.Dispose(); } catch { }
        }
    }



}



