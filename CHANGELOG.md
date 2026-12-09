# Changelog — PowerMonitor

Todas las novedades, cambios y correcciones notables de **PowerMonitor** desarrolladas por **Chromatic Studios** están documentadas en este archivo.

El formato se basa en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y este proyecto adhiere a [Semantic Versioning](https://semver.org/lang/es/).

---

## [0.4.1] - 2026-12-08 — *Solar Inteligente, API Local Dual-Stack, CLI sin UAC & MCP*

### ⚡ Novedades Principales (Added)
* **API Local HTTP REST (`http://127.0.0.1:52415` y `http://localhost:52415`):**
  - Listener HTTP/1.1 dual-stack (IPv4 + IPv6 `[::1]`) sin permisos de Administrador.
  - Endpoints `/api/battery`, `/api/solar`, `/api/status` (incluye `monitorWatts`) y `/api/health`, controlables en vivo desde Configuración (`LocalApiEnabled`).
* **CLI sin UAC (`powermonitor-cli.exe`) y `powermonitor get_watts`:**
  - Nuevo binario ejecutable sin elevación en el `PATH` (`powermonitor-cli battery [--json|--raw]`, `get_watts`, `weather`).
  - Wrappers `powermonitor.cmd` y `powermonitor.ps1` actualizados para delegar comandos de lectura sin disparar UAC.
* **Servidor MCP incluido ([`mcp/powermonitor-mcp.mjs`](mcp/powermonitor-mcp.mjs)):**
  - Servidor stdio sin dependencias externas (Node 18+) con herramientas `get_battery`, `get_status` y `can_run_task(minutes)`.
* **Modo Solar, Química de Batería y Clima (Open-Meteo):**
  - Detección automática de lluvia, llovizna, chaparrones, tormentas y nubosidad en Open-Meteo (con formato invariante de coordenadas) + botones rápidos de clima manual.
  - Estimación de recarga solar ocurrida mientras la PC estuvo apagada o suspendida (`LastBatterySavedUtc`), ETA de carga solar hasta `100%` y piso de reserva DoD según química (`Plomo-Ácido / Gel 45%`, `Litio 10%`).
* **PowerMonitor Headless (`0.4.1`):**
  - Configuración de consumo estimado de monitor por terminal (`config --monitor <watts|on|off>` y menú interactivo) más soporte de `get_watts [--json|--raw]`.

### 🛠️ Correcciones y Estabilidad (Fixed)
* **Protección contra Access Violations (`0xc0000005`):** sincronización con `lock` + caché de 350 ms en `HardwareReader`, atributos `[ComImport]`/`[PreserveSig]` + liberación determinística COM (`FinalReleaseComObject`) y caché no bloqueante de `GlobalSystemMediaTransportControlsSessionManager`.
* **Cierre instantáneo al apagar Windows:** `Dispose(isSystemShutdown: true)` evita bloqueos de `winsrvext` al apagar/reiniciar usando el último snapshot en memoria (`< 50 ms`).
* **Persistencia segura:** guardado atómico de `config.json` (`.tmp` + replace), `PRAGMA busy_timeout=5000` + `wal_autocheckpoint` en SQLite y exportación CSV con UTF-8 BOM.
* **Correcciones varias:** `isOnBattery` real durante déficit solar, actualización de `topProcess` en bandeja sin fugas de handles, sincronización del programador horario, contador/variables de Discord RPC, clamp multi-monitor y 0 ventanas CMD durante instalaciones/actualizaciones MSI.
* **Licencia Pública y Créditos:** proyecto publicado bajo **GNU GPL v3.0** ([`LICENSE`](LICENSE)) con atribuciones de dependencias en [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).

---

## [0.3.0] - 2026-10-08 — *Edición Enterprise & Headless*

### 📦 Separación de Instaladores Oficiales (Packaging)
A partir de la versión 0.3.0, PowerMonitor se distribuye en dos paquetes de instalación independientes para optimizar el peso en disco y el perfil de uso:
* 🖥️ **`PowerMonitor-0.3.0-Setup.msi` (27.4 MB — Edición Desktop):**
  - **Para quién es:** Gamers, creadores de contenido, entusiastas de hardware y usuarios finales.
  - **Qué incluye:** Aplicación gráfica completa en WPF, temas visuales dinámicos (*Chromatic Neon*, *Dark Slate*, *OLED*), widget acoplable para la barra de tareas, Mini-HUD Gamer flotante con atajo `Ctrl + Shift + P`, integración con RivaTuner (RTSS) OSD, Discord Rich Presence, modo bandeja con consumo de 15 MB de RAM y herramientas CLI integradas en PATH (`powermonitor`).
* ⚡ **`PowerMonitor-0.3.0-Headless-Setup.msi` (9.0 MB — Edición Headless):**
  - **Para quién es:** Servidores (Windows Server / Server Core), centros de cómputo, granjas de renderizado y flotas corporativas de +1.000 PCs.
  - **Qué incluye:** Ejecutable de consola nativo `PowerMonitor.Headless.exe` con **cero dependencias gráficas** (sin DirectX, SkiaSharp ni WPF). Consumo mínimo de **12 a 18 MB de RAM** y **0.00% de CPU**. Incluye el Hub central de flota, agente cliente de telemetría, menú interactivo al hacer doble clic y comandos CLI integrados en PATH (`powermonitor-headless`).

### ⚡ Novedades Principales (Added)
* **PowerMonitor Headless Edition (`PowerMonitor.Headless.exe`):**
  - Nuevo ejecutable de consola puro independiente.
  - Menú interactivo en terminal al abrirlo con doble clic desde el Explorador de Windows (no se cierra accidentalmente).
  - Modo en segundo plano silencioso (`--silent` / `--daemon`) mediante desprendimiento Win32 de consola (`FreeConsole()`).
* **Hub Central de Flota (`powermonitor server` / `powermonitor-headless server`):**
  - Servidor TCP concurrente de alto rendimiento para centralizar métricas de cientos o miles de PCs en tiempo real.
  - **4 Modos de visualización en consola:**
    - `Full`: Detalle completo de CPU, GPU, consumo actual, promedio por nodo y resumen global.
    - `Compact`: Vista angosta de menos de 60 columnas (`NODO`, `ACTUAL`, `PROM`, `ESTADO`).
    - `Detailed`: Auditoría profunda por nodo con **`ACTUAL`**, **`MIN (W)`**, **`PROM (W)`** y **`MAX (W)`**.
    - `Minimal`: Resumen ejecutivo consolidado en kW por departamento.
  - Métricas de **`Promedio por PC`** incorporadas en todos los modos y en los encabezados de flota.
  - Paginación y control de terminal para flotas masivas con `--top <N>` y filtrado con `--dept <Nombre>`.
  - Detección automática de IPs de red local, subredes e interfaces virtuales de VPN (Tailscale, Radmin VPN).
* **Agente de Telemetría Headless (`powermonitor client`):**
  - Lectura directa de sensores Ring-0 sin abrir ventanas ni consumir ciclos de renderizado.
  - Transmisión asíncrona por TCP con reintento automático y cálculo de promedio móvil en consola.
  - Soporte para especificar únicamente el puerto sin ingresar IP (ej: `powermonitor client :52401` o `52401`, asumiendo localhost automáticamente).
* **Mini GUI Utilitaria (`powermonitor settings`):**
  - Ventana ligera de 600x580 px para configuración rápida de tarifas por kWh, horas de uso por día, días por mes, factor de eficiencia PSU y modo de tabla por defecto.
  - Nueva herramienta de configuración directa por terminal: `powermonitor config`.
* **Despliegue Corporativo Masivo (+1.000 PCs):**
  - Soporte para configuración global machine-wide en `C:\ProgramData\PowerMonitor\config.json`.
  - Instalación silenciosa desatendida vía MSI: `msiexec /i PowerMonitor-0.3.0-Headless-Setup.msi /qn /norestart`.
  - Guía exhaustiva de arquitectura empresarial en [`ENTERPRISE.md`](ENTERPRISE.md).

### 🛠️ Correcciones y Mejoras (Changed & Fixed)
* **Subsistema Nativo Console:** Conversión del ejecutable principal a subsistema de consola nativo con sincronización Win32 (`AttachConsole` / `ShowWindow`) para compatibilidad perfecta entre atajos gráficos y terminales.
* **Métricas Mínimas y Promedios:** `EnterpriseNodeState` ahora registra continuamente picos mínimos (`MinWatts`), máximos (`MaxWatts`) y suma acumulada para promedios exactos sin desvíos.
* **Reducción de Peso de los Paquetes:** Separación de los árboles de publicación de Desktop y Headless, reduciendo el tamaño del MSI Headless de 82 MB a solo 9 MB.

---

## [0.2.0 Beta] - 2026-10-07 — *Edición Comunitaria*

### ⚡ Novedades y Características Principales (Added)
* **Tema `Chromatic Neon` Oficial:** Rediseño total de la identidad visual inspirado en el logotipo y paleta cromática de Chromatic Studios.
  - Paleta con fondo cósmico ultravioleta (`#0F0B1C`), tarjetas de alto contraste (`#1C1434`), bordes violeta neón luminoso (`#7C3AED`), números en cian eléctrico (`#38BDF8`) y textos lavanda (`#C0A0F8`).
  - Sincronización en vivo con `DynamicResource`: los cambios de tema (Chromatic Neon, Dark Slate, OLED) se reflejan de inmediato en toda la interfaz sin reiniciar.
* **Widget Flotante para Barra de Tareas (Docked Taskbar Widget):**
  - Métrica de consumo en tiempo real anclada directamente en la barra de tareas de Windows 10/11, junto a la bandeja del sistema y reloj.
  - Soporte para arrastrar y soltar (*drag & drop*) a cualquier monitor o posición.
  - Persistencia de coordenadas (`WidgetX`, `WidgetY`) en la configuración del usuario.
  - Menú contextual con clic derecho y doble clic para restaurar la ventana principal.
* **Instalador Oficial WiX MSI (`PowerMonitor-0.2.0-Setup.msi`):**
  - Empaquetado x64 profesional con interfaz gráfica nativa de Windows Installer.
  - Creación automática de acceso directo en el Menú Inicio para búsqueda en Windows (`Win + S`).
  - Incorporación automática del directorio de instalación a la variable de entorno del sistema `PATH`.
* **Interfaz de Línea de Comandos (CLI Headless & IPC):**
  - Comando `powermonitor` con ayuda interactiva y wrapper `.cmd`.
  - Subcomandos de consulta ultra-rápidos vía Named Pipe: `powermonitor obtain W`, `--cpu`, `--gpu`, `--temp`, `--json`, `--dump`.
  - Modo streaming en terminal: `powermonitor listen [segundos]` con visualización en tarjeta o línea continua.
  - Nuevo comando de apagado seguro: `powermonitor close` / `exit`.
* **Almacenamiento Centralizado en `%AppData%`:**
  - Base de datos SQLite (`power_log.db`) y configuración (`config.json`) unificadas permanentemente en `%AppData%\Chromatic Studios\PowerMonitor\`.
  - Migración y consolidación automática de lecturas históricas previas para evitar pérdidas de datos al actualizar o reinstalar.
* **Branding Oficial y Logotipo Transparente:**
  - Integración del logotipo oficial unificado de Chromatic Studios en alta definición con transparencia alfa nativa (`Chromatic-Studios-Transparent.png`).

### 🛠️ Correcciones de Errores (Fixed)
* **Consumo de Memoria en la Bandeja del Sistema (RAM Trim):**
  - Solucionado el problema donde la aplicación retenía ~180-200 MB de memoria en segundo plano.
  - Implementado `EnterBackgroundMode()` con liberación agresiva de visual trees de WPF, compresión de SkiaSharp y llamada Win32 a `EmptyWorkingSet()`.
  - El consumo en reposo en la bandeja del sistema ahora se sitúa entre **15 MB y 25 MB**.
* **Bloqueo al Apagar o Reiniciar Windows (Shutdown Hang):**
  - Corregido el interceptor de cierre `OnClosing` cuando *Minimizar a bandeja* estaba activo, permitiendo que Windows se apague sin trabarse mediante la escucha de `SessionEnding`.
* **Cálculo Matemático de Energía (kWh en Exportación CSV):**
  - Se corrigió la fórmula de energía acumulada en CSV de suma directa a integración temporal trapezoidal ($\Delta t_{\text{horas}} \times \text{Watts} / 1000.0$), eliminando sobreestimaciones de hasta 720x.
* **Escala Temporal en Gráficas Históricas (Semana, Mes y Año):**
  - Solucionado el colapso del eje X cuando había lecturas de un solo día.
  - Las vistas de Semana ahora cubren los 7 días completos con marcas diarias; Mes cubre los 30 días y Año los 12 meses.
  - Se corrigió la visualización de Promedio, Mínimo y Máximo para incorporar los picos y valles reales de la sesión viva.
* **Optimización de Consultas SQL:**
  - Reemplazo de funciones lentas de conversión de texto por rangos ISO con indexación por timestamp (`idx_ts`).

### 🚀 Rendimiento y Compilación (Performance)
* Compilación optimizada sobre **.NET 10** y **C# 13**.
* Habilitado `PublishReadyToRun` (código de máquina nativo precompilado con Crossgen2) reduciendo el tiempo de inicio en frío a < 250 ms.
* Activado `EnableDynamicPgo` (Profile-Guided Optimization dinámico) en el JIT de .NET 10.
* Depuración de librerías satélite no utilizadas (`SatelliteResourceLanguages`).

---

## [0.1.0 Beta] - 2026-05-01 — *Versión Inicial*

### ⚡ Características Iniciales
* **Monitoreo de Consumo en Tiempo Real:**
  - Integración de LibreHardwareMonitorLib para telemetría de CPU (Intel RAPL / AMD SMU), GPU (Nvidia/AMD) y discos.
  - Estimación matemática de consumo basal de hardware (RAM, placa madre, refrigeración, periféricos USB).
* **Dashboard Gráfico WPF:**
  - Medidor digital principal de Watts totales con promedio móvil suave (EMA).
  - Tarjetas de estado para CPU, GPU, almacenamiento y consumo basal con desglose desplegable.
  - Gráficos interactivos de series de tiempo con LiveCharts2 y SkiaSharp.
* **Cálculo de Costo Eléctrico y Huella de Carbono:**
  - Configuración de tarifas por kWh en moneda local (ARS, USD, EUR).
  - Proyección de costo mensual y cálculo de kilogramos de CO₂ emitidos.
  - Soporte para tarifas diferenciadas diurnas/nocturnas (Off-Peak) y escalonadas por subsidio.
* **Persistencia Local SQLite:**
  - Registro histórico local de mediciones en `power_log.db`.
  - Pistas históricas agrupadas por Día, Semana, Mes y Año.
* **Alertas y Sistema:**
  - Alerta por sobrecalentamiento de CPU y GPU.
  - Alerta por umbral de consumo excesivo de Watts sostenido.
  - Mini Overlay HUD Gamer flotante con atajo `Ctrl + Shift + P`.
  - Integración básica con Discord Rich Presence y RTSS OSD.
