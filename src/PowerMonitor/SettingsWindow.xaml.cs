using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PowerMonitor.Config;
using PowerMonitor.Helpers;

namespace PowerMonitor;

public partial class SettingsWindow : Window
{
    private readonly MonitorConfig _config;

    public SettingsWindow(MonitorConfig config)
    {
        InitializeComponent();
        _config = config;
        LoadConfigValues();
    }

    private void LoadConfigValues()
    {
        TxtPrice.Text = _config.PricePerKwh.ToString("F2", CultureInfo.CurrentCulture);
        TxtCurrency.Text = string.IsNullOrWhiteSpace(_config.CurrencySymbol) ? "ARS" : _config.CurrencySymbol;

        // Horas diarias
        if (Math.Abs(_config.DailyUsageHours - 24f) < 0.1f)
            CmbDailyHours.SelectedIndex = 0;
        else if (Math.Abs(_config.DailyUsageHours - 8f) < 0.1f)
            CmbDailyHours.SelectedIndex = 1;
        else if (Math.Abs(_config.DailyUsageHours - 12f) < 0.1f)
            CmbDailyHours.SelectedIndex = 2;
        else
        {
            CmbDailyHours.SelectedIndex = 3;
            GridCustomHours.Visibility = Visibility.Visible;
            TxtCustomHours.Text = _config.DailyUsageHours.ToString("F1", CultureInfo.CurrentCulture);
        }

        TxtMonthlyDays.Text = _config.MonthlyUsageDays > 0 ? _config.MonthlyUsageDays.ToString() : "30";

        // PSU
        if (_config.CustomPsuEfficiencyPercent.HasValue && _config.CustomPsuEfficiencyPercent.Value > 0)
        {
            foreach (ComboBoxItem item in CmbPsu.Items)
            {
                if (item.Tag?.ToString() == "custom")
                {
                    CmbPsu.SelectedItem = item;
                    break;
                }
            }
            GridCustomPsu.Visibility = Visibility.Visible;
            TxtCustomPsu.Text = _config.CustomPsuEfficiencyPercent.Value.ToString("F1", CultureInfo.CurrentCulture);
        }
        else
        {
            foreach (ComboBoxItem item in CmbPsu.Items)
            {
                if (item.Tag is PsuEfficiency eff && eff == _config.PsuEfficiency)
                {
                    CmbPsu.SelectedItem = item;
                    break;
                }
            }
        }
        if (CmbPsu.SelectedItem == null) CmbPsu.SelectedIndex = 0;

        // Tarifa escalonada
        ChkTiered.IsChecked = _config.UseTieredPricing;
        GridTieredDetails.Visibility = _config.UseTieredPricing ? Visibility.Visible : Visibility.Collapsed;
        TxtTier1Threshold.Text = _config.Tier1ThresholdKwh.ToString("F0");
        TxtTier2Price.Text = _config.Tier2PricePerKwh.ToString("F2", CultureInfo.CurrentCulture);

        // Modo de vista CLI
        foreach (ComboBoxItem item in CmbCliViewMode.Items)
        {
            if (string.Equals(item.Tag?.ToString(), _config.CliServerViewMode, StringComparison.OrdinalIgnoreCase))
            {
                CmbCliViewMode.SelectedItem = item;
                break;
            }
        }
        if (CmbCliViewMode.SelectedItem == null) CmbCliViewMode.SelectedIndex = 0;

        ChkShowAverages.IsChecked = _config.CliShowAverages;
        ChkAutostart.IsChecked = _config.AutoStartEnabled;
        ChkLowResource.IsChecked = _config.LowResourceMode;
    }

    private void CmbDailyHours_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridCustomHours == null) return;
        var selected = (CmbDailyHours.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        GridCustomHours.Visibility = selected == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CmbPsu_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GridCustomPsu == null) return;
        var selected = (CmbPsu.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        GridCustomPsu.Visibility = selected == "custom" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChkTiered_CheckChanged(object sender, RoutedEventArgs e)
    {
        if (GridTieredDetails == null) return;
        GridTieredDetails.Visibility = ChkTiered.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (float.TryParse(TxtPrice.Text.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out float price))
            {
                _config.PricePerKwh = Math.Max(0, price);
            }

            _config.CurrencySymbol = string.IsNullOrWhiteSpace(TxtCurrency.Text) ? "ARS" : TxtCurrency.Text.Trim();

            // Horas diarias
            var selectedHourTag = (CmbDailyHours.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            if (selectedHourTag == "custom")
            {
                if (float.TryParse(TxtCustomHours.Text.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out float ch))
                {
                    _config.DailyUsageHours = Math.Clamp(ch, 1f, 24f);
                }
            }
            else if (float.TryParse(selectedHourTag, out float dh))
            {
                _config.DailyUsageHours = dh;
            }

            // Días al mes
            if (int.TryParse(TxtMonthlyDays.Text, out int md))
            {
                _config.MonthlyUsageDays = Math.Clamp(md, 1, 31);
            }

            // PSU
            if (CmbPsu.SelectedItem is ComboBoxItem psuItem)
            {
                if (psuItem.Tag?.ToString() == "custom")
                {
                    if (float.TryParse(TxtCustomPsu.Text.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out float customEff))
                    {
                        _config.CustomPsuEfficiencyPercent = Math.Clamp(customEff, 40f, 100f);
                    }
                }
                else if (psuItem.Tag is PsuEfficiency eff)
                {
                    _config.PsuEfficiency = eff;
                    _config.CustomPsuEfficiencyPercent = null;
                }
            }

            // Tarifa escalonada
            _config.UseTieredPricing = ChkTiered.IsChecked == true;
            if (float.TryParse(TxtTier1Threshold.Text, out float t1))
            {
                _config.Tier1ThresholdKwh = Math.Max(0, t1);
            }
            if (float.TryParse(TxtTier2Price.Text.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out float t2))
            {
                _config.Tier2PricePerKwh = Math.Max(0, t2);
            }

            // Vista CLI
            if (CmbCliViewMode.SelectedItem is ComboBoxItem viewItem && viewItem.Tag != null)
            {
                _config.CliServerViewMode = viewItem.Tag.ToString() ?? "Full";
            }

            _config.CliShowAverages = ChkShowAverages.IsChecked == true;
            _config.AutoStartEnabled = ChkAutostart.IsChecked == true;
            _config.LowResourceMode = ChkLowResource.IsChecked == true;

            // Guardar en config.json
            _config.Save(AppPaths.ConfigPath);

            try
            {
                SystemHelper.SetAutoStart(_config.AutoStartEnabled);
            }
            catch { }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Error al guardar la configuración: {ex.Message}", "PowerMonitor", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
