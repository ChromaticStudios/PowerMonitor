# ⚡ PowerMonitor (v0.3.0 Enterprise)

> **Suite integral de telemetría eléctrica, diagnóstico térmico y control de flotas para Windows.**  
> Desarrollado por **Chromatic Studios**.

**[Español](README.md) | [English](README.en.md)**

[![Version](https://img.shields.io/badge/version-0.3.0-purple.svg)](https://github.com/SoyLevita/PowerMonitor/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20%7C%20Server-0078D6.svg)](https://microsoft.com)
[![Framework](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/license-Proprietary%20%2F%20EULA-orange.svg)](TERMS_AND_DISCLAIMER.md)
[![Installer](https://img.shields.io/badge/package-WiX%20MSI%20x64-brightgreen.svg)](bin/PowerMonitor-Setup.msi)

---

## 🧭 Dos Ediciones para Cada Necesidad

PowerMonitor 0.3.0 se distribuye en dos ediciones especializadas, optimizadas para diferentes perfiles de uso:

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
- **📊 Histórico, Finanzas y Eficiencia de Fuentes (PSU):**
  - Factor de eficiencia de fuentes reales: 80 Plus (Común/White 80%, Bronze, Silver, Gold, Platinum, Titanium), fuentes genéricas (~75%) y **porcentaje exacto personalizado** para calcular el consumo exacto tomado de la pared (`{wall}`).
  - Pestañas de análisis diario, semanal, mensual y anual con promedios, picos y mínimos.
  - Proyección de facturación eléctrica en moneda local con subsidios escalonados (ej. tope 400 kWh) y exportación a CSV.

---

## ⚡ 2. PowerMonitor Headless Edition (CLI & Enterprise)

Diseñado para estabilidad 24/7, auditoría de energía corporativa y despliegue masivo en flotas de miles de computadoras:

### A) Menú Interactivo al Abrir con Doble Clic
Al hacer doble clic en `PowerMonitor.Headless.exe` desde el Explorador de Windows, la consola **permanece abierta** y muestra un menú interactivo intuitivo:

```text
==========================================================================
  POWERMONITOR HEADLESS (0.3.0) — MODO CONSOLA NATIVO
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
:: --- COMANDOS GENERALES Y CONSULTAS RÁPIDAS ---
powermonitor obtain W                 :: Muestra el consumo total actual en Watts
powermonitor obtain W --cpu           :: Muestra solo el consumo de CPU
powermonitor obtain W --gpu           :: Muestra solo el consumo de GPU
powermonitor live                     :: Inicia streaming de lecturas en tiempo real
powermonitor status                   :: Muestra la ficha de estado del sistema

:: --- CONFIGURACIÓN Y TARIFAS ---
powermonitor settings                 :: Abre la mini GUI utilitaria y rápida (600x580 px)
powermonitor config                   :: Muestra la configuración actual en la terminal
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

> 📖 **Guía Completa de Despliegue Empresarial:** Consultá [`ENTERPRISE.md`](ENTERPRISE.md) para arquitecturas de gran escala, resolución de redes divididas (2.4 GHz vs 5 GHz) y scripts de automatización.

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

### Instaladores Oficiales (v0.3.0)

Elegí el instalador adecuado para tu caso de uso desde [Releases](https://github.com/SoyLevita/PowerMonitor/releases):

| Instalador | Tamaño | Diseñado para | Incluye |
| :--- | :--- | :--- | :--- |
| **`PowerMonitor-0.3.0-Setup.msi`** | **~27 MB** | Estaciones de trabajo, creadores, gamers y PCs individuales | Interfaz gráfica moderna, tray widget, mini-HUD gamer flotante (`Ctrl+Shift+P`), overlay RTSS, Discord Rich Presence enriquecido, mini GUI utilitaria y herramientas CLI. |
| **`PowerMonitor-0.3.0-Headless-Setup.msi`** | **~9 MB** | Servidores, nodos de render, racks y despliegue masivo en flotas (+1.000 PCs) | Binario nativo de consola ultra ligero (`PowerMonitor.Headless.exe`), consumo mínimo de 12-18 MB de RAM, 0 dependencias gráficas, Hub de Flota TCP centralizado y agente de telemetría de fondo silencioso (`--silent`). |

### Compilación desde el Código Fuente
1. Cloná el repositorio:
   ```bash
   git clone https://github.com/SoyLevita/PowerMonitor.git
   cd PowerMonitor
   ```
2. Compilá ambas ediciones con .NET 10 SDK:
   ```powershell
   dotnet build -c Release
   ```
3. Los ejecutables listos para usar se generarán en:
   - `bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.exe` (Desktop)
   - `PowerMonitor.Headless\bin\Release\net10.0-windows10.0.19041.0\PowerMonitor.Headless.exe` (Headless)

---

## ⚖️ Aviso Legal y Precisión

Las lecturas combinan telemetría directa de registros físicos del silicio (RAPL de Intel/AMD y NVML de NVIDIA) con modelos de estimación física para componentes secundarios. Consultá [`TERMS_AND_DISCLAIMER.md`](TERMS_AND_DISCLAIMER.md) para más detalles.

---

## 👥 Créditos

- **Desarrollador:** Gael Graff, CEO - **Chromatic Studios**
- **Organización:** [Chromatic Studios](https://github.com/SoyLevita/PowerMonitor)
- **Stack Tecnológico:** C# 13, .NET 10, LibreHardwareMonitor, SQLite, LiveCharts2, SkiaSharp.

© 2026 **Chromatic Studios**. Todos los derechos reservados.
