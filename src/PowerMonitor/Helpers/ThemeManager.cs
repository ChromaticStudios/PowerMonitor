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
                _ => ( // ⚡ CHROMATIC NEON (Estándar oficial vibrante de Chromatic Studios)
                    Color.FromRgb(15, 11, 28),      // BgMain: #0F0B1C (Noche ultravioleta cósmica distintiva)
                    Color.FromRgb(28, 20, 52),      // BgCard: #1C1434 (Tarjeta violeta neón profundo y contrastado)
                    Color.FromRgb(124, 58, 237),    // BgBorder: #7C3AED (Borde violeta neón vibrante que resalta claramente)
                    Color.FromRgb(45, 32, 85),      // BgHover: #2D2055 (Hover eléctrico)
                    Color.FromRgb(255, 255, 255),   // TxtPrimary: Blanco puro brillante
                    Color.FromRgb(192, 160, 248),   // TxtMuted: #C0A0F8 (Lavanda luminoso legible)
                    Color.FromRgb(56, 189, 248),    // AccBlue: #38BDF8 (Cian neón eléctrico)
                    Color.FromRgb(15, 11, 28),      // TitleBar Stop 1
                    Color.FromRgb(46, 22, 78)       // TitleBar Stop 2: #2E164E (Degradé púrpura profundo)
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

            if (System.Windows.Application.Current != null)
            {
                System.Windows.Application.Current.Resources["BgMain"] = new SolidColorBrush(bgMain);
                System.Windows.Application.Current.Resources["BgCard"] = new SolidColorBrush(bgCard);
                System.Windows.Application.Current.Resources["BgBorder"] = new SolidColorBrush(bgBorder);
                System.Windows.Application.Current.Resources["BgHover"] = new SolidColorBrush(bgHover);
                System.Windows.Application.Current.Resources["TxtPrimary"] = new SolidColorBrush(txtPrimary);
                System.Windows.Application.Current.Resources["TxtMuted"] = new SolidColorBrush(txtMuted);
                System.Windows.Application.Current.Resources["AccBlue"] = new SolidColorBrush(accBlue);
                System.Windows.Application.Current.Resources["TitleBarBg"] = grad;
            }

            window.Background = new SolidColorBrush(bgMain);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ThemeManager] Error aplicando tema: {ex.Message}");
        }
    }
}
