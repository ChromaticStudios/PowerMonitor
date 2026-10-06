# ⚡ PowerMonitor

> **Real-time hardware power & thermal monitoring for Windows.**  
> Developed by **Chromatic Studios**.

**[English](README.en.md) | [Español](README.md)**

[![Version](https://img.shields.io/badge/version-0.2.0-blue.svg)](https://github.com/SoyLevita/PowerMonitor)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6.svg)](https://microsoft.com)
[![Framework](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/license-Proprietary%20%2F%20EULA-orange.svg)](TERMS_AND_DISCLAIMER.md)

---

## 🔍 What is PowerMonitor?

**PowerMonitor** is a lightweight, high-performance telemetry and diagnostic suite for Windows. It provides gamers, power users, and enterprise clients with **real-time power consumption in Watts (W)** for each PC component, projects monthly electric utility bills (with tiered tariffs and energy subsidies), tracks carbon footprint, and maintains zero gaming impact (0% FPS loss).

---

## ✨ Key Features

- **🎮 RivaTuner (RTSS) / MSI Afterburner In-Game OSD:**
  - Streams real-time power telemetry directly into your on-screen display inside any DirectX/Vulkan game alongside FPS and temperatures.
  - Zero overlay windows obstructing the game view.

- **⚡ Floating Taskbar Widget:**
  - Discreet, draggable indicator positioned right above or beside the Windows clock for glanceable power monitoring.

- **🎨 Live UI Themes:**
  - **Standard (Dark Slate)**, **OLED (True Black #000000)**, and **Chromatic Neon (Cyberpunk)**.

- **⚡ Real-Time Hardware Telemetry (1 Hz):**
  - **CPU:** Physical package energy readings via Intel RAPL (*Running Average Power Limit*) and AMD Ryzen MSRs.
  - **GPU:** Dedicated graphics card telemetry through NVIDIA NVML and AMD ADL.
  - **Storage:** Dynamic NVMe SSD and SATA disk power monitoring (idle vs. read/write activity).
  - **Dynamic Basal Power:** Detailed component breakdown of motherboard/PCH, DRAM memory, PWM cooling fans/pumps, USB ports, and peripherals adjusted for system load and CPU temperatures.
  - **Thermals:** Real-time temperature readouts and alerts for CPU and GPU.

- **📊 Historical Charts & Trend Analytics:**
  - **Real-Time Tab:** 1-second sample buffer (2-minute window).
  - **Historical Tab** with optimized bucket aggregation:
    - **Today:** 24 hourly buckets.
    - **Week:** 7 daily summaries with averages, min, and max.
    - **Month:** 30 days for utility billing cycles.
    - **Year:** 12 monthly data points for annual tracking.
  - One-click **CSV Export** for deeper data analysis.

- **💰 Energy Financials & Tiered Tariffs:**
  - Automated conversion from Watts to projected monthly kWh.
  - **Tiered Electricity Tariffs (Subsidies / Progressive Rates):** Base price up to a consumption threshold (e.g. 350 kWh) and higher rate for excess consumption.
  - Configurable monthly budget with overspending warnings.
  - Instant disable by entering `$0.00`.

- **🎮 Gaming Mode & Floating Mini-HUD:**
  - **Automatic Game Detection:** Recognizes active games (CS2, Valorant, GTA V, Fortnite, etc.) and tunes telemetry accordingly.
  - **Floating Gamer HUD:** Compact, semi-transparent overlay that sits on top of any game or full-screen workflow.
  - **Global Hotkey:** Press `Ctrl + Shift + P` at any time to toggle the HUD.

- **🛡️ Single-Instance Engine:**
  - Prevents accidental duplicates and redundant sensor driver handles. Double-clicking the application or shortcut brings the active window to focus smoothly.

- **🪶 Ultra-Lightweight & Potato-PC Friendly:**
  - Supports **EcoQoS** (Windows 11 Efficiency Mode).
  - Pauses UI animations and chart rendering when minimized to the System Tray (**~0.0% CPU usage**).
  - High-efficiency **SQLite** database with WAL (*Write-Ahead Logging*).

- **🌐 Ecosystem & Integraciones:**
  - **Discord Rich Presence:** Displays your live power draw, hardware specs, and carbon score directly in your Discord profile.
  - **High-Speed Headless CLI (`powermonitor`):** Command-line tool for PowerShell, CMD, batch files, and home automation systems (<15 ms latency).
  - **System Tray Integration:** Real-time power readout in tooltip and context menu for quick controls.

---

## ⌨️ Command Line Interface (CLI)

PowerMonitor includes an integrated CLI:

```cmd
:: Show CLI help and commands:
powermonitor

:: Get total system power consumption in Watts:
powermonitor obtain W

:: Get CPU power consumption only:
powermonitor obtain W --cpu

:: Get GPU power consumption only:
powermonitor obtain W --gpu

:: Get basal consumption (RAM, motherboard, fans, USB):
powermonitor obtain W --basal

:: Live streaming telemetry (headless mode, updates every second):
powermonitor listen 1
powermonitor obtain realtime

:: Display full ASCII hardware status card:
powermonitor status
```

Sample output of `powermonitor status`:
```text
+-----------------------------------------------------------+
|              POWERMONITOR - ESTADO HARDWARE               |
+-----------------------------------------------------------+
|  Consumo Total :   52,98 W                                |
+-----------------------------------------------------------+
|  CPU           :   18,08 W   (40,0 C )   [12th Gen Intel ...] |
|  GPU           :    4,00 W   (44,0 C )   [Radeon RX 570 S...] |
|  Discos        :    3,00 W                                |
|  Basal         :   27,61 W                                |
|    * RAM       :    3,80 W                                |
|    * Mother/PCH:    6,00 W                                |
|    * Fans/AIO  :    0,81 W                                |
|    * USB       :   15,00 W                                |
|    * I/O Red   :    2,00 W                                |
+-----------------------------------------------------------+
```

---

## 🚀 Installation & Requirements

### System Requirements
- **OS:** Windows 10 (version 1809+) / Windows 11 (64-bit).
- **Runtime:** [.NET 10.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
- **Privileges:** Run as **Administrator** to enable ring-0 hardware sensor access and CPU MSR registers.

### Building from Source
1. Clone the repository:
   ```bash
   git clone https://github.com/SoyLevita/PowerMonitor.git
   cd PowerMonitor
   ```
2. Build with .NET SDK:
   ```powershell
   dotnet build -c Release
   ```
3. Run `PowerMonitor.exe` as Administrator.

---

## ⚖️ Legal Disclaimer & Sensor Precision

Readings provided by PowerMonitor combine direct silicon hardware telemetry (RAPL, NVML) with calibrated mathematical models for peripheral circuits (VRM, motherboard chipset, fan curves).  
For full terms of service and warranties, please see [`TERMS_AND_DISCLAIMER.md`](TERMS_AND_DISCLAIMER.md).

---

© 2026 **Chromatic Studios**. All rights reserved.
