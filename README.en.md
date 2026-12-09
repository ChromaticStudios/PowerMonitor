# ⚡ PowerMonitor (v0.4.1)

> **Real-time hardware power telemetry, solar battery analytics, local HTTP/MCP API, and fleet hub for Windows.**  
> Developed by **Chromatic Studios**.

**[English](README.en.md) | [Español](README.md)**

[![Version](https://img.shields.io/badge/version-0.4.1-purple.svg)](https://github.com/ChromaticStudios/PowerMonitor/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20%7C%20Server-0078D6.svg)](https://microsoft.com)
[![Framework](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/license-GPLv3-blue.svg)](LICENSE)
[![Installer](https://img.shields.io/badge/package-WiX%20MSI%20x64-brightgreen.svg)](https://github.com/ChromaticStudios/PowerMonitor/releases/latest)

---

## 🧭 Two Editions for Every Requirement

PowerMonitor 0.4.1 ships in two purpose-built editions:

| Feature | 🖥️ Desktop Edition (`PowerMonitor.exe`) | ⚡ Headless Edition (`PowerMonitor.Headless.exe`) |
|---|---|---|
| **Target Audience** | Gamers, content creators, power users | Servers, render farms, workstations, corporate fleets |
| **Interface** | Modern WPF dashboard, animated charts, live themes | Native console engine + interactive terminal menu |
| **Memory Footprint** | ~60-80 MB (open) / **15-20 MB** (tray background) | **12-18 MB total RAM** |
| **CPU Usage** | 0.1% - 0.5% (rendering) / **0.0%** (in tray) | **0.00% - 0.02%** |
| **Visual Tools** | Taskbar widget, Mini-HUD (`Ctrl+Shift+P`), LiveCharts | Real-time live ASCII tables (`Full`, `Compact`, `Detailed`, `Minimal`) |
| **Fleet Monitoring** | Integrated via CLI (`powermonitor server/client`) | Dedicated lightweight client agent & high-concurrency fleet hub |
| **Background Mode** | Minimized to Windows System Tray | Daemon mode (`--silent`) or native Windows Service |
| **Graphics Subsystem**| DirectX, SkiaSharp, LiveCharts2, WPF | **Zero GUI dependencies** (runs on Windows Server Core) |

---

## 🖥️ 1. PowerMonitor Desktop Edition (GUI)

- **🎨 Live Themes:**
  - **Chromatic Neon:** Official Chromatic Studios cyberpunk palette (`#7C3AED` neon purple, `#0F0B1C` cosmic black, `#38BDF8` electric cyan).
  - **Dark Slate:** Balanced professional slate grey.
  - **OLED Pure:** Pitch black `#000000` for OLED displays.
- **⚡ Taskbar Widget:**
  - Discreet, docked indicator resting beside the Windows taskbar clock for glanceable power monitoring.
- **🎮 Gaming HUD & In-Game OSD:**
  - Global shortcut `Ctrl + Shift + P` to summon the translucent gaming overlay.
  - Native integration with RivaTuner Statistics Server (RTSS) and Discord Rich Presence.
- **☀️ Solar Mode, Battery & Open-Meteo Weather:**
  - Real-time PV generation tracking, net battery balance (`Surplus / Deficit`), chemistry-aware DoD reserve (**LiFePO4 / Li-Ion 10%**, **Lead-Acid / Gel 45%**), charge ETA to `100%`, and offline daytime recharge estimation while the PC was off or sleeping.
  - **Open-Meteo** weather integration automatically derates solar generation during rain, drizzle, clouds, or storms (`5%–16%` during rain), with instant manual weather presets.
- **🌐 Local HTTP REST API (`:52415`), Zero-UAC CLI & MCP Server:**
  - Dual-stack (`127.0.0.1` + `[::1]`) local JSON API accessible without Administrator privileges (`/api/battery`, `/api/solar`, `/api/status`, `/api/health`).
  - Zero-UAC companion binary (`powermonitor-cli.exe`) and `powermonitor get_watts [--json|--raw]` command for terminals and AI sandboxes.
  - Zero-dependency Node 18+ **MCP Server** at [`mcp/powermonitor-mcp.mjs`](mcp/powermonitor-mcp.mjs) (`get_battery`, `get_status`, `can_run_task`).
- **📊 Analytics & Billing:**
  - Historical tabs: Today, Week, Month, and Year with min, avg, and peak metrics.
  - Tiered tariff calculations (e.g. subsidized 400 kWh thresholds) and one-click CSV export (with UTF-8 BOM).

---

## ⚡ 2. PowerMonitor Headless Edition (CLI & Enterprise)

Designed for 24/7 server stability, corporate power audits, and large fleet deployments:

### A) Interactive Terminal Menu on Double-Click
Double-clicking `PowerMonitor.Headless.exe` in Windows Explorer opens an interactive console that **stays open**:

```text
==========================================================================
  POWERMONITOR HEADLESS (0.4.1) — NATIVE CONSOLE ENGINE
  Chromatic Studios | Enterprise Edition (Zero UI dependencies)
==========================================================================
  [1] Start Central Server (Fleet Hub with live metrics)
  [2] Start Client Agent (Stream telemetry from this PC)
  [3] Monitor Local PC Live (Real-time Watts stream)
  [4] Quick Hardware Snapshot (Single-shot reading)
  [5] Configure Electricity Tariffs and Usage Hours
  [6] Run Client in Silent Background Daemon (--silent)
  [Q] Exit
==========================================================================
```

### B) Central Fleet Hub (`powermonitor server`)
Aggregates telemetry from all machines on your local network or VPN in real time. Features **4 adaptable table modes**:

1. **`Full` (Default or `--full`):** Shows CPU, GPU, Current Watts, Average Watts per PC, and fleet-wide summary.
2. **`Compact` (`--compact`):** Narrow display under 60 columns (`NODE`, `CURRENT`, `AVG`, `STATUS`).
3. **`Detailed` (`--detailed`):** In-depth audit displaying **`CURRENT`**, **`MIN`**, **`AVG`**, and **`MAX`** for each node and fleet.
4. **`Minimal` (`--minimal`):** High-level executive overview grouped by department in kW.

```text
==========================================================================
  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA [Port: 52400]
  Connected PCs: 4/4 active | Avg per PC: 231.5 W | Fleet: 0.93 kW | Est Cost: $79,840 ARS/mo
  (Calculation: 24h/d x 30d/m @ $120.00 ARS/kWh | Mode: Detailed)
==========================================================================
NODE          DEPT       CPU (W)  GPU (W)     ACTUAL    MIN (W)   AVG (W)    MAX (W)  STATUS 
--------------------------------------------------------------------------------------------------
PC-RENDER-01  Render      95.2 W  280.4 W    415.6 W    120.5 W    398.2 W   460.0 W  ONLINE 
PC-RENDER-02  Render      92.0 W  275.1 W    407.1 W    118.0 W    410.5 W   452.8 W  ONLINE 
OFFICE-01     Admin       25.1 W      N/A     54.8 W     35.0 W     52.1 W    78.0 W  ONLINE 
OFFICE-02     Admin       22.4 W      N/A     48.5 W     32.4 W     45.0 W    70.5 W  ONLINE 
--------------------------------------------------------------------------------------------------
AVG PER PC    4 PCs       58.7 W  277.8 W    231.5 W     32.4 W    231.5 W   460.0 W  ACTIVE 
FLEET TOTAL   ALL              -        -    926.0 W          -          -         -  0.93 kW
================================================================================------------------
[Updated: 12:45:00 | TCP Port: 52400 | Press Ctrl+C to exit]
```

### C) Telemetry Agent (`powermonitor client`)
Runs in the background and sends telemetry via async TCP with automatic reconnection:
```cmd
powermonitor client 192.168.101.6 --dept "Render" --tag "PC-01" --interval 2
```

---

## ⌨️ Command Line Reference (CLI)

```cmd
:: --- ZERO-UAC QUERIES (CLI / AI / SANDBOX) ---
powermonitor get_watts                :: Full telemetry card (Total, Wall, CPU, GPU, Monitor, Solar)
powermonitor get_watts --json         :: Complete JSON telemetry
powermonitor get_watts --raw          :: Total Watts as invariant number
powermonitor-cli battery              :: Remaining battery %, Wh, est. runtime & weather
powermonitor-cli battery --json       :: Battery & solar autonomy JSON
powermonitor-cli weather rain         :: Override weather (auto | clear | cloudy | rain | storm)
powermonitor obtain W --cpu           :: CPU package power (--gpu, --basal, --monitor)
powermonitor live                     :: Stream live hardware telemetry in terminal

:: --- CONFIGURATION, MONITOR & TARIFFS ---
powermonitor settings                 :: Open fast, lightweight settings GUI (600x580 px)
powermonitor config                   :: View configuration in console
powermonitor config --monitor 30      :: Enable estimated monitor power draw (e.g. 30W or off)
powermonitor config --price 120       :: Set price per kWh
powermonitor config --hours 8         :: Set daily usage hours (8h office vs 24h server)

:: --- ENTERPRISE: CENTRAL SERVER (HUB) ---
powermonitor server                   :: Launch hub on port 52400 (Full mode)
powermonitor server --compact         :: Compact table mode
powermonitor server --detailed        :: Detailed mode with Min, Avg, and Max
powermonitor server --minimal         :: Minimal summary by department
powermonitor server --top 25          :: Limit display to TOP 25 consumers (for 1000+ PCs)
powermonitor server --dept "Render"   :: Filter view by department

:: --- ENTERPRISE: CLIENT AGENT ---
powermonitor client                   :: Connect to local server (127.0.0.1)
powermonitor client 192.168.101.6     :: Connect to LAN server
powermonitor client 26.157.45.163     :: Connect over Radmin VPN or Tailscale
powermonitor client 10.0.0.50 --silent :: Run as an invisible background daemon
```

> 📖 **Complete Enterprise Guide:** See [`docs/ENTERPRISE.md`](docs/ENTERPRISE.md) for network separation troubleshooting (2.4 GHz vs 5 GHz Wi-Fi) and GPO/Intune mass deployment.

---

## 🏢 Mass Deployment for 1,000+ PCs

1. **Silent MSI Deployment (GPO / Intune / SCCM):**
   ```cmd
   msiexec /i PowerMonitor-Setup.msi /qn /norestart
   ```
2. **Machine-Wide Configuration:**
   Place a central `config.json` at `C:\ProgramData\PowerMonitor\config.json`.
3. **System Service / Scheduled Task:**
   ```powershell
   schtasks /create /tn "PowerMonitorAgent" /tr "PowerMonitor.Headless.exe client 10.0.0.50:52400" /sc onstart /ru SYSTEM
   ```

---

## 🚀 Installation & Build

### Official Downloads (v0.4.1)
Download **`PowerMonitor-0.4.1-Setup.msi`** (Desktop installer, ~23 MB), **`PowerMonitor-0.4.1-Portable.exe`** (single-file portable, ~69 MB), or **`PowerMonitor-0.4.1-Headless-Setup.msi`** (Headless server installer, ~14 MB) from [Releases](https://github.com/ChromaticStudios/PowerMonitor/releases).

### Building from Source
```powershell
git clone https://github.com/ChromaticStudios/PowerMonitor.git
cd PowerMonitor
dotnet build PowerMonitor.sln -c Release
```

---

## 👥 Credits & License

- **Developer:** Gael Graff, CEO - **Chromatic Studios**
- **Organization:** [Chromatic Studios](https://github.com/ChromaticStudios/PowerMonitor)
- **Tech Stack:** C# 13, .NET 10, LibreHardwareMonitor, SQLite, LiveCharts2, SkiaSharp.
- **License:** [GNU GPL v3.0](LICENSE) — Open-source dependencies and attributions in [`docs/THIRD_PARTY_NOTICES.md`](docs/THIRD_PARTY_NOTICES.md).

© 2026 **Chromatic Studios**. Licensed under [GNU GPL v3.0](LICENSE).
