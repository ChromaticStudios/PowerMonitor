using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace PowerMonitor.Services;

/// <summary>
/// Control dinámico de tasa de refresco (Hz) de la pantalla, televisores (24/30/50/60/120/144Hz),
/// detección de inactividad de usuario, estado de alimentación de pantalla (Display Power API),
/// detección de about:blank / pantalla en negro y apagado inteligente de monitor.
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

    public static bool IsScreenOff { get; internal set; } = false;
    public static bool IsDisplayPoweredOn => !IsScreenOff;
    public static int DisplayPowerState { get; internal set; } = 1; // 0 = Off, 1 = On, 2 = Dimmed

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
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int informationLevel, IntPtr inputBuffer, uint inputBufferSize, out uint outputBuffer, uint outputBufferSize);

    [DllImport("user32.dll")]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    private static readonly HashSet<string> _mediaExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini64",
        "netflix", "stremio", "kodi", "plex", "plexmediaplayer", "primevideo", "disneyplus",
        "spotify", "deezer", "foobar2000", "aimp", "tidal"
    };

    private static readonly string[] _mediaTitleKeywords = new[]
    {
        "YouTube", "Netflix", "Twitch", "Prime Video", "Disney+", "Star+",
        "Crunchyroll", "Kick.com", "VLC", "Spotify", "Plex", "Kodi"
    };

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
                double sec = elapsedMillis / 1000.0;
                if (sec < 2.0) IsScreenOff = false;
                return sec;
            }
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// Detecta si la ventana activa en primer plano es una pestaña en blanco (about:blank).
    /// </summary>
    public static bool IsActiveWindowAboutBlank()
    {
        try
        {
            IntPtr fgHwnd = GetForegroundWindow();
            if (fgHwnd != IntPtr.Zero)
            {
                var sb = new StringBuilder(256);
                if (GetWindowText(fgHwnd, sb, 256) > 0)
                {
                    string title = sb.ToString();
                    if (title.IndexOf("about:blank", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Comprueba si la pantalla está actualmente en negro puro (muestreo de 16 píxeles en ~0.01ms) o en about:blank.
    /// Permite a PowerMonitor saber si se está proyectando video o si sólo está en negro o vacío para reducir consumo.
    /// </summary>
    public static bool IsScreenContentBlackOrBlank()
    {
        if (IsActiveWindowAboutBlank()) return true;

        try
        {
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    int w = GetSystemMetrics(SM_CXSCREEN);
                    int h = GetSystemMetrics(SM_CYSCREEN);
                    if (w > 100 && h > 100)
                    {
                        int[] xs = [w / 5, 2 * w / 5, 3 * w / 5, 4 * w / 5];
                        int[] ys = [h / 5, 2 * h / 5, 3 * h / 5, 4 * h / 5];

                        foreach (int x in xs)
                        {
                            foreach (int y in ys)
                            {
                                uint color = GetPixel(hdc, x, y);
                                if (color == 0xFFFFFFFF) continue;
                                byte r = (byte)(color & 0xFF);
                                byte g = (byte)((color >> 8) & 0xFF);
                                byte b = (byte)((color >> 16) & 0xFF);

                                if (r > 15 || g > 15 || b > 15)
                                {
                                    return false; // Contenido visible iluminado
                                }
                            }
                        }

                        return true; // Todos los puntos muestreados son negros
                    }
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }
        catch { }

        return false;
    }

    private static volatile bool _cachedMediaPlaying = false;
    private static DateTime _lastMediaCheckTime = DateTime.MinValue;
    private static int _mediaCheckInFlight = 0;
    private static GlobalSystemMediaTransportControlsSessionManager? _sessionManager;

    private static volatile bool _cachedAudioPlaying = false;
    private static DateTime _lastAudioCheckTime = DateTime.MinValue;
    private static DateTime _lastAudioActiveTime = DateTime.MinValue;

    /// <summary>
    /// Consulta la API oficial de Windows (GlobalSystemMediaTransportControlsSessionManager)
    /// de forma no bloqueante con instancia cacheada para comprobar si hay multimedia en Playing.
    /// </summary>
    public static bool IsWindowsMediaPlaying()
    {
        if ((DateTime.UtcNow - _lastMediaCheckTime).TotalMilliseconds >= 1000
            && System.Threading.Interlocked.CompareExchange(ref _mediaCheckInFlight, 1, 0) == 0)
        {
            _lastMediaCheckTime = DateTime.UtcNow;
            _ = Task.Run(async () =>
            {
                try
                {
                    var mgr = _sessionManager;
                    if (mgr == null)
                    {
                        mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ConfigureAwait(false);
                        _sessionManager = mgr;
                    }

                    bool playing = false;
                    var cur = mgr?.GetCurrentSession();
                    if (cur?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        playing = true;
                    }
                    else if (mgr != null)
                    {
                        foreach (var s in mgr.GetSessions())
                        {
                            if (s?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                            {
                                playing = true;
                                break;
                            }
                        }
                    }

                    _cachedMediaPlaying = playing;
                }
                catch
                {
                    _sessionManager = null;
                }
                finally
                {
                    System.Threading.Interlocked.Exchange(ref _mediaCheckInFlight, 0);
                }
            });
        }

        return _cachedMediaPlaying;
    }

    private static void ReleaseComSafe(object? obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
        {
            try { Marshal.FinalReleaseComObject(obj); } catch { }
        }
    }

    /// <summary>
    /// Detecta si hay audio sonando en el sistema (YouTube, Spotify, reproductor de video, reuniones, juegos).
    /// Libera explícitamente cada RCW COM y mantiene una ventana de gracia breve para pausas.
    /// </summary>
    public static bool IsAudioPlaying()
    {
        if ((DateTime.UtcNow - _lastAudioCheckTime).TotalMilliseconds < 750)
        {
            return _cachedAudioPlaying || (DateTime.UtcNow - _lastAudioActiveTime).TotalSeconds < 8.0;
        }
        _lastAudioCheckTime = DateTime.UtcNow;

        bool detected = false;
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            var meterGuid = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");

            // Recorrer roles: 0 (Console/Juegos/Apps), 1 (Multimedia/Videos/Música), 2 (Comunicaciones)
            for (int role = 0; role <= 2; role++)
            {
                IMMDevice? device = null;
                object? meterObj = null;
                try
                {
                    if (enumerator.GetDefaultAudioEndpoint(0, role, out device) == 0 && device != null)
                    {
                        if (device.Activate(ref meterGuid, 1, IntPtr.Zero, out meterObj) == 0 && meterObj is IAudioMeterInformation meter)
                        {
                            if (meter.GetPeakValue(out float peak) == 0 && peak > 0.005f)
                            {
                                _lastAudioActiveTime = DateTime.UtcNow;
                                detected = true;
                                break;
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    ReleaseComSafe(meterObj);
                    ReleaseComSafe(device);
                }
            }
        }
        catch { }
        finally
        {
            ReleaseComSafe(enumerator);
        }

        _cachedAudioPlaying = detected;
        return detected || (DateTime.UtcNow - _lastAudioActiveTime).TotalSeconds < 8.0;
    }

    /// <summary>
    /// Comprueba si hay audio activo en el sistema, sesión GSMTC en reproducción, o reproductor en primer plano.
    /// Si el usuario está enfocado en about:blank, devuelve false para permitir reposo y ahorro inmediato.
    /// </summary>
    /// <summary>
    /// Comprueba si algún proceso del sistema (navegadores Chrome/Edge/Firefox, reproductores VLC/MPC, etc.)
    /// ha solicitado activamente mantener la pantalla encendida (ES_DISPLAY_REQUIRED = 0x2).
    /// Esto es vital porque Windows lo reporta incluso cuando el video se está reproduciendo 100% muteado o sin sonido.
    /// </summary>
    public static bool IsSystemDisplayRequiredActive()
    {
        try
        {
            uint res = CallNtPowerInformation(16, IntPtr.Zero, 0, out uint state, sizeof(uint));
            if (res == 0 && (state & 0x00000002) != 0)
            {
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Detecta si la ventana en primer plano está en modo Pantalla Completa (Full Screen),
    /// como ocurre al ver un video en YouTube (tecla F), Netflix, Twitch, VLC o presentaciones.
    /// Excluye el escritorio de Windows y la barra de tareas.
    /// </summary>
    public static bool IsForegroundWindowFullScreen()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            var sbClass = new StringBuilder(256);
            GetClassName(hwnd, sbClass, 256);
            string className = sbClass.ToString();
            if (className == "Progman" || className == "WorkerW" || className == "Shell_TrayWnd") return false;

            if (!GetWindowRect(hwnd, out var winRect)) return false;

            IntPtr hMonitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (hMonitor == IntPtr.Zero) return false;

            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMonitor, ref mi)) return false;

            return winRect.Left <= mi.rcMonitor.Left &&
                   winRect.Top <= mi.rcMonitor.Top &&
                   winRect.Right >= mi.rcMonitor.Right &&
                   winRect.Bottom >= mi.rcMonitor.Bottom;
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Detecta si la ventana en primer plano pertenece a un reproductor multimedia conocido (VLC, MPC, PotPlayer, Stremio)
    /// o si el título de la ventana corresponde a un sitio de streaming activo (YouTube, Twitch, Netflix, Prime Video, Disney+).
    /// </summary>
    public static bool IsForegroundWindowVideoOrMedia()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != 0)
            {
                try
                {
                    var proc = Process.GetProcessById((int)pid);
                    if (_mediaExes.Contains(proc.ProcessName)) return true;
                }
                catch { }
            }

            var sbTitle = new StringBuilder(512);
            if (GetWindowText(hwnd, sbTitle, 512) > 0)
            {
                string title = sbTitle.ToString();
                foreach (var kw in _mediaTitleKeywords)
                {
                    if (title.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    public static bool IsAudioOrMediaPlaying()
    {
        // 0. Si el usuario está enfocado en about:blank o pantalla vacía, permitir reposo de pantalla
        if (IsActiveWindowAboutBlank()) return false;

        // 1. Audio activo audible en parlantes o auriculares
        if (IsAudioPlaying()) return true;

        // 2. Video activo en el sistema aunque esté muteado (ES_DISPLAY_REQUIRED registrado en el kernel NT)
        if (IsSystemDisplayRequiredActive()) return true;

        // 3. Sesión multimedia activa de Windows en reproducción (GSMTC Playing)
        if (IsWindowsMediaPlaying()) return true;

        // 4. Ventana activa en pantalla completa (cine, video, presentaciones, juego)
        if (IsForegroundWindowFullScreen()) return true;

        // 5. Reproductor de video o plataforma de streaming en primer plano
        if (IsForegroundWindowVideoOrMedia()) return true;

        return false;
    }

    /// <summary>
    /// Pone la pantalla o TV en suspensión (pantalla negra / reposo) para ahorrar entre 25W y 85W al instante.
    /// Si force == false, comprueba antes si hay audio o reproducción de video/medios en marcha para no interrumpir al usuario.
    /// Al mover el mouse o tocar cualquier tecla, Windows la reenciende inmediatamente.
    /// </summary>
    public static void TurnOffScreen(bool force = false, IntPtr? windowHandle = null)
    {
        try
        {
            if (!force && IsAudioOrMediaPlaying())
            {
                return;
            }

            IsScreenOff = true;

            IntPtr hwnd = windowHandle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                SendMessage(hwnd, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
                PostMessage(hwnd, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
            }

            // Broadcast para suspender pantalla en Windows 10/11
            PostMessage((IntPtr)0xFFFF, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
            SendMessage((IntPtr)0xFFFF, WM_SYSCOMMAND, SC_MONITORPOWER, MONITOR_OFF);
        }
        catch { }
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid id, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object interfacePointer);
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float peak);
    }
}
