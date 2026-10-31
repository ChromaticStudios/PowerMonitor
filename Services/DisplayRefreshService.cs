using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PowerMonitor.Services;

/// <summary>
/// Control dinámico de tasa de refresco (Hz) de la pantalla, televisores (24/30/50/60/120/144Hz),
/// detección de inactividad de usuario y apagado inteligente de monitor.
/// </summary>
public class RefreshRateOption
{
    public int? Hz { get; set; }
    public string Display { get; set; } = "";
    public override string ToString() => Display;
}

public static class DisplayRefreshService
{
    private const int ENUM_CURRENT_SETTINGS = -1;
    private const int CDS_UPDATEREGISTRY = 0x01;
    private const int CDS_TEST = 0x02;
    private const int DISP_CHANGE_SUCCESSFUL = 0;
    private const int DM_DISPLAYFREQUENCY = 0x00400000;

    private const uint WM_SYSCOMMAND = 0x0112;
    private static readonly IntPtr SC_MONITORPOWER = (IntPtr)0xF170;
    private static readonly IntPtr MONITOR_OFF = (IntPtr)2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int EnumDisplaySettings(string? lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static int GetCurrentRefreshRate()
    {
        try
        {
            var devMode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref devMode) != 0)
            {
                return devMode.dmDisplayFrequency;
            }
        }
        catch { }
        return 60;
    }

    public static List<int> GetSupportedRefreshRates()
    {
        var rates = new SortedSet<int>();
        try
        {
            var current = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref current) != 0)
            {
                rates.Add(current.dmDisplayFrequency);
            }

            var mode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            int index = 0;
            while (EnumDisplaySettings(null, index, ref mode) != 0)
            {
                if (mode.dmDisplayFrequency > 0)
                {
                    rates.Add(mode.dmDisplayFrequency);
                }
                index++;
            }
        }
        catch { }

        // Frecuencias base de TV y Monitores Gaming para garantizar que el usuario pueda seleccionarlas
        rates.Add(24);
        rates.Add(30);
        rates.Add(60);
        rates.Add(120);
        rates.Add(144);

        if (rates.Count == 0) rates.Add(60);
        return new List<int>(rates);
    }

    public static List<RefreshRateOption> GetSupportedRefreshRateOptions(bool includeNoChange = false)
    {
        var result = new List<RefreshRateOption>();
        if (includeNoChange)
        {
            result.Add(new RefreshRateOption { Hz = null, Display = "— Sin cambio —" });
        }

        var rates = new SortedSet<int>(GetSupportedRefreshRates());

        foreach (var r in rates)
        {
            string label = r switch
            {
                23 => "23.98 Hz (TV NTSC / Ultra Ahorro)",
                24 => "24 Hz (Cine / TV 24p)",
                25 => "25 Hz (PAL TV)",
                29 => "29.97 Hz (TV NTSC Ahorro)",
                30 => "30 Hz (TV Ahorro)",
                50 => "50 Hz (PAL TV)",
                56 => "56 Hz",
                59 => "59.94 Hz (TV NTSC)",
                60 => "60 Hz (Estándar Ahorro)",
                70 => "70 Hz",
                75 => "75 Hz (Fluidez)",
                100 => "100 Hz (Fluido)",
                120 => "120 Hz (Gaming / TV OLED)",
                144 => "144 Hz (Gaming Pro)",
                165 => "165 Hz (Gaming Ultra)",
                240 => "240 Hz (Esports)",
                360 => "360 Hz (Esports)",
                _ => $"{r} Hz"
            };

            result.Add(new RefreshRateOption
            {
                Hz = r,
                Display = label
            });
        }

        return result;
    }

    public static bool SetRefreshRate(int targetHz)
    {
        if (targetHz <= 0) return false;
        try
        {
            var devMode = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
            if (EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref devMode) == 0)
                return false;

            if (devMode.dmDisplayFrequency == targetHz)
                return true;

            var supported = GetSupportedRefreshRates();
            int effectiveHz = targetHz;
            if (!supported.Contains(targetHz))
            {
                if (targetHz < supported[0])
                {
                    effectiveHz = supported[0];
                }
                else
                {
                    int closest = supported[0];
                    int minDiff = Math.Abs(targetHz - closest);
                    foreach (var s in supported)
                    {
                        int diff = Math.Abs(targetHz - s);
                        if (diff < minDiff)
                        {
                            minDiff = diff;
                            closest = s;
                        }
                    }
                    effectiveHz = closest;
                }
            }

            devMode.dmDisplayFrequency = effectiveHz;
            devMode.dmFields = DM_DISPLAYFREQUENCY;

            int testResult = ChangeDisplaySettingsEx(null, ref devMode, IntPtr.Zero, CDS_TEST, IntPtr.Zero);
            if (testResult == DISP_CHANGE_SUCCESSFUL)
            {
                int applyResult = ChangeDisplaySettingsEx(null, ref devMode, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
                return applyResult == DISP_CHANGE_SUCCESSFUL;
            }
        }
        catch { }

        return false;
    }

    public static double GetIdleSeconds()
    {
        try
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref lii))
            {
                uint currentTick = (uint)Environment.TickCount;
                uint elapsedMillis = currentTick >= lii.dwTime ? currentTick - lii.dwTime : (uint.MaxValue - lii.dwTime + currentTick);
                return elapsedMillis / 1000.0;
            }
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Pone la pantalla o TV en suspensión (pantalla negra / reposo) para ahorrar entre 25W y 85W al instante.
    /// Al mover el mouse o tocar cualquier tecla, Windows la reenciende inmediatamente.
    /// </summary>
    public static void TurnOffScreen()
    {
        try
        {
            SendMessage((IntPtr)0xFFFF, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
        }
        catch { }
    }
}
