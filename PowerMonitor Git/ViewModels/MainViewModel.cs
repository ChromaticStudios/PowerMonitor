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
    private readonly DispatcherTimer _uiTimer;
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

    // ── Gráfico tiempo real ───────────────────────────────────────────────────
    private readonly ObservableCollection<DateTimePoint> _rtAvg = new();
    private readonly ObservableCollection<DateTimePoint> _rtMin = new();
    private readonly ObservableCollection<DateTimePoint> _rtMax = new();
    private readonly Queue<float> _rtWindow = new();
    private const int RT_MAX = 120;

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

        LoadHistoricalChart("Hoy");
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Propiedades DASHBOARD
    // ═════════════════════════════════════════════════════════════════════════

    private string _totalWatts = "---";
    public string TotalWatts { get => _totalWatts; private set => Set(ref _totalWatts, value); }

    private string _cpuDisplay = "---";
    public string CpuDisplay { get => _cpuDisplay; private set => Set(ref _cpuDisplay, value); }

    private string _gpuDisplay = "---";
    public string GpuDisplay { get => _gpuDisplay; private set => Set(ref _gpuDisplay, value); }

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
        set { _config.PollingIntervalMinutes = value; OnPropertyChanged(); }
    }

    public AccuracyMode SelectedAccuracy
    {
        get => _config.Accuracy;
        set
        {
            _config.Accuracy = value;
            OnPropertyChanged();
            AppOptimizer.SetHighAccuracyPriority(
                value is AccuracyMode.Alta or AccuracyMode.MuyAlta);
        }
    }

    public MonitorProfile ActiveProfile
    {
        get => _config.ActiveProfile;
        set
        {
            _config.ActiveProfile = value;
            switch (value)
            {
                case MonitorProfile.Eco:
                    _config.PollingIntervalMinutes = 10;
                    _config.Accuracy = AccuracyMode.Baja;
                    break;
                case MonitorProfile.Gaming:
                    _config.PollingIntervalMinutes = 1;
                    _config.Accuracy = AccuracyMode.Alta;
                    break;
                default:
                    _config.PollingIntervalMinutes = 5;
                    _config.Accuracy = AccuracyMode.Media;
                    break;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(PollingInterval));
            OnPropertyChanged(nameof(SelectedAccuracy));
        }
    }

    public float PricePerKwh
    {
        get => _config.PricePerKwh;
        set { _config.PricePerKwh = value; OnPropertyChanged(); RefreshCost(); }
    }

    public string CurrencySymbol
    {
        get => _config.CurrencySymbol;
        set { _config.CurrencySymbol = value; OnPropertyChanged(); }
    }

    public bool ShowCostPanel
    {
        get => _config.ShowCostPanel;
        set { _config.ShowCostPanel = value; OnPropertyChanged(); }
    }

    public float? MonthlyBudget
    {
        get => _config.MonthlyBudget;
        set { _config.MonthlyBudget = value; OnPropertyChanged(); }
    }

    public float? WeeklyBudget
    {
        get => _config.WeeklyBudget;
        set { _config.WeeklyBudget = value; OnPropertyChanged(); }
    }

    public float AlertThresholdWatts
    {
        get => _config.AlertThresholdWatts;
        set { _config.AlertThresholdWatts = value; OnPropertyChanged(); }
    }

    public bool AlertEnabled
    {
        get => _config.AlertEnabled;
        set { _config.AlertEnabled = value; OnPropertyChanged(); }
    }

    public float Co2Factor
    {
        get => _config.Co2FactorKgPerKwh;
        set { _config.Co2FactorKgPerKwh = value; OnPropertyChanged(); }
    }

    public bool LowResourceMode
    {
        get => _config.LowResourceMode;
        set { _config.LowResourceMode = value; OnPropertyChanged(); }
    }

    public bool AlwaysOnTop
    {
        get => _config.AlwaysOnTop;
        set { _config.AlwaysOnTop = value; OnPropertyChanged(); AlwaysOnTopChanged?.Invoke(this, value); }
    }

    public bool MinimizeToTray
    {
        get => _config.MinimizeToTray;
        set { _config.MinimizeToTray = value; OnPropertyChanged(); }
    }

    public bool DiscordRpcEnabled
    {
        get => _config.DiscordRpcEnabled;
        set { _config.DiscordRpcEnabled = value; OnPropertyChanged(); }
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
                int days = SelectedPeriod switch { "Hoy" => 1, "Semana" => 7, "Mes" => 30, _ => 30 };
                _repo.ExportCsv(dlg.FileName, days);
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
            UpdateRealtimeChart(snap);

            // Top process: cada 5 ticks (~5s) para no malgastar CPU
            if (_tickCount % 5 == 0)
            {
                (string pname, double ppct) = _procWatcher.GetTopProcess();
                TopProcessDisplay = ppct > 1 ? $"{pname} ({ppct:F0}%)" : "---";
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
                LoadHistoricalChart(SelectedPeriod);
            }

            CheckAlert(snap.TotalWatts);
        }
        finally { _reading = false; }
    }

    private void ApplySnapshot(in SensorSnapshot s)
    {
        TotalWatts = $"{s.TotalWatts:F1}";
        CpuDisplay = s.CpuWatts.HasValue ? $"{s.CpuWatts.Value:F1} W" : "N/D";
        DiskDisplay = $"{s.DiskWatts:F1} W";
        BasalDisplay = $"{s.BasalWatts:F0} W";
        GpuDisplay = s.GpuIncludedInCpu ? "En CPU (RAPL)"
                     : s.GpuWatts.HasValue ? $"{s.GpuWatts.Value:F1} W" : "N/D";
        RefreshCost();
    }

    private void RefreshCost()
    {
        if (_emaWatts <= 0) return;

        float price = _config.GetCurrentPrice();
        float kwhMes = _emaWatts / 1000f * 24f * 30f;
        float costoMes = kwhMes * price;
        float costoSemana = costoMes / 4.345f;

        MonthlyCostDisplay = $"{costoMes:N0} {_config.CurrencySymbol} / mes · {costoSemana:N0} {_config.CurrencySymbol} / semana";
        Co2Display = $"{kwhMes * _config.Co2FactorKgPerKwh:F1} kg CO₂/mes";
        AvgWattsDisplay = $"Prom: {_emaWatts:F1} W";
        var budget = _config.GetEffectiveBudget();
        var weeklyBudget = _config.GetEffectiveWeeklyBudget();
        bool monthlyExceeded = budget < float.MaxValue && costoMes > budget;
        bool weeklyExceeded = weeklyBudget < float.MaxValue && costoSemana > weeklyBudget;
        IsBudgetExceeded = monthlyExceeded || weeklyExceeded;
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
                Name         = "Promedio",
                Values       = _rtAvg,
                Fill         = new SolidColorPaint(colTotal.WithAlpha(25)),
                Stroke       = new SolidColorPaint(colTotal) { StrokeThickness = 2 },
                GeometrySize = 0,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Mínimo",
                Values       = _rtMin,
                Fill         = null,
                Stroke       = new SolidColorPaint(colCpu) { StrokeThickness = 1.5f },
                GeometrySize = 0,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Máximo",
                Values       = _rtMax,
                Fill         = null,
                Stroke       = new SolidColorPaint(colGpu) { StrokeThickness = 1.5f },
                GeometrySize = 0,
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
                GeometrySize = 6,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Mínimo",
                Values       = _histMin,
                Fill         = null,
                Stroke       = new SolidColorPaint(colCpu) { StrokeThickness = 1.5f },
                GeometrySize = 0,
            },
            new LineSeries<DateTimePoint>
            {
                Name         = "Máximo",
                Values       = _histMax,
                Fill         = null,
                Stroke       = new SolidColorPaint(colGpu) { StrokeThickness = 1.5f },
                GeometrySize = 0,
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
        _rtWindow.Enqueue(s.TotalWatts);
        while (_rtWindow.Count > 30) _rtWindow.Dequeue();

        float avg = _rtWindow.Average();
        float min = _rtWindow.Min();
        float max = _rtWindow.Max();

        void Add(ObservableCollection<DateTimePoint> col, float v)
        {
            col.Add(new DateTimePoint(now, v));
            if (col.Count > RT_MAX) col.RemoveAt(0);
        }

        Add(_rtAvg, avg);
        Add(_rtMin, min);
        Add(_rtMax, max);
    }

    private void LoadHistoricalChart(string period)
    {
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
        foreach (var p in data)
        {
            _histAvg.Add(new DateTimePoint(p.Time, p.AvgWatts));
            _histMin.Add(new DateTimePoint(p.Time, p.MinWatts));
            _histMax.Add(new DateTimePoint(p.Time, p.MaxWatts));
        }

        if (stats.Count > 0)
        {
            PeriodAvg = $"{stats.AvgWatts:F1} W";
            PeriodMin = $"{stats.MinWatts:F1} W";
            PeriodMax = $"{stats.MaxWatts:F1} W";
        }
        else { PeriodAvg = PeriodMin = PeriodMax = "Sin datos"; }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Tray helpers
    // ═════════════════════════════════════════════════════════════════════════

    public string GetTrayTooltip() =>
        IsSuspended ? "PowerMonitor (suspendido)" : $"PowerMonitor  ⚡ {TotalWatts} W";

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
        _reader.Dispose();
        _db.Dispose();
    }
}
