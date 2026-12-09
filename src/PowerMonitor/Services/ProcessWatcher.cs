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
        // Shooters / Battle Royale
        "cs2", "csgo", "valorant-win64-shipping", "valorant", "r5apex", "r5apex_dx12", "fortniteclient-win64-shipping", "fortnite",
        "pubg", "tslgame", "warframe.x64", "rainbowsix", "rainbowsix_vulkan", "rainbowsix_extra", "rust", "rustclient",
        "overwatch", "thefinals", "discovery", "destiny2", "helldivers2", "squadgame", "arma3_x64", "arma3", "dayz_x64",
        "escapefromtarkov", "escapefromtarkov_befall", "enlisted", "t6mp", "t6sp", "cod", "bootstrapper", "modernwarfare", "blackops",
        "deadbydaylight-win64-shipping", "fallguys_client", "left4dead2", "hl2", "tf", "portal2", "brawlhalla",

        // MOBA / Strategy
        "league of legends", "leagueclientux", "dota2", "starcraft", "starcraft ii", "sc2",
        "civilizationvi", "civ6", "civ7", "hoi4", "ck3", "stellaris", "relichost", "aoe4", "cities", "cities2",

        // RPG / Action / Open World
        "gta5", "gtav", "playgtav", "rdr2", "witcher3", "cyberpunk2077", "starfield", "baldursgate3", "bg3", "bg3_dx11",
        "eldenring", "start_protected_game", "darksoulsiii", "darksoulsii", "darksoulsremastered", "sekiro", "armoredcore6",
        "liesofp-win64-shipping", "liesofp", "lotf2-win64-shipping", "remnant2-win64-shipping", "hogwartslegacy",
        "fallout4", "fallout76", "skyrimse", "tesv", "kingdomcome", "diabloiv", "wow", "wowclassic",
        "gow", "gowragnorok", "spiderman", "milesmorales", "ghosts", "horizonzerodawn", "horizonforbiddenwest",
        "monsterhunterworld", "monsterhunterrise", "monsterhunterwilds", "palworld-win64-shipping", "b1-win64-shipping", "b1",
        "genshinimpact", "starrail", "honkaistarrail", "zenlesszonezero", "client-win64-shipping",

        // Sports / Racing / Simulators
        "fifa22", "fifa23", "fc24", "fc25", "fc26", "nba2k24", "nba2k25", "rocketleague",
        "forzahorizon5", "forzahorizon4", "forzamotorsport", "eurotrucks2", "amtrucks", "acs", "assettocorsa",
        "beamng.drive.x64", "dirtrally2", "f1_23", "f1_24", "flightsimulator", "aces", "worldoftanks", "worldofwarships",
        "seaofthieves", "sotgame", "subnautica",

        // Sandbox / Indie
        "minecraft", "minecraft.windows", "javaw", "bedrock_server", "robloxplayerbeta", "roblox", "terraria",
        "stardew valley", "stardewmoddingapi", "lethal company", "phasmophobia", "among us", "unturned",
        "projectzomboid64", "geometrydash", "isaac", "hollow_knight", "celeste", "cuphead", "hades", "hades2",
        "slaythespire", "deadcells", "factorygame-win64-shipping", "factorygame", "fsd-win64-shipping", "fsd",
        "risk of rain 2", "osu!", "osu", "ts4_x64", "thesims4"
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

    private static readonly HashSet<string> _knownAgentExes = new(StringComparer.OrdinalIgnoreCase)
    {
        // Anthropic Claude
        "claudecode", "claude-code", "claude",
        // OpenCode & OpenHands
        "opencode", "open-code", "openhands", "devin",
        // Google & Antigravity
        "antigravity", "agy", "gemini", "gemini-cli", "language_server",
        // IDEs Agénticos
        "cursor", "windsurf", "code",
        // Agentes CLI & Terminal
        "aider", "goose", "goose-cli", "interpreter", "open-interpreter",
        "mentat", "sweep", "gpt-engineer", "gptengineer", "autogen", "crewai",
        // Extensiones y asistentes
        "cody", "tabby", "cline", "roo-cline", "continue", "github-copilot", "copilot",
        // Runners de Modelos Locales (Inferencia local para agentes)
        "ollama", "ollama_llama_server", "lmstudio", "jan", "localai",
        "text-generation-webui", "koboldcpp", "vllm", "llama-server", "llamacpp"
    };

    private static readonly HashSet<string> _knownAgentToolExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "csc", "dotnet", "node", "python", "powershell", "pwsh", "cmd", "git",
        "cargo", "rustc", "go", "msbuild", "cl", "gcc", "g++", "clang"
    };

    /// <summary>
    /// Lista de ejecutables de agentes añadidos manualmente por el usuario.
    /// </summary>
    public HashSet<string> CustomAgentExes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void RegisterDetectedGame(string gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return;
        string clean = gameName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? gameName[..^4] : gameName;
        lock (DetectedGamesHistory)
        {
            if (!DetectedGamesHistory.Contains(clean))
            {
                DetectedGamesHistory.Add(clean);
            }
        }
    }

    public string? DetectedGame { get; private set; }
    public string? DetectedMedia { get; private set; }
    public bool IsMediaActive => !string.IsNullOrEmpty(DetectedMedia);

    public string? DetectedAgent { get; private set; }
    public double DetectedAgentCpuPercent { get; private set; }
    public bool IsAgenticWorkflowWorking { get; private set; }
    public DateTime LastAgentActivityUtc { get; private set; } = DateTime.MinValue;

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

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        int flags,
        [Out] System.Text.StringBuilder lpExeName,
        ref int lpdwSize);

    private static bool IsGamePath(string path, string cleanExe)
    {
        if (cleanExe.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("steamwebhelper", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("steamservice", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("epicgameslauncher", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("riotclientservices", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("riotclientux", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("gog.galaxy", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("galaxyclient", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("unitycrashhandler64", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("unitycrashhandler32", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("crashreportclient", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("eaconnect_interface", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("origin", StringComparison.OrdinalIgnoreCase) ||
            cleanExe.Equals("eadesktop", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Epic Games\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Riot Games\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\GOG Games\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\GOG Galaxy\Games\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Ubisoft Game Launcher\games\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\EA Games\", StringComparison.OrdinalIgnoreCase);
    }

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
        string? foundAgent = null;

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

                    IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                    try
                    {
                        string? procFullPath = null;
                        if (hProc != IntPtr.Zero)
                        {
                            var pathSb = new System.Text.StringBuilder(512);
                            int pathLen = pathSb.Capacity;
                            if (QueryFullProcessImageName(hProc, 0, pathSb, ref pathLen))
                            {
                                procFullPath = pathSb.ToString();
                            }
                        }

                        bool isGame = _knownGameExes.Contains(clean)
                            || clean.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)
                            || clean.EndsWith("-Win32-Shipping", StringComparison.OrdinalIgnoreCase)
                            || (procFullPath != null && IsGamePath(procFullPath, clean));

                        if (isGame)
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
                        else if (_knownAgentExes.Contains(clean) || CustomAgentExes.Contains(clean) || CustomAgentExes.Contains(exe))
                        {
                            foundAgent = clean;
                        }

                        if (hProc != IntPtr.Zero && GetProcessTimes(hProc, out _, out _, out var kernel, out var user))
                        {
                            ulong totalTicks = ToTicks(kernel) + ToTicks(user);
                            currentTimes[pid] = totalTicks;
                            procNames[pid] = entry.szExeFile;
                        }
                    }
                    finally
                    {
                        if (hProc != IntPtr.Zero)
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
        double agentTotalCpu = 0.0;
        double toolTotalCpu = 0.0;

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

            if (procNames.TryGetValue(pid, out var pName))
            {
                string pClean = pName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? pName[..^4] : pName;
                if (_knownAgentExes.Contains(pClean))
                {
                    agentTotalCpu += delta;
                }
                else if (_knownAgentToolExes.Contains(pClean))
                {
                    toolTotalCpu += delta;
                }
            }
        }

        // Criterio de actividad real:
        // El agente debe estar consumiendo CPU real (>= 0.8%) o haber disparado herramientas
        // de compilación/ejecución (>= 1.5% en csc, dotnet, node, python, etc.).
        bool isAgentActiveNow = (agentTotalCpu >= 0.8) || (foundAgent != null && toolTotalCpu >= 1.5);
        if (isAgentActiveNow)
        {
            LastAgentActivityUtc = DateTime.UtcNow;
        }

        // Ventana de gracia de 15 segundos para cubrir pausas de red / streaming de LLM.
        // Si pasan 15s sin CPU en el agente ni herramientas, el flujo se considera OCIOSO.
        bool isWorkingDebounced = foundAgent != null && (DateTime.UtcNow - LastAgentActivityUtc).TotalSeconds <= 15.0;

        DetectedAgent = foundAgent != null ? FormatAgentName(foundAgent) : null;
        DetectedAgentCpuPercent = Math.Round(agentTotalCpu + toolTotalCpu, 1);
        IsAgenticWorkflowWorking = isWorkingDebounced;

        _prevTimes.Clear();
        foreach (var kvp in currentTimes)
            _prevTimes[kvp.Key] = kvp.Value;

        // Limpiar extensión .exe para nombre amigable
        if (topName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            topName = topName[..^4];

        return (topName, Math.Min(topPercent, 100.0));
    }

    public static string FormatAgentName(string rawName)
    {
        string lower = rawName.ToLowerInvariant();
        return lower switch
        {
            "claudecode" or "claude-code" => "Claude Code",
            "claude" => "Claude",
            "opencode" or "open-code" => "OpenCode",
            "openhands" => "OpenHands",
            "devin" => "Devin",
            "antigravity" => "Antigravity",
            "agy" => "Antigravity CLI",
            "gemini" or "gemini-cli" => "Gemini CLI",
            "language_server" => "Language Server (IA)",
            "cursor" => "Cursor",
            "windsurf" => "Windsurf",
            "code" => "VS Code (Agente)",
            "aider" => "Aider",
            "goose" or "goose-cli" => "Goose AI",
            "interpreter" or "open-interpreter" => "Open Interpreter",
            "cody" => "Sourcegraph Cody",
            "cline" or "roo-cline" => "Cline",
            "continue" => "Continue.dev",
            "copilot" or "github-copilot" => "GitHub Copilot",
            "ollama" or "ollama_llama_server" => "Ollama",
            "lmstudio" => "LM Studio",
            "jan" => "Jan AI",
            "vllm" => "vLLM",
            _ => char.ToUpper(rawName[0]) + (rawName.Length > 1 ? rawName[1..] : "")
        };
    }
}
