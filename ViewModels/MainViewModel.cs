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
    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _statsTimer;  // ← Actualizar stats cada minuto
    private readonly string _configPath;

    // ── Estado interno ────────────────────────────────────────────────────────
    private bool _reading;
    private DateTime _lastDbSave = DateTime.MinValue;
    private float _emaWatts = 0f;
    private int _samplesCount = 0;
    private DateTime _suspendedUntil = DateTime.MinValue;
    private float _alertAccumMins = 0f;
    private bool _alertFired;
    private int _tickCount = 0;

    // ── Optimización de rendimiento ───────────────────────────────────────────
    private bool _isWindowVisible = true;          // ← Pausa charts cuando minimizado
    private DateTime _lastTopProcessUpdate = DateTime.MinValue;
    private string _lastTopProcessName = "";       // ← Cache para TopProcess
    private bool _historyLoaded = false;           // ← Lazy load historial
    private string _lastLoadedPeriod = "Hoy";
    private string _currentTab = "Dashboard";      // ← Track tab actual para lazy rendering

    public string CurrentTab
    {
        get => _currentTab;
        set { Set(ref _currentTab, value); }
    }

    // ── Gráfico tiempo real ───────────────────────────────────────────────────
    private readonly ObservableCollection<DateTimePoint> _rtTotal = new();
    private readonly ObservableCollection<DateTimePoint> _rtCpu = new();
    private readonly ObservableCollection<DateTimePoint> _rtGpu = new();
    private const int RT_MAX = 120;  // Exactamente 120 puntos = 2 minutos (1 por segundo)

    // ── Gráfico histórico ─────────────────────────────────────────────────────
    private readonly ObservableCollection<DateTimePoint> _histAvg = new();
    private readonly ObservableCollection<DateTimePoint> _histMin = new();
    private readonly ObservableCollection<DateTimePoint> _histMax = new();

    // ── Callbacks hacia la View (evitan referencias directas) ─────────────────
    public Action? RequestMinimizeToTray { get; set; }
    public Action? RequestShowWindow { get; set; }
    public Action? RequestClose { get; set; }

    // ─────────────────────────────────────────────────────────────────────────

    public MainViewModel(MonitorConfig config, DatabaseService db, string configPath)
    {
        _config = config;
        _db = db;
        _repo = new ReadingsRepository(db);
        _configPath = configPath;
        _reader = new HardwareReader(config);
        _discord = new DiscordRpcService(config);
        // Restaurar estado de UltraSpecificPrecision y DiscordRpcEnabled
        if (_config.UltraSpecificPrecision)
            AppOptimizer.SetUltraSpecificPriority(true);
        if (_config.DiscordRpcEnabled)
            _discord.Enable();

        GpuIncludedInCpu = !_reader.HasDiscreteGpu;
        GpuLabel = _reader.HasDiscreteGpu ? "GPU" : "GPU (iGPU)";
        BasalDisplay = $"{_reader.BasalWatts:F0} W";

        BuildChartSeries();
        BuildCommands();

        _uiTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _uiTimer.Tick += OnTick;
        _uiTimer.Start();

        // ⚡ NUEVO: Timer para actualizar stats cada minuto (no solo una vez)
        _statsTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(60)
        };
        _statsTimer.Tick += (_, _) => RefreshHistoricalStats();
        _statsTimer.Start();

        LoadHistoricalChart("Hoy");
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Propiedades DASHBOARD
    // ═════════════════════════════════════════════════════════════════════════

    private float _totalWatts;
    public float TotalWatts { get => _totalWatts; private set => Set(ref _totalWatts, value); }

    private string _cpuDisplay = "---";
    public string CpuDisplay { get => _cpuDisplay; private set => Set(ref _cpuDisplay, value); }

    private string _gpuDisplay = "---";
    public string GpuDisplay { get => _gpuDisplay; private set => Set(ref _gpuDisplay, value); }

    private string _cpuTempDisplay = "---";
    public string CpuTempDisplay { get => _cpuTempDisplay; private set => Set(ref _cpuTempDisplay, value); }

    private string _gpuTempDisplay = "---";
    public string GpuTempDisplay { get => _gpuTempDisplay; private set => Set(ref _gpuTempDisplay, value); }

    private string _diskDisplay = "---";
    public string DiskDisplay { get => _diskDisplay; private set => Set(ref _diskDisplay, value); }

    private string _basalDisplay = "---";
    public string BasalDisplay { get => _basalDisplay; private set => Set(ref _basalDisplay, value); }

    public bool GpuIncludedInCpu { get; }
    public string GpuLabel { get; }

    private string _topProcess = "---";
    public string TopProcessDisplay { get => _topProcess; private set => Set(ref _topProcess, value); }

    private string _uptime = "---";
    public string UptimeDisplay { get => _uptime; private set => Set(ref _uptime, value); }

    private string _monthlyCost = "---";
    public string MonthlyCostDisplay { get => _monthlyCost; private set => Set(ref _monthlyCost, value); }

    private string _co2 = "---";
    public string Co2Display { get => _co2; private set => Set(ref _co2, value); }

    private bool _budgetExceeded;
    public bool IsBudgetExceeded { get => _budgetExceeded; private set => Set(ref _budgetExceeded, value); }

    private string _avgWatts = "---";
    public string AvgWattsDisplay { get => _avgWatts; private set => Set(ref _avgWatts, value); }

    private string _lastSave = "Nunca";
    public string LastSaveDisplay { get => _lastSave; private set => Set(ref _lastSave, value); }

    private bool _isSuspended;
    public bool IsSuspended { get => _isSuspended; set => Set(ref _isSuspended, value); }

    private string _status = "Activo";
    public string StatusDisplay { get => _status; private set => Set(ref _status, value); }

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
        set { if (Set(ref _selectedPeriod, value)) LoadHistoricalChart(value); }
    }

    private string _periodMin = "---", _periodMax = "---", _periodAvg = "---";
    public string PeriodMin { get => _periodMin; private set => Set(ref _periodMin, value); }
    public string PeriodMax { get => _periodMax; private set => Set(ref _periodMax, value); }
    public string PeriodAvg { get => _periodAvg; private set => Set(ref _periodAvg, value); }

    // ═════════════════════════════════════════════════════════════════════════
    // Propiedades CONFIG
    // ═════════════════════════════════════════════════════════════════════════

    public int PollingInterval
    {
        get => _config.PollingIntervalMinutes;
        set { _config.PollingIntervalMinutes = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public bool DeveloperMode
    {
        get => _config.DeveloperMode;
        set { _config.DeveloperMode = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public int CustomPollingSeconds
    {
        get => _config.CustomPollingSeconds;
        set { _config.CustomPollingSeconds = Math.Clamp(value, 10, 1800); OnPropertyChanged(); _config.Save(_configPath); }
    }

    public bool UseCustomPollingSeconds
    {
        get => _config.UseCustomPollingSeconds;
        set { _config.UseCustomPollingSeconds = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public int UiRefreshIntervalSeconds
    {
        get => _config.UiRefreshIntervalSeconds;
        set { _config.UiRefreshIntervalSeconds = Math.Clamp(value, 1, 10); OnPropertyChanged(); _config.Save(_configPath); }
    }

    public int HighAccuracySamples
    {
        get => _config.HighAccuracySamples;
        set { _config.HighAccuracySamples = Math.Clamp(value, 1, 20); OnPropertyChanged(); _config.Save(_configPath); }
    }

    public float CpuTdpWatts
    {
        get => _config.CpuTdpWatts;
        set { _config.CpuTdpWatts = Math.Clamp(value, 1f, 1000f); OnPropertyChanged(); _config.Save(_configPath); }
    }

    public PsuEfficiency SelectedPsuEfficiency
    {
        get => _config.PsuEfficiency;
        set { _config.PsuEfficiency = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }
    }

    public AccuracyMode SelectedAccuracy
    {
        get => _config.Accuracy;
        set
        {
            _config.Accuracy = value;
            OnPropertyChanged();
            _config.Save(_configPath);
            AppOptimizer.SetHighAccuracyPriority(
                value is AccuracyMode.Alta or AccuracyMode.MuyAlta);
        }
    }

    public bool UltraSpecificPrecision
    {
        get => _config.UltraSpecificPrecision;
        set 
        { 
            _config.UltraSpecificPrecision = value;
            OnPropertyChanged();
            _config.Save(_configPath);
            // ⚡ Actualizar prioridad según modo
            AppOptimizer.SetUltraSpecificPriority(value);
        }
    }

    public float PricePerKwh
    {
        get => _config.PricePerKwh;
        set { _config.PricePerKwh = value; OnPropertyChanged(); RefreshCost(); _config.Save(_configPath); }
    }

    public string CurrencySymbol
    {
        get => _config.CurrencySymbol;
        set { _config.CurrencySymbol = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public bool ShowCostPanel
    {
        get => _config.ShowCostPanel;
        set { _config.ShowCostPanel = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public float? MonthlyBudget
    {
        get => _config.MonthlyBudget;
        set { _config.MonthlyBudget = value; OnPropertyChanged(); _config.Save(_configPath); }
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
            _config.DiscordRpcEnabled = value;
            OnPropertyChanged();
            _config.Save(_configPath);
            // Activar/desactivar servicio
            if (value)
                _discord.Enable();
            else
                _discord.Disable();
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
            PowerMonitor.Helpers.SystemHelper.SetAutoStart(value);
            OnPropertyChanged(); 
            _config.Save(_configPath); 
        }
    }

    public bool LowResourceMode
    {
        get => _config.LowResourceMode;
        set { _config.LowResourceMode = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    public bool AlwaysOnTop
    {
        get => _config.AlwaysOnTop;
        set { _config.AlwaysOnTop = value; OnPropertyChanged(); AlwaysOnTopChanged?.Invoke(this, value); }
    }

    public bool MinimizeToTray
    {
        get => _config.MinimizeToTray;
        set { _config.MinimizeToTray = value; OnPropertyChanged(); _config.Save(_configPath); }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Eventos / Comandos
    // ═════════════════════════════════════════════════════════════════════════

    public event EventHandler<bool>? AlwaysOnTopChanged;

    public RelayCommand SaveSettingsCommand { get; private set; } = null!;
    public RelayCommand ExportCsvCommand { get; private set; } = null!;
    public RelayCommand SelectPeriodCommand { get; private set; } = null!;
    public RelayCommand SuspendCommand { get; private set; } = null!;
    public RelayCommand ResumeCommand { get; private set; } = null!;

    private void BuildCommands()
    {
        SaveSettingsCommand = new RelayCommand(() =>
        {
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
                // Determinar período a exportar según la selección actual
                int lastDays = SelectedPeriod == "Semana" ? 7 : SelectedPeriod == "Mes" ? 30 : 1;
                _repo.ExportCsv(dlg.FileName, lastDays, _config.GetCurrentPrice(), _config.CurrencySymbol);
                System.Windows.MessageBox.Show(
                    $"Exportado:\n{dlg.FileName}",
                    "PowerMonitor",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        });

        SelectPeriodCommand = new RelayCommand(p =>
        {
            if (p is string period) SelectedPeriod = period;
        });

        SuspendCommand = new RelayCommand(p =>
        {
            int minutes = p is string s && int.TryParse(s, out var m) ? m : 0;
            _suspendedUntil = minutes > 0
                ? DateTime.Now.AddMinutes(minutes)
                : DateTime.MaxValue;
            IsSuspended = true;
            StatusDisplay = minutes > 0 ? $"Suspendido {minutes} min" : "Suspendido";
        });

        ResumeCommand = new RelayCommand(() =>
        {
            _suspendedUntil = DateTime.MinValue;
            IsSuspended = false;
            StatusDisplay = "Activo";
        });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Loop 1s
    // ═════════════════════════════════════════════════════════════════════════

    private async void OnTick(object? sender, EventArgs e)
    {
        if (_reading) return;

        // ⚡ OPTIMIZACIÓN: No procesar si la app no está visible
        if (!_isWindowVisible)
        {
            // Solo actualizar uptime y suspensión, ignorar charts/DB
            UptimeDisplay = TimeSpan.FromMilliseconds(Environment.TickCount64)
                                    .ToString(@"d\d\ hh\:mm\:ss");
            return;
        }

        _reading = true;
        _tickCount++;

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

            // EMA suave (α=0.05) → el costo no salta con picos momentáneos
            if (_samplesCount < 20)
                _emaWatts = (_emaWatts * _samplesCount + snap.TotalWatts) / ++_samplesCount;
            else
                _emaWatts = _emaWatts * 0.95f + snap.TotalWatts * 0.05f;

            ApplySnapshot(snap);

            // ⚡ Mantener buffer de tiempo real SIEMPRE, aunque no se renderice
            UpdateRealtimeChart(snap);
            // Solo actualizar UI si estamos en la pestaña
            if (_currentTab == "Tiempo Real")
            {
                // Notificar a la UI para refrescar (puede ser un evento o property changed)
                OnPropertyChanged(nameof(RealtimeSeries));
            }

            // ⚡ OPTIMIZACIÓN: Cache TopProcess con debounce (solo cada 3s)
            if ((DateTime.Now - _lastTopProcessUpdate).TotalSeconds >= 3)
            {
                (string pname, double ppct) = _procWatcher.GetTopProcess();
                TopProcessDisplay = ppct > 1 ? $"{pname} ({ppct:F0}%)" : "Ocioso";
                _lastTopProcessName = pname;
                _lastTopProcessUpdate = DateTime.Now;
            }

            // Guardar en DB según intervalo configurado
            if ((DateTime.Now - _lastDbSave).TotalMinutes >= _config.PollingIntervalMinutes)
            {
                // ✅ BIEN (el parámetro se llama Mode)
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

            CheckAlert(snap.TotalWatts);

            // ⚡ Actualizar Discord Rich Presence
            float cost = (_emaWatts / 1000f * 24f * 30f) * _config.GetCurrentPrice();
            _discord.Update(snap.TotalWatts, snap.CpuWatts, snap.GpuWatts, cost);
        }
        finally { _reading = false; }
    }

    /// <summary>Llamar cuando la ventana cambia de visible a oculta (o viceversa).</summary>
    public void SetWindowVisibility(bool isVisible)
    {
        _isWindowVisible = isVisible;
        if (!isVisible) return; // Si se oculta, no hacer nada más

        // Si se muestra nuevamente, asegurarse de que la UI se actualice
        UpdateRealtimeChart(new SensorSnapshot(null, null, 0, 0, null, null, false, "", ""));
    }

    private void ApplySnapshot(in SensorSnapshot s)
    {
        TotalWatts = s.TotalWatts;
        CpuDisplay = s.CpuWatts.HasValue ? $"{s.CpuWatts.Value:F1} W" : "N/D";
        CpuTempDisplay = s.CpuTempC.HasValue ? $"{s.CpuTempC.Value:F0}°C" : "N/D";
        DiskDisplay = $"{s.DiskWatts:F1} W";
        BasalDisplay = $"{s.BasalWatts:F0} W";
        GpuDisplay = s.GpuIncludedInCpu ? "En CPU (RAPL)"
                     : s.GpuWatts.HasValue ? $"{s.GpuWatts.Value:F1} W" : "N/D";
        GpuTempDisplay = s.GpuIncludedInCpu ? "En CPU" 
                         : s.GpuTempC.HasValue ? $"{s.GpuTempC.Value:F0}°C" : "N/D";
        RefreshCost();
    }

    private void RefreshCost()
    {
        if (_emaWatts <= 0) return;

        float price = _config.GetCurrentPrice();
        float kwhMes = _emaWatts / 1000f * 24f * 30f;
        float costoMes = kwhMes * price;

        MonthlyCostDisplay = $"{costoMes:N0} {_config.CurrencySymbol}";
        Co2Display = $"{kwhMes * _config.Co2FactorKgPerKwh:F1} kg CO₂/mes";
        AvgWattsDisplay = $"Prom: {_emaWatts:F1} W";
        IsBudgetExceeded = _config.MonthlyBudget.HasValue && costoMes > _config.MonthlyBudget.Value;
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
                System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                    System.Windows.MessageBox.Show(
                        $"⚠  Consumo elevado sostenido: {watts:F0} W\n" +
                        $"Superando {_config.AlertThresholdWatts:F0} W por {_config.AlertDurationMinutes}+ min.",
                        "PowerMonitor — Alerta",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning));
            }
        }
        else
        {
            _alertAccumMins = 0;
            _alertFired = false;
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
        var colGrid = SKColor.Parse("#21262D");
        var colLabel = SKColor.Parse("#8B949E");

        // ── Tiempo real ──────────────────────────────────────────────────────
        RealtimeSeries = new ISeries[]
        {
            new LineSeries<DateTimePoint>
            {
                Name         = "Total",
                Values       = _rtTotal,
                Fill         = new SolidColorPaint(colTotal.WithAlpha(25)),
                Stroke       = new SolidColorPaint(colTotal) { StrokeThickness = 2 },
                GeometrySize = 0,
                AnimationsSpeed = TimeSpan.Zero,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "CPU",
                Values       = _rtCpu,
                Fill         = null,
                Stroke       = new SolidColorPaint(colCpu) { StrokeThickness = 2f },
                GeometrySize = 0,
                AnimationsSpeed = TimeSpan.Zero,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "GPU",
                Values       = _rtGpu,
                Fill         = null,
                Stroke       = new SolidColorPaint(colGpu) { StrokeThickness = 2f },
                GeometrySize = 0,
                AnimationsSpeed = TimeSpan.Zero,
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
            }
        };

        // ── Histórico ────────────────────────────────────────────────────────
        HistoricalSeries = new ISeries[]
        {
            new LineSeries<DateTimePoint>
            {
                Name         = "Promedio",
                Values       = _histAvg,
                Fill         = new SolidColorPaint(colTotal.WithAlpha(20)),
                Stroke       = new SolidColorPaint(colTotal) { StrokeThickness = 2 },
                GeometrySize = 10,
                GeometryFill = new SolidColorPaint(colTotal), // Azul
                GeometryStroke = null,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Mínimo",
                Values       = _histMin,
                Fill         = null,
                Stroke       = new SolidColorPaint(colCpu) { StrokeThickness = 2f },
                GeometrySize = 10,
                GeometryFill = new SolidColorPaint(colCpu), // Verde
                GeometryStroke = null,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Máximo",
                Values       = _histMax,
                Fill         = null,
                Stroke       = new SolidColorPaint(colGpu) { StrokeThickness = 2f },
                GeometrySize = 10,
                GeometryFill = new SolidColorPaint(colGpu), // Rojo
                GeometryStroke = null,
            },
        };

        HistoricalXAxes = new Axis[]
        {
            new DateTimeAxis(TimeSpan.FromHours(1), d => d.ToString("dd/MM HH:mm"))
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
                // Se ajusta al cargar datos (Hoy/Semana/Mes) usando min/max del período.
                MinLimit        = 0,
                LabelsPaint     = new SolidColorPaint(colLabel),
                TextSize        = 10,
                SeparatorsPaint = new SolidColorPaint(colGrid),
            }
        };
    }

    private void UpdateRealtimeChart(in SensorSnapshot s)
    {
        var now = DateTime.Now;

        // ⚡ OPTIMIZACIÓN DE RAM: Reutilización de instancias (Object Pooling)
        // En lugar de crear un 'new DateTimePoint' cada segundo, tomamos el que sale 
        // por la izquierda, lo actualizamos y lo metemos por la derecha.
        void AddOrReuse(ObservableCollection<DateTimePoint> col, float? v)
        {
            if (col.Count >= RT_MAX)
            {
                var first = col[0];
                col.RemoveAt(0);
                first.DateTime = now;
                first.Value = v ?? 0f;
                col.Add(first);
            }
            else
            {
                col.Add(new DateTimePoint(now, v ?? 0f));
            }
        }

        AddOrReuse(_rtTotal, s.TotalWatts);
        AddOrReuse(_rtCpu, s.CpuWatts);
        AddOrReuse(_rtGpu, s.GpuWatts);

        // ⚡ OPTIMIZACIÓN: Auto-escala dinámico para evitar el límite de 90W
        // Calculamos el máximo actual de las 3 series en el buffer de 120 segundos
        float maxVisible = 0;
        if (_rtTotal.Count > 0)
        {
            float m = (float)_rtTotal.Max(p => p.Value ?? 0.0);
            if (m > maxVisible) maxVisible = m;
        }

        // Ajustar el eje Y con un 15% de margen superior, mínimo 100W para que no baile tanto
        if (RealtimeYAxes.Length > 0)
        {
            RealtimeYAxes[0].MaxLimit = Math.Max(120f, maxVisible * 1.25f); // Más aire arriba
            OnPropertyChanged(nameof(RealtimeYAxes)); // ⚡ Forzar actualización de escala
        }
    }

    private void LoadHistoricalChart(string period)
    {
        // ⚡ OPTIMIZACIÓN: Lazy load - no recargar si ya está cargado el mismo período
        if (_historyLoaded && _lastLoadedPeriod == period)
            return; // Ya está en memoria

        _lastLoadedPeriod = period;
        _historyLoaded = true;

        var data = period switch
        {
            "Semana" => _repo.GetWeekChart(),
            "Mes" => _repo.GetMonthChart(),
            _ => _repo.GetTodayChart()
        };
        var stats = period switch
        {
            "Semana" => _repo.GetWeekStats(),
            "Mes" => _repo.GetMonthStats(),
            _ => _repo.GetTodayStats()
        };

        _histAvg.Clear(); _histMin.Clear(); _histMax.Clear();
        
        // ⚡ FIX: Filtrar datos para no mostrar días pasados en el punto actual
        var limitDate = period == "Hoy" ? DateTime.Today : 
                        period == "Semana" ? DateTime.Today.AddDays(-7) : 
                        DateTime.Today.AddDays(-30);

        foreach (var p in data)
        {
            if (p.Time < limitDate) continue;
            _histAvg.Add(new DateTimePoint(p.Time, p.AvgWatts));
            _histMin.Add(new DateTimePoint(p.Time, p.MinWatts));
            _histMax.Add(new DateTimePoint(p.Time, p.MaxWatts));
        }

        // ⚡ Actualizar axis X según el período (mostrar solo hora en "Hoy", solo día en Semana/Mes)
        UpdateHistoricalXAxis(period);

        if (stats.Count > 0)
        {
            PeriodAvg = $"{stats.AvgWatts:F1} W";
            PeriodMin = $"{stats.MinWatts:F1} W";
            PeriodMax = $"{stats.MaxWatts:F1} W";

            // ✅ Autoscale eje Y usando min/max de los buckets del gráfico (no de stats globales)
            // Esto evita el “sobredimensionado” cuando hay outliers en lecturas individuales.
            double minD = double.MaxValue;
            double maxD = double.MinValue;

            foreach (var p in _histMin)
            {
                if (!p.Value.HasValue) continue;
                var v = p.Value.Value;
                if (v < minD) minD = v;
                if (v > maxD) maxD = v;
            }
            foreach (var p in _histMax)
            {
                if (!p.Value.HasValue) continue;
                var v = p.Value.Value;
                if (v < minD) minD = v;
                if (v > maxD) maxD = v;
            }
            foreach (var p in _histAvg)
            {
                if (!p.Value.HasValue) continue;
                var v = p.Value.Value;
                if (v < minD) minD = v;
                if (v > maxD) maxD = v;
            }

            if (minD == double.MaxValue || maxD == double.MinValue)
            {
                // fallback: no romper si no hay datos
                minD = stats.MinWatts;
                maxD = stats.MaxWatts;
            }

            if (maxD < minD)
            {
                var t = minD; minD = maxD; maxD = t;
            }

            // evitar min/max iguales -> línea plana fuera de rango
            float min = (float)minD;
            float max = (float)maxD;

            if (Math.Abs(max - min) < 0.01f)
            {
                float pad = Math.Max(10f, Math.Abs(max) * 0.2f); // Más padding para valores planos
                min -= pad;
                max += pad;
            }
            else
            {
                float pad = Math.Max(5f, (max - min) * 0.15f); // ~15% padding para evitar recortes
                min = Math.Max(0f, min - pad);
                max = max + pad;
            }

            var colLabel = SKColor.Parse("#8B949E");
            var colGrid = SKColor.Parse("#21262D");

            HistoricalYAxes = new[]
            {
                new Axis
                {
                    Name = "W",
                    MinLimit = min,
                    MaxLimit = max,
                    LabelsPaint = new SolidColorPaint(colLabel),
                    TextSize = 10,
                    SeparatorsPaint = new SolidColorPaint(colGrid),
                }
            };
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

        Axis axis;
        if (period == "Hoy")
        {
            // Detectar si necesitamos mostrar minutos u horas
            // Esto se hace en la UI basado en los datos cargados
            // Por defecto, usamos HH:mm (compatible con horas y minutos)
            axis = new DateTimeAxis(TimeSpan.FromMinutes(15), d => d.ToString("HH:mm dd/MM"));
        }
        else if (period == "Semana")
        {
            axis = new DateTimeAxis(TimeSpan.FromHours(6), d => d.ToString("HH:mm dd/MM"));
        }
        else
        {
            axis = new DateTimeAxis(TimeSpan.FromDays(1), d => d.ToString("dd/MM"));
        }

        axis.LabelsPaint     = new SolidColorPaint(colLabel);
        axis.TextSize        = 10;
        axis.SeparatorsPaint = new SolidColorPaint(colGrid);

        HistoricalXAxes = new[] { axis };
    }

    /// <summary>Actualiza las estadísticas del período actual sin recargar el gráfico.</summary>
    private void RefreshHistoricalStats()
    {
        if (!_historyLoaded) return; // No se ha cargado nada aún

        var stats = _lastLoadedPeriod switch
        {
            "Semana" => _repo.GetWeekStats(),
            "Mes" => _repo.GetMonthStats(),
            _ => _repo.GetTodayStats()
        };

        if (stats.Count > 0)
        {
            PeriodAvg = $"{stats.AvgWatts:F1} W";
            PeriodMin = $"{stats.MinWatts:F1} W";
            PeriodMax = $"{stats.MaxWatts:F1} W";
        }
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

    public void Dispose()
    {
        _uiTimer.Stop();
        _statsTimer.Stop();
        _reader.Dispose();
        _db.Dispose();
        _discord.Dispose();
    }
}
