using System.IO;
using System.Windows;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using PowerMonitor.Config;
using PowerMonitor.Data;
using PowerMonitor.Services;
using PowerMonitor.ViewModels;

namespace PowerMonitor;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Tema oscuro para LiveCharts2
        LiveCharts.Configure(cfg => cfg.AddDarkTheme());

        // Optimizar proceso (prioridad, afinidad, EcoQoS en Win11)
        AppOptimizer.Apply();

        var exeDir = AppContext.BaseDirectory;
        var configPath = Path.Combine(exeDir, "config.json");
        var config = MonitorConfig.Load(configPath);

        var dbPath = Path.IsPathRooted(config.DatabasePath)
            ? config.DatabasePath
            : Path.Combine(exeDir, config.DatabasePath);

        var db = new DatabaseService(dbPath);
        var vm = new MainViewModel(config, db, configPath);

        var win = new MainWindow(vm);
        win.Show();
    }
}