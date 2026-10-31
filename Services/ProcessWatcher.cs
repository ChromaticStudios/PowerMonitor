using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace PowerMonitor.Services;

/// <summary>
/// Detecta qué proceso consume más CPU en tiempo real y reconoce juegos activos.
/// Utiliza APIs nativas de Win32 (Toolhelp32Snapshot + GetProcessTimes)
/// con overhead prácticamente nulo (<0.05% CPU, 0 allocations de objetos Process).
/// </summary>
public sealed class ProcessWatcher
{
    private readonly Dictionary<int, ulong> _prevTimes = new(256);
    private DateTime _prevMeasure = DateTime.UtcNow;

    private static readonly HashSet<int> _systemPids = new() { 0, 4 };
    private static readonly HashSet<string> _knownGameExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "cs2", "csgo", "valorant-win64-shipping", "valorant", "league of legends", "leagueclientux",
        "dota2", "r5apex", "fortniteclient-win64-shipping", "fortnite", "gta5", "gtav", "witcher3",
        "cyberpunk2077", "eldenring", "minecraft", "javaw", "bedrock_server", "overwatch",
        "rocketleague", "starfield", "helldivers2", "destiny2", "fifa23", "fc24", "fc25",
        "deadbydaylight-win64-shipping", "genshinimpact", "starrail", "honkaistarrail",
        "pubg", "tslgame", "warframe.x64", "rainbowsix", "rainbowsix_vulkan", "rust",
        "forzahorizon5", "forzahorizon4", "baldursgate3", "bg3", "bg3_dx11", "fallguys_client",
        "robloxplayerbeta", "terraria", "palworld-win64-shipping", "seaofthieves"
    };

    /// <summary>
    /// Lista de ejecutables de juegos añadidos manualmente por el usuario.
    /// </summary>
    public HashSet<string> CustomGameExes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Historial de juegos detectados durante la sesión actual para facilitar su gestión.
    /// </summary>
    public List<string> DetectedGamesHistory { get; } = new();

    private static readonly HashSet<string> _knownMediaExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "mpc-hc", "mpc-hc64", "mpc-be", "mpc-be64", "potplayer", "potplayermini64",
        "netflix", "stremio", "kodi", "plex", "plexmediaplayer", "primevideo", "disneyplus",
        "spotify", "deezer", "foobar2000", "aimp"
    };

    public string? DetectedGame { get; private set; }
    public string? DetectedMedia { get; private set; }
    public bool IsMediaActive => !string.IsNullOrEmpty(DetectedMedia);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);
    private const int QUNS_APP = 5; // Aplicación en pantalla completa (ej: video/película)
    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct PROCESSENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(
        IntPtr hProcess,
        out FILETIME lpCreationTime,
        out FILETIME lpExitTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    private static ulong ToTicks(in FILETIME ft) =>
        ((ulong)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;

    public (string Name, double CpuPercent) GetTopProcess()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - _prevMeasure).TotalSeconds;
        _prevMeasure = now;

        if (elapsed < 0.1) return ("---", 0);

        int myPid = Environment.ProcessId;
        IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return ("---", 0);

        var currentTimes = new Dictionary<int, ulong>(256);
        var procNames = new Dictionary<int, string>(256);
        string? foundGame = null;
        string? foundMedia = null;

        try
        {
            var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };

            if (Process32First(snapshot, ref entry))
            {
                do
                {
                    int pid = (int)entry.th32ProcessID;
                    if (pid == myPid || _systemPids.Contains(pid)) continue;

                    string exe = entry.szExeFile;
                    string clean = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
                    if (_knownGameExes.Contains(clean) || CustomGameExes.Contains(clean) || CustomGameExes.Contains(exe))
                    {
                        foundGame = clean;
                        lock (DetectedGamesHistory)
                        {
                            if (!DetectedGamesHistory.Contains(clean))
                            {
                                DetectedGamesHistory.Add(clean);
                            }
                        }
                    }
                    else if (_knownMediaExes.Contains(clean))
                    {
                        foundMedia = clean;
                    }

                    IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                    if (hProc == IntPtr.Zero) continue;

                    try
                    {
                        if (GetProcessTimes(hProc, out _, out _, out var kernel, out var user))
                        {
                            ulong totalTicks = ToTicks(kernel) + ToTicks(user);
                            currentTimes[pid] = totalTicks;
                            procNames[pid] = entry.szExeFile;
                        }
                    }
                    finally
                    {
                        CloseHandle(hProc);
                    }
                } while (Process32Next(snapshot, ref entry));
            }
        }
        catch { }
        finally
        {
            CloseHandle(snapshot);
        }

        DetectedGame = foundGame;
        if (string.IsNullOrEmpty(foundGame) && string.IsNullOrEmpty(foundMedia))
        {
            try
            {
                if (SHQueryUserNotificationState(out int qState) == 0 && qState == QUNS_APP)
                {
                    foundMedia = "Reproducción de Video / Pantalla Completa";
                }
            }
            catch { }
        }
        DetectedMedia = foundMedia;

        string topName = "---";
        double topPercent = 0;
        int procCount = Environment.ProcessorCount;

        foreach (var (pid, ticks) in currentTimes)
        {
            if (!_prevTimes.TryGetValue(pid, out var prevTicks)) continue;
            if (ticks < prevTicks) continue;

            // Intervalos de 100ns (1 segundo = 10,000,000 ticks)
            double cpuSeconds = (ticks - prevTicks) / 10_000_000.0;
            double delta = (cpuSeconds / (elapsed * procCount)) * 100.0;

            if (delta > topPercent)
            {
                topPercent = delta;
                topName = procNames.TryGetValue(pid, out var n) ? n : "---";
            }
        }

        _prevTimes.Clear();
        foreach (var kvp in currentTimes)
            _prevTimes[kvp.Key] = kvp.Value;

        // Limpiar extensión .exe para nombre amigable
        if (topName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            topName = topName[..^4];

        return (topName, Math.Min(topPercent, 100.0));
    }
}
