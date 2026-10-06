# ⚡ PowerMonitor

> **Monitoreo eléctrico y térmico de hardware en tiempo real para Windows.**  
> Desarrollado por **Chromatic Studios**.

**[Español](README.md) | [English](README.en.md)**

[![Version](https://img.shields.io/badge/version-0.2.0-blue.svg)](https://github.com/SoyLevita/PowerMonitor)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6.svg)](https://microsoft.com)
[![Framework](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com)
[![License](https://img.shields.io/badge/license-Proprietary%20%2F%20EULA-orange.svg)](TERMS_AND_DISCLAIMER.md)

---

## 🔍 ¿Qué es PowerMonitor?

**PowerMonitor** es una suite ligera y avanzada de telemetría y diagnóstico energético para Windows. Permite a usuarios entusiastas, gamers y profesionales conocer el **consumo real en Watts (W)** de cada componente del equipo, proyectar el costo en su factura eléctrica local (con soporte para tarifas escalonadas y subsidios), auditar la huella de carbono y optimizar el rendimiento sin penalizar los fotogramas por segundo (0% impacto en juegos).

---

## ✨ Características Principales

- **🎮 Integración OSD para Juegos (RivaTuner / RTSS / MSI Afterburner):**
  - Muestra la telemetría eléctrica directamente en pantalla dentro de cualquier juego (DirectX/Vulkan) junto a tus FPS y temperaturas habituales.
  - Cero ventanas flotantes tapando la pantalla.

- **⚡ Widget Flotante para la Barra de Tareas:**
  - Micro-indicador acoplable en la esquina inferior derecha al lado del reloj para ver los Watts de reojo en todo momento.

- **🎨 Selector de Temas Visuales en Caliente:**
  - **Estándar (Dark Slate)**, **OLED (Negro Puro #000000)** y **Chromatic Neon (Ciberpunk)**.

- **⚡ Monitoreo de Hardware en Tiempo Real (1 Hz):**
  - **CPU:** Lectura de energía mediante registros de paquete RAPL (*Running Average Power Limit*) en procesadores Intel Core y AMD Ryzen.
  - **GPU:** Telemetría directa mediante NVIDIA NVML y AMD ADL.
  - **Almacenamiento:** Monitoreo dinámico del bus de discos NVMe, SSD y HDD (diferenciando reposo vs. lectura/escritura).
  - **Consumo Basal Dinámico:** Desglose detallado de placa madre/chipset, memoria RAM (DRAM), ventiladores/bombas PWM, puertos USB y periféricos, ajustado según temperatura y carga del sistema.
  - **Temperaturas:** Lectura y alertas térmicas en tiempo real de CPU y GPU.

- **📊 Gráficos Históricos y Análisis de Tendencias:**
  - Pestaña de **Tiempo Real** a 1 lectura por segundo (buffer de 2 minutos).
  - Pestaña de **Histórico** con agrupaciones optimizadas:
    - **Hoy:** 24 horas por bloques horarios.
    - **Semana:** 7 días con promedios, mínimos y máximos diarios.
    - **Mes:** 30 días para facturación mensual.
    - **Año:** 12 meses (máximo 12 puntos) para auditoría anual.
  - Exportación de métricas a archivo plano **CSV**.

- **💰 Gestión Financiera y Tarifas Eléctricas:**
  - Conversión automática de Watts a kWh mensuales proyectados.
  - **Tarifas escalonadas (Subsidios / Segmentación de Argentina y Europa):** Precio base hasta un umbral de consumo (ej. 350 kWh) y precio excedente para consumos superiores.
  - Presupuesto mensual configurable con avisos de excedente.
  - Desactivación limpia asignando costo `$0.00`.

- **🎮 Modo Gaming y Mini-HUD Flotante:**
  - **Detección automática de videojuegos:** Reconoce procesos de juegos activos (CS2, Valorant, GTA V, Fortnite, etc.) y optimiza las lecturas.
  - **Mini-HUD Gamer Flotante:** Ventana compacta traslúcida que se puede ubicar sobre cualquier juego.
  - **Atajo Global de Teclado:** Presioná `Ctrl + Shift + P` en cualquier momento para alternar el HUD flotante.

- **🛡️ Instancia Única Protegida:**
  - Sistema de prevención de múltiples instancias: si ya está abierta la aplicación, abrirla nuevamente trae la ventana existente directamente al frente sin duplicar consumo ni procesos.

- **🪶 Ultraligero y Optimizado para PCs Modestas:**
  - Compatible con **EcoQoS** (Efficiency Mode de Windows 11).
  - Congelamiento inteligente de animaciones y gráficos WPF cuando la app está minimizada en la bandeja del sistema (consumo cercano al **0,0% CPU**).
  - Base de datos local **SQLite** ultraliviana en modo WAL (*Write-Ahead Logging*).

- **🌐 Ecosistema e Integraciones:**
  - **Discord Rich Presence:** Muestra en tu perfil de Discord tu consumo actual en vivo, componentes y huella ambiental.
  - **CLI Ultrarrápido (`powermonitor`):** Interfaz por línea de comandos para scripts de PowerShell, scripts batch o sistemas de domótica (respuesta en <15 ms).
  - **Bandeja del Sistema (System Tray):** Tooltip dinámico con los Watts en vivo y menú contextual para suspender el monitoreo o cambiar perfiles de precisión.

---

## ⌨️ Uso desde Línea de Comandos (CLI)

PowerMonitor incluye un motor de consulta CLI integrado en el PATH de Windows:

```cmd
:: Ver la ayuda general:
powermonitor

:: Obtener el consumo total del sistema en Watts:
powermonitor obtain W

:: Obtener solo el consumo de la CPU:
powermonitor obtain W --cpu

:: Obtener solo el consumo de la GPU:
powermonitor obtain W --gpu

:: Obtener solo el consumo basal:
powermonitor obtain W --basal

:: Monitoreo continuo en vivo (headless):
powermonitor listen 1
powermonitor obtain realtime

:: Ver la tarjeta completa en formato ASCII:
powermonitor status
```

Ejemplo de salida de `powermonitor status`:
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

## 🚀 Instalación y Requisitos

### Requisitos del Sistema
- **Sistema Operativo:** Windows 10 (versión 1809 o superior) / Windows 11 (64-bit).
- **Runtime:** [.NET 10.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
- **Privilegios:** Requiere ejecutarse como **Administrador** para acceder a los registros MSR del procesador y a los buses de sensores de hardware.

### Compilación desde Código Fuente
1. Descargá o cloná el repositorio:
   ```bash
   git clone https://github.com/SoyLevita/PowerMonitor.git
   cd PowerMonitor
   ```
2. Compilá con el SDK de .NET:
   ```powershell
   dotnet build -c Release
   ```
3. Ejecutá `PowerMonitor.exe` como Administrador.

---

## ⚖️ Aviso Legal y Precisión

Las lecturas proporcionadas por PowerMonitor combinan telemetría directa de registros físicos del silicio (RAPL, NVML) con modelos de estimación matemática para componentes periféricos (VRM, ventiladores, chipset).  
Para más información legal, descargos de responsabilidad y términos de uso, consultá [`TERMS_AND_DISCLAIMER.md`](TERMS_AND_DISCLAIMER.md).

---

## 👥 Créditos

- **Desarrollador:** Gael Graff, CEO - **Chromatic Studios**
- **Organización:** [Chromatic Studios](https://github.com/SoyLevita/PowerMonitor)
- **Stack:** C# 13, WPF, .NET 10, LibreHardwareMonitor, LiveCharts2, Microsoft Data SQLite.

© 2026 **Chromatic Studios**. Todos los derechos reservados.
