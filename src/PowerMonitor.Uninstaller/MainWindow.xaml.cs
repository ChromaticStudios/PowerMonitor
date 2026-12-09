using System;
using System.Windows;

namespace PowerMonitor.Uninstaller;

public partial class MainWindow : Window
{
    private readonly string _installDir;

    public MainWindow(string installDir)
    {
        InitializeComponent();
        _installDir = installDir;
        TxtInstallDir.Text = $"Ruta de instalación: {_installDir}";
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private async void OnUninstallClick(object sender, RoutedEventArgs e)
    {
        bool purgeData = ChkPurgeData.IsChecked == true;
        bool killProcs = ChkKillProcesses.IsChecked == true;

        PanelConfirm.Visibility = Visibility.Collapsed;
        ButtonsConfirm.Visibility = Visibility.Collapsed;
        PanelProgress.Visibility = Visibility.Visible;

        bool success = await UninstallLogic.PerformUninstallAsync(
            purgeData,
            killProcs,
            _installDir,
            status =>
            {
                Dispatcher.Invoke(() =>
                {
                    TxtStatus.Text = status;
                });
            });

        ProgressBar.IsIndeterminate = false;
        ProgressBar.Value = 100;
        ProgressBar.Visibility = Visibility.Collapsed;

        if (success)
        {
            TxtProgressTitle.Text = "Desinstalación finalizada";
            TxtSuccess.Visibility = Visibility.Visible;
        }
        else
        {
            TxtProgressTitle.Text = "Desinstalación incompleta";
        }

        BtnClose.Visibility = Visibility.Visible;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
