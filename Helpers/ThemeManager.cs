using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace PowerMonitor.Helpers;

public static class ThemeManager
{
    public const string THEME_NEON = "ChromaticNeon";
    public const string THEME_DARK = "Dark";
    public const string THEME_OLED = "OLED";

    public static void ApplyTheme(string themeName, Window window)
    {
        if (window == null) return;

        try
        {
            var (bgMain, bgCard, bgBorder, bgHover, txtPrimary, txtMuted, accBlue, titleStop1, titleStop2) = themeName switch
            {
                THEME_OLED => (
                    Color.FromRgb(0, 0, 0),         // BgMain: Negro absoluto
                    Color.FromRgb(10, 10, 10),      // BgCard
                    Color.FromRgb(30, 30, 30),      // BgBorder
                    Color.FromRgb(20, 20, 20),      // BgHover
                    Color.FromRgb(245, 245, 245),   // TxtPrimary
                    Color.FromRgb(140, 140, 140),   // TxtMuted
                    Color.FromRgb(56, 189, 248),    // AccBlue (Sky 400)
                    Color.FromRgb(0, 0, 0),
                    Color.FromRgb(10, 10, 10)
                ),
                THEME_DARK => (
                    Color.FromRgb(13, 17, 23),      // BgMain (Dark Slate estándar)
                    Color.FromRgb(22, 27, 34),      // BgCard
                    Color.FromRgb(48, 54, 61),      // BgBorder
                    Color.FromRgb(33, 38, 45),      // BgHover
                    Color.FromRgb(230, 237, 243),   // TxtPrimary
                    Color.FromRgb(139, 148, 158),   // TxtMuted
                    Color.FromRgb(88, 166, 255),    // AccBlue
                    Color.FromRgb(1, 4, 9),
                    Color.FromRgb(13, 17, 23)
                ),
                _ => ( // ⚡ CHROMATIC NEON (Estándar oficial inspirado en la identidad de Chromatic Studios)
                    Color.FromRgb(10, 13, 24),      // BgMain: #0A0D18 (Noche cósmica profunda)
                    Color.FromRgb(17, 22, 40),      // BgCard: #111628 (Medianoche estelar)
                    Color.FromRgb(45, 35, 80),      // BgBorder: #2D2350 (Borde violeta neón sutil)
                    Color.FromRgb(26, 32, 53),      // BgHover: #1A2035
                    Color.FromRgb(255, 255, 255),   // TxtPrimary: Blanco puro
                    Color.FromRgb(143, 160, 188),   // TxtMuted: #8FA0BC (Gris celeste armónico)
                    Color.FromRgb(80, 167, 255),    // AccBlue: #50A7FF (Azul eléctrico del lazo izquierdo)
                    Color.FromRgb(10, 13, 24),      // TitleBar Stop 1
                    Color.FromRgb(29, 20, 56)       // TitleBar Stop 2: #1D1438 (Aurora violeta mística)
                )
            };

            // En WPF los recursos definidos en XAML se congelan (IsFrozen=true).
            // Para cambiar de tema sin generar InvalidOperationException se reasigna
            // una nueva instancia de SolidColorBrush en el ResourceDictionary.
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
