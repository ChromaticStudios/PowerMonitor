# ⚡ PowerMonitor (v0.4.1)

> **Suite integral de telemetría eléctrica, energía solar, API local e IA/MCP y monitoreo de flotas para Windows.**  
> Desarrollado por **Chromatic Studios**.

**[Español](README.md) | [English](README.en.md)**

[![Version](https://img.shields.io/badge/version-0.4.1-purple.svg)](https://github.com/ChromaticStudios/PowerMonitor/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20%7C%20Server-0078D6.svg)](https://microsoft.com)
[![Framework](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/license-GPLv3-blue.svg)](LICENSE)
[![Installer](https://img.shields.io/badge/package-WiX%20MSI%20x64-brightgreen.svg)](https://github.com/ChromaticStudios/PowerMonitor/releases/latest)

---

## 🧭 Dos Ediciones para Cada Necesidad

PowerMonitor 0.4.1 se distribuye en dos ediciones especializadas, optimizadas para diferentes perfiles de uso:

| Característica | 🖥️ Desktop Edition (`PowerMonitor.exe`) | ⚡ Headless Edition (`PowerMonitor.Headless.exe`) |
|---|---|---|
| **Público Objetivo** | Gamers, creadores de contenido, entusiastas | Servidores, granjas de render, oficinas, centros de cómputo |
| **Interfaz** | Panel gráfico WPF moderno, animaciones y temas | Consola nativa pura + Menú interactivo de terminal |
| **Consumo de Memoria** | ~60-80 MB (abierto) / **15-20 MB** (en bandeja) | **12-18 MB de RAM total** |
| **Uso de CPU** | 0.1% - 0.5% (animando) / **0.0%** (en bandeja) | **0.00% - 0.02%** |
| **Herramientas Visuales** | Widget de barra de tareas, Mini-HUD (`Ctrl+Shift+P`), Gráficos | Tablas ASCII en vivo (`Full`, `Compact`, `Detailed`, `Minimal`) |
| **Monitoreo de Flotas** | Integrado vía CLI (`powermonitor server/client`) | Agente nativo y Hub de flota de alta concurrencia |
| **Modo Invisible** | Minimizado en la bandeja del sistema (System Tray) | Modo Daemon (`--silent`) o Servicio de Windows |
| **Dependencias Gráficas** | DirectX, SkiaSharp, LiveCharts2, WPF | **Cero dependencias gráficas** (corre en Windows Server Core) |

---

## 🖥️ 1. PowerMonitor Desktop Edition (GUI)

Diseñado para máxima visibilidad sin penalizar los fotogramas por segundo (0% de impacto en videojuegos):

- **🎨 Temas Visuales:**
  - **Chromatic Neon:** Identidad visual ciberpunk oficial de Chromatic Studios (violeta neón `#7C3AED`, fondo cósmico `#0F0B1C` y cian `#38BDF8`).
  - **Dark Slate:** Interfaz oscura profesional de contraste balanceado.
  - **OLED Puro:** Fondo negro `#000000` absoluto para pantallas OLED y ahorro de energía.
- **⚡ Widget Acoplable en la Barra de Tareas:**
  - Micro-indicador acoplado junto al reloj y la bandeja del sistema de Windows 10 y 11 para ver el consumo de reojo en todo momento.
- **🎮 Mini-HUD Gamer, OSD y Discord Rich Presence:**
  - Atajo global `Ctrl + Shift + P` para desplegar el HUD flotante translúcido sobre cualquier juego.
  - Integración nativa con RivaTuner Statistics Server (RTSS) para OSD de FPS, Watts y eficiencia por frame.
  - **Discord Rich Presence Enriquecido:** Tipos de actividad configurables (*Viendo*, *Jugando*, *Escuchando*, *Compitiendo*) con 16 variables dinámicas (`{watts}`, `{wall}`, `{cpu_temp}`, `{gpu_temp}`, `{cost}`, `{fps}`, `{game}`, etc.).
- **☀️ Modo Solar, Baterías y Clima (Open-Meteo):**
  - Seguimiento en vivo de generación fotovoltaica, balance neto (`Superávit / Déficit`), autonomía estimada con piso de descarga seguro según química (**LiFePO4 / Litio-Ion 10%**, **Plomo-Ácido / Gel 45%**) y ETA de carga hasta `100%`.
  - Integración satelital con **Open-Meteo** para detectar lluvia, chaparrones, tormentas y nubosidad densa (reduciendo el factor solar automáticamente al `5%–16%` en lluvia), con botones rápidos de clima manual y estimación de recarga solar mientras la PC estuvo apagada o suspendida.
- **🌐 API Local HTTP REST (`:52415`), CLI sin UAC y Servidor MCP para IA:**
  - API JSON en `http://127.0.0.1:52415` y `http://localhost:52415` (dual-stack IPv4 + IPv6) accesible sin permisos de Administrador: `/api/battery`, `/api/solar`, `/api/status` y `/api/health`.
  - Ejecutable compañero sin UAC (`powermonitor-cli.exe`) y soporte de comando `powermonitor get_watts` desde CMD/PowerShell/sandboxes.
  - Servidor **Model Context Protocol (MCP)** incluido en [`mcp/powermonitor-mcp.mjs`](mcp/powermonitor-mcp.mjs) (cero dependencias en Node 18+) con herramientas `get_battery`, `get_status` y `can_run_task`.
- **📊 Histórico, Finanzas y Eficiencia de Fuentes (PSU):**
  - Factor de eficiencia de fuentes reales: 80 Plus (Común/White 80%, Bronze, Silver, Gold, Platinum, Titanium), fuentes genéricas (~75%) y **porcentaje exacto personalizado** para calcular el consumo exacto tomado de la pared (`{wall}`).
  - Pestañas de análisis diario, semanal, mensual y anual con promedios, picos y mínimos.
  - Proyección de facturación eléctrica en moneda local con subsidios escalonados (ej. tope 400 kWh) y exportación a CSV (con UTF-8 BOM).

---

## ⚡ 2. PowerMonitor Headless Edition (CLI & Enterprise)

Diseñado para estabilidad 24/7, auditoría de energía corporativa y despliegue masivo en flotas de miles de computadoras:

### A) Menú Interactivo al Abrir con Doble Clic
Al hacer doble clic en `PowerMonitor.Headless.exe` desde el Explorador de Windows, la consola **permanece abierta** y muestra un menú interactivo intuitivo:

```text
==========================================================================
  POWERMONITOR HEADLESS (0.4.1) — MODO CONSOLA NATIVO
  Chromatic Studios | Edición Enterprise sin dependencias de interfaz
==========================================================================
  [1] Iniciar Servidor Central (Hub de Flota con métricas en vivo)
  [2] Iniciar Agente Cliente (Transmitir consumo de esta PC)
  [3] Monitorear Esta PC en Vivo (Live Stream de Watts)
  [4] Obtener Lectura Rápida Actual (Instantánea en terminal)
  [5] Configurar Tarifas Eléctricas y Horas de Uso (Terminal)
  [6] Ejecutar Cliente en Segundo Plano Silencioso (--silent)
  [Q] Salir
==========================================================================
```

### B) Hub Central de Flota (`powermonitor server`)
Centraliza en tiempo real las métricas de consumo de toda tu red. Cuenta con **4 modos de tabla** adaptables:

1. **`Full` (Por defecto o `--full`):**  
   Muestra el detalle por equipo con CPU, GPU, consumo actual y promedio histórico por nodo, más el resumen general de flota con promedio por PC.
2. **`Compact` (`--compact`):**  
   Vista ultra angosta de menos de 60 columnas (`NODO`, `ACTUAL (W)`, `PROM (W)`, `ESTADO`), ideal para terminales pequeñas.
3. **`Detailed` (`--detailed`):**  
   Auditoría profunda por nodo con desglose de **`ACTUAL`**, **`MIN (W)`**, **`PROM (W)`** y **`MAX (W)`**.
4. **`Minimal` (`--minimal`):**  
   Resumen ejecutivo consolidado en kW por departamento, sin listar equipos individuales.

```text
==========================================================================
  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA [Puerto: 52400]
  PCs Conectadas: 4/4 activas | Promedio por PC: 231.5 W | Flota: 0.93 kW | Costo Est: $79.840 ARS/mes
  (Cálculo: 24h/d x 30d/m @ $120.00 ARS/kWh | Modo: Detailed)
==========================================================================
NODO          DEPTO      CPU (W)  GPU (W)     ACTUAL    MIN (W)   PROM (W)   MAX (W)  ESTADO 
--------------------------------------------------------------------------------------------------
PC-RENDER-01  Render      95.2 W  280.4 W    415.6 W    120.5 W    398.2 W   460.0 W  ONLINE 
PC-RENDER-02  Render      92.0 W  275.1 W    407.1 W    118.0 W    410.5 W   452.8 W  ONLINE 
OFICINA-01    Admin       25.1 W      N/D     54.8 W     35.0 W     52.1 W    78.0 W  ONLINE 
OFICINA-02    Admin       22.4 W      N/D     48.5 W     32.4 W     45.0 W    70.5 W  ONLINE 
--------------------------------------------------------------------------------------------------
PROMEDIO PC   4 PCs       58.7 W  277.8 W    231.5 W     32.4 W    231.5 W   460.0 W  ACTIVO 
TOTAL FLOTA   TODOS            -        -    926.0 W          -          -         -  0.93 kW
================================================================================------------------
[Actualizado: 12:45:00 | Puerto TCP: 52400 | Ctrl+C para salir]
```

### C) Agente de Telemetría (`powermonitor client`)
Ejecuta el sensor en segundo plano y transmite por TCP asíncrono con reconexión automática:
```cmd
powermonitor client 192.168.101.6 --dept "Render" --tag "PC-01" --interval 2
```

---

## ⌨️ Referencia de Comandos CLI

PowerMonitor se integra automáticamente a la variable de entorno `PATH`:

```cmd
:: --- COMANDOS GENERALES Y CONSULTAS SIN ADMIN (CLI / IA / SANDBOX) ---
powermonitor get_watts                :: Resumen completo (Watts, CPU, GPU, Monitor, Top y Solar)
powermonitor get_watts --json         :: Telemetría JSON completa de todo el sistema
powermonitor get_watts --raw          :: Consumo total en formato numérico puro
powermonitor-cli battery              :: % de batería restante, Wh, tiempo aprox y clima solar
powermonitor-cli battery --json       :: JSON enfocado en batería solar y autonomía
powermonitor-cli weather rain         :: Fija clima manual (auto | clear | cloudy | rain | storm)
powermonitor obtain W --cpu           :: Muestra solo el consumo de CPU (--gpu, --basal, --monitor)
powermonitor live                     :: Inicia streaming de lecturas en tiempo real
powermonitor status                   :: Alias de get_watts

:: --- CONFIGURACIÓN, MONITOR Y TARIFAS ---
powermonitor settings                 :: Abre la mini GUI utilitaria y rápida (600x580 px)
powermonitor config                   :: Muestra la configuración actual en la terminal
powermonitor config --monitor 30      :: Activa consumo estimado del monitor (ej. 30W o off)
powermonitor config --price 120       :: Modifica la tarifa por kWh
powermonitor config --hours 8         :: Modifica horas de uso estimadas (ej. 8h oficina, 24h servidor)
powermonitor config --days 22         :: Modifica días hábiles al mes

:: --- ENTERPRISE: SERVIDOR CENTRAL (HUB) ---
powermonitor server                   :: Inicia servidor en puerto 52400 (Modo Full)
powermonitor server --compact         :: Servidor en modo compacto
powermonitor server --detailed        :: Servidor con mínimos, promedios y máximos
powermonitor server --minimal         :: Servidor en modo resumen por departamento
powermonitor server --top 25          :: Limita la pantalla al TOP 25 de mayor consumo (para +1000 PCs)
powermonitor server --dept "Render"   :: Filtra la vista por departamento

:: --- ENTERPRISE: CLIENTE (AGENTE HEADLESS) ---
powermonitor client                   :: Conecta al servidor en esta misma PC (127.0.0.1)
powermonitor client 192.168.101.6     :: Conecta a un servidor en la red local LAN
powermonitor client 26.157.45.163     :: Conecta a través de Radmin VPN o Tailscale
powermonitor client 10.0.0.50 --silent :: Ejecuta en segundo plano invisible (Daemon)
```

> 📖 **Guía Completa de Despliegue Empresarial:** Consultá [`docs/ENTERPRISE.md`](docs/ENTERPRISE.md) para arquitecturas de gran escala, resolución de redes divididas (2.4 GHz vs 5 GHz) y scripts de automatización.

---

## 🏢 Despliegue Masivo en Flotas (+1.000 PCs)

1. **Instalación Silenciosa vía MSI (GPO / Intune / SCCM):**
   ```cmd
   msiexec /i PowerMonitor-Setup.msi /qn /norestart
   ```
2. **Configuración Automática Machine-Wide:**
   Desplegar un archivo central `config.json` en `C:\ProgramData\PowerMonitor\config.json`. Todas las máquinas comenzarán a reportar automáticamente al servidor central corporativo.
3. **Inicio como Tarea del Sistema:**
   ```powershell
   schtasks /create /tn "PowerMonitorAgent" /tr "PowerMonitor.Headless.exe client 10.0.0.50:52400" /sc onstart /ru SYSTEM
   ```

---

## 🚀 Instalación y Compilación

### Instaladores Oficiales (v0.4.1)

Elegí el instalador adecuado para tu caso de uso desde [Releases](https://github.com/ChromaticStudios/PowerMonitor/releases):

| Instalador | Tamaño | Diseñado para | Incluye |
| :--- | :--- | :--- | :--- |
| **`PowerMonitor-0.4.1-Setup.msi`** | **~23 MB** | Estaciones de trabajo, creadores, gamers, IA local y PCs individuales | Interfaz gráfica completa en WPF, API Local HTTP (`:52415`), `powermonitor-cli.exe` sin UAC en `PATH`, Modo Solar + Open-Meteo, tray widget, Mini-HUD (`Ctrl+Shift+P`), overlay RTSS y Discord Rich Presence. |
| **`PowerMonitor-0.4.1-Portable.exe`** | **~69 MB** | Prueba rápida sin instalación | Ejecutable único (*single-file*) portable; doble clic y listo (requiere .NET 10 Desktop Runtime). |
| **`PowerMonitor-0.4.1-Headless-Setup.msi`** | **~14 MB** | Servidores, nodos de render, racks y despliegue masivo en flotas (+1.000 PCs) | Binario nativo de consola (`PowerMonitor.Headless.exe`), 0 dependencias gráficas, configuración de monitor (`--monitor`), Hub de Flota TCP centralizado y modo daemon silencioso (`--silent`). |

### Servidor MCP para Agentes de IA (`mcp/powermonitor-mcp.mjs`)
Incluido en el repositorio (sin dependencias externas, requiere Node 18+ y PowerMonitor abierto):
```json
{
  "mcpServers": {
    "powermonitor": {
      "command": "node",
      "args": ["mcp/powermonitor-mcp.mjs"]
    }
  }
}
```
Expone las herramientas `get_battery`, `get_status` y `can_run_task(minutes)` sobre `http://127.0.0.1:52415`.

### Compilación desde el Código Fuente
1. Cloná el repositorio:
   ```bash
   git clone https://github.com/ChromaticStudios/PowerMonitor.git
   cd PowerMonitor
   ```
2. Compilá ambas ediciones con .NET 10 SDK:
   ```powershell
   dotnet build -c Release
   ```
3. Los ejecutables listos para usar se generarán en:
   - `src\PowerMonitor\bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe` (Desktop)
   - `src\PowerMonitor.Headless\bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.Headless.exe` (Headless)

---

## ⚖️ Licencia y Créditos de Terceros

Distribuido bajo la licencia **[GNU GPL v3.0](LICENSE)**.  
Las lecturas combinan telemetría directa de registros físicos del silicio (RAPL de Intel/AMD y NVML de NVIDIA) con modelos de estimación física para componentes secundarios. Consultá [`docs/TERMS_AND_DISCLAIMER.md`](docs/TERMS_AND_DISCLAIMER.md) para más detalles técnicos y [`docs/THIRD_PARTY_NOTICES.md`](docs/THIRD_PARTY_NOTICES.md) para los créditos y licencias de las dependencias de código abierto (LibreHardwareMonitor, LiveCharts2, SkiaSharp, SQLite y DiscordRichPresence).

---

## 👥 Créditos

- **Desarrollador:** Gael Graff, CEO - **Chromatic Studios**
- **Organización:** [Chromatic Studios](https://github.com/ChromaticStudios/PowerMonitor)
- **Stack Tecnológico:** C# 13, .NET 10, LibreHardwareMonitor, SQLite, LiveCharts2, SkiaSharp.

© 2026 **Chromatic Studios**. Licencia [GNU GPL v3.0](LICENSE).
