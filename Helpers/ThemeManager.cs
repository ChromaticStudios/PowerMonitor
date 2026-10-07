using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace PowerMonitor.Helpers;

public static class ThemeManager
{
    public const string THEME_DARK = "Dark";
    public const string THEME_OLED = "OLED";
    public const string THEME_NEON = "ChromaticNeon";

    public static void ApplyTheme(string themeName, Window window)
    {
        if (window == null) return;

        try
        {
            var (bgMain, bgCard, bgBorder, bgHover, txtPrimary, txtMuted, accBlue, titleStop1, titleStop2) = themeName switch
            {
                THEME_OLED => (
                    Color.FromRgb(0, 0, 0),         // BgMain
                    Color.FromRgb(10, 10, 10),      // BgCard
                    Color.FromRgb(30, 30, 30),      // BgBorder
                    Color.FromRgb(20, 20, 20),      // BgHover
                    Color.FromRgb(245, 245, 245),   // TxtPrimary
                    Color.FromRgb(140, 140, 140),   // TxtMuted
                    Color.FromRgb(56, 189, 248),    // AccBlue (Sky 400)
                    Color.FromRgb(0, 0, 0),
                    Color.FromRgb(10, 10, 10)
                ),
                THEME_NEON => (
                    Color.FromRgb(10, 9, 21),       // BgMain
                    Color.FromRgb(19, 17, 39),      // BgCard
                    Color.FromRgb(55, 48, 100),     // BgBorder
                    Color.FromRgb(32, 28, 60),      // BgHover
                    Color.FromRgb(255, 255, 255),   // TxtPrimary
                    Color.FromRgb(170, 165, 210),   // TxtMuted
                    Color.FromRgb(0, 229, 255),     // AccBlue (Cyan Neón)
                    Color.FromRgb(15, 12, 35),
                    Color.FromRgb(28, 20, 60)
                ),
                _ => ( // Dark Slate estándar
                    Color.FromRgb(13, 17, 23),      // BgMain
                    Color.FromRgb(22, 27, 34),      // BgCard
                    Color.FromRgb(48, 54, 61),      // BgBorder
                    Color.FromRgb(33, 38, 45),      // BgHover
                    Color.FromRgb(230, 237, 243),   // TxtPrimary
                    Color.FromRgb(139, 148, 158),   // TxtMuted
                    Color.FromRgb(88, 166, 255),    // AccBlue
                    Color.FromRgb(1, 4, 9),
                    Color.FromRgb(13, 17, 23)
                )
            };

            // En WPF los recursos definidos en XAML se congelan (IsFrozen=true).
            // Para cambiar de tema sin generar InvalidOperationException se debe reasignar
            // una nueva instancia de SolidColorBrush en el ResourceDictionary en lugar de mutar .Color.
            window.Resources["BgMain"] = new SolidColorBrush(bgMain);
            window.Resources["BgCard"] = new SolidColorBrush(bgCard);
            window.Resources["BgBorder"] = new SolidColorBrush(bgBorder);
            window.Resources["BgHover"] = new SolidColorBrush(bgHover);
            window.Resources["TxtPrimary"] = new SolidColorBrush(txtPrimary);
            window.Resources["TxtMuted"] = new SolidColorBrush(txtMuted);
            window.Resources["AccBlue"] = new SolidColorBrush(accBlue);

            var grad = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 0) };
            grad.GradientStops.Add(new GradientStop(titleStop1, 0));
            grad.GradientStops.Add(new GradientStop(titleStop2, 1));
            window.Resources["TitleBarBg"] = grad;

            window.Background = new SolidColorBrush(bgMain);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ThemeManager] Error aplicando tema: {ex.Message}");
        }
    }
}
