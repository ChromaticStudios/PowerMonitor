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

        if (window.Resources["BgMain"] is SolidColorBrush b1) b1.Color = bgMain;
        if (window.Resources["BgCard"] is SolidColorBrush b2) b2.Color = bgCard;
        if (window.Resources["BgBorder"] is SolidColorBrush b3) b3.Color = bgBorder;
        if (window.Resources["BgHover"] is SolidColorBrush b4) b4.Color = bgHover;
        if (window.Resources["TxtPrimary"] is SolidColorBrush b5) b5.Color = txtPrimary;
        if (window.Resources["TxtMuted"] is SolidColorBrush b6) b6.Color = txtMuted;
        if (window.Resources["AccBlue"] is SolidColorBrush b7) b7.Color = accBlue;

        if (window.Resources["TitleBarBg"] is LinearGradientBrush bgTitle && bgTitle.GradientStops.Count >= 2)
        {
            bgTitle.GradientStops[0].Color = titleStop1;
            bgTitle.GradientStops[1].Color = titleStop2;
        }

        window.Background = new SolidColorBrush(bgMain);
    }
}
