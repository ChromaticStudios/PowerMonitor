# 📜 Changelog — PowerMonitor

Todos los cambios notables realizados en el proyecto **PowerMonitor** serán documentados en este archivo.

El formato está basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y este proyecto adhiere a [Semantic Versioning](https://semver.org/).

---

## [0.1.0-beta] — 2026-10-05

### ✨ Novedades y Características Añadidas
- **Histórico Anual ("Año"):** Agregado botón y filtro de período anual en la pestaña de Histórico, agrupando las lecturas mes a mes (máximo 12 puntos) con formato `MMM yyyy`.
- **Tarifas Eléctricas Escalonadas (Subsidios / Segmentación):** Soporte para esquemas tarifarios con límite de subsidio (ej. Argentina y países de la UE). Permite fijar un umbral en kWh y un costo por kWh excedente.
- **Detección Automática de Videojuegos:** El motor de monitoreo ahora identifica procesos de juegos populares en ejecución (CS2, Valorant, GTA V, League of Legends, Fortnite, etc.) y activa el perfil gaming para garantizar 0% de impacto en los fotogramas (FPS).
- **Atajo Global de Teclado (`Ctrl + Shift + P`):** Alterná el Mini-HUD flotante en cualquier momento, incluso dentro de juegos a pantalla completa o aplicaciones borderless.
- **Clic para Copiar:** Al hacer clic sobre la tarjeta de "CONSUMO ACTUAL", el valor en Watts se copia instantáneamente al portapapeles con una notificación visual.
- **Inicio Automático en Bandeja (`--tray` / `--minimized`):** Soporte de argumentos de inicio para que la aplicación arranque directamente minimizada en la bandeja del sistema junto al reloj.
- **Branding y Jerarquía Visual Oficial:**
  - El icono oficial de la aplicación (`Power-Monitor.ico`) quedó embebido en el binario `.exe`, barra de título, barra de tareas y bandeja del sistema.
  - **Chromatic Studios** quedó formalmente integrado y acreditado como la empresa desarrolladora, incorporando su emblema y logotipo tipográfico en la barra de título, el Mini-HUD y la tarjeta de créditos.

### 🐛 Correcciones de Errores (Bug Fixes)
- **Corrección de Duplicación en Tooltips Históricos:** Se eliminó el error que producía etiquetas redundantes en LiveCharts2 (ej. `Promedio: Promedio: 67,05 W`), mostrando ahora la métrica limpia: `Promedio: 67,05 W`.
- **Formato de Eje X en Histórico Semanal:** Se corrigió el espaciado y formato de fechas en la vista "Semana", reemplazando marcas de 12 horas por intervalos diarios claros (`dd/MM`).
- **Eliminación del Lag de 3 Segundos en Tiempo Real:** Se desacopló la lectura de la UI (1 Hz en tiempo real) del submuestreo físico bloqueante. El gráfico en vivo ahora actualiza con fluidez constante de 1 segundo sin saltos ni caídas.
- **Descongelamiento del Tooltip en la Bandeja del Sistema:** Se corrigió el problema por el cual el texto del tray quedaba fijo en `PowerMonitor 58,4W`. Ahora se actualiza dinámicamente segundo a segundo con el consumo real y se mantiene vivo en segundo plano al minimizar.
- **Monitoreo en Segundo Plano al Minimizar:** Se reparó la interrupción del bucle `OnTick` cuando la ventana no estaba visible, asegurando que las alertas, la base de datos SQLite y Discord RPC sigan funcionando activamente en segundo plano.
- **Saneamiento de Codificación (Mojibake):** Se normalizaron y reemplazaron todos los caracteres corruptos en `MainWindow.xaml` (`Ã³`, `Â°`, `Ã­`) utilizando entidades XML limpias.
- **Soporte de Costo $0 / Presupuesto $0:** Asignar `0` al precio por kWh desactiva limpiamente el cálculo y muestra `"Desactivado"`, y asignar `0` al presupuesto elimina la restricción sin generar falsas alertas.

---

## [0.0.9] — 2026-10-04

### ✨ Añadido
- Interfaz de comandos CLI ultrarrápida: `powermonitor obtain W`, `--cpu`, `--gpu`, y comando `status`.
- Desglose interactivo del consumo basal al hacer clic (RAM, Chipset, Ventiladores, USB, Misceláneos).
- Algoritmo dinámico de ventiladores según temperatura real del procesador.
- Esquinas redondeadas nativas de Windows 11 (DWM corner preference).

---

## [0.0.1] — 2026-05-04

### ✨ Primer Prototipo
- Integración inicial con LibreHardwareMonitor.
- Lectura básica de sensores RAPL para CPU y NVML para GPU.
- Base de datos SQLite para almacenamiento de lecturas históricas.
- Gráficos básicos con LiveCharts2.
