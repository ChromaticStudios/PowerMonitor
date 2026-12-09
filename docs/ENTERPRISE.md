# PowerMonitor Enterprise (0.3.0) — Guía Completa de Hub & Flota

PowerMonitor Enterprise permite monitorear y centralizar el consumo eléctrico, temperaturas, hardware y costos de múltiples computadoras en tiempo real.

Está diseñado con una arquitectura **100% nativa en C# y .NET 10** (sin Electron, sin navegadores web pesados y sin servidores Node.js). Se compone de dos modos:

1. **`powermonitor server` (Hub Central):** Se ejecuta en una PC principal para agregar las métricas de toda la flota, calcular consumos totales en kW y proyectar el costo eléctrico global por departamento.
2. **`powermonitor client` (Agente Headless):** Se ejecuta en segundo plano o consola en cada PC cliente, leyendo directamente los sensores y transmitiendo la telemetría en tiempo real por TCP.

---

## 1. Prueba Rápida en 1 Minuto (En esta misma PC)

Para verificar cómo funciona el sistema sin configurar redes ni IPs:

1. Abre un CMD o PowerShell y ejecuta el servidor:
   ```cmd
   powermonitor server
   ```
2. Abre una **segunda** ventana de CMD o PowerShell y ejecuta el cliente:
   ```cmd
   powermonitor client
   ```

¡Listo! El cliente se conectará automáticamente al servidor local (`127.0.0.1:52400`) y verás la tabla de tu PC actualizándose en vivo cada 2 segundos.

---

## 2. Monitoreo en Red Local (LAN / Wi-Fi)

Cuando quieras conectar múltiples PCs en tu casa, estudio, oficina o granja de render:

### Paso 1: En la PC Servidor
Ejecuta:
```cmd
powermonitor server
```
El servidor detectará de forma automática todas las interfaces de red de tu PC (Ethernet, Wi-Fi, VPN) y te mostrará en pantalla los comandos exactos para conectar tus otras PCs:

```text
==========================================================================
  POWERMONITOR ENTERPRISE SERVER - HUB DE FLOTA [Puerto: 52400]
  PCs Conectadas: 0/0 activas | Flota: 0,00 kW | Costo Est: $0 ARS/mes
==========================================================================
  DIRECCIONES DETECTADAS PARA CONECTAR TUS CLIENTES:
  ------------------------------------------------------------------
  * En esta misma PC:
      powermonitor client

  * En otras PCs de tu red local o VPN:
      powermonitor client 192.168.101.6   (Interfaz: Ethernet 2)
      powermonitor client 192.168.101.11  (Interfaz: Wi-Fi 2)
      powermonitor client 26.157.45.163   (Interfaz: Radmin VPN)
```

### Paso 2: En las otras PCs (Clientes)
Simplemente copia el comando que te indicó el servidor, escribiendo la IP directamente:

```cmd
powermonitor client 192.168.101.6
```

*(No hace falta escribir `--server`, puedes pasar la IP directamente como primer argumento).*

#### Opciones avanzadas para organizar tu flota:
Puedes asignar a cada máquina un departamento y un nombre identificador:
```cmd
powermonitor client 192.168.101.6 --dept "Render" --tag "PC-RENDER-01"
```
```cmd
powermonitor client 192.168.101.6 --dept "Oficina" --tag "CONTABILIDAD-02" --interval 5
```

---

## 3. Conexión entre Redes Separadas (Wi-Fi 2.4 GHz vs 5 GHz, Subredes distintas o Internet)

A veces, dos PCs no pueden comunicarse directamente en la red local debido a que:
- El router separa las frecuencias de 2.4 GHz y 5 GHz con **AP Isolation / Aislamiento de clientes**.
- Una PC está conectada a la red de Invitados y otra a la red principal.
- Una PC está conectada a un repetidor/router secundario con distinta subred (`192.168.2.x` vs `192.168.1.x`).
- Las PCs están en distintos domicilios, oficinas o usan redes móviles (4G/5G).

### Solución A (Recomendada y 100% Confiable): Red Mesh Virtual con Radmin VPN o Tailscale
Este método crea un túnel virtual cifrado directo entre las computadoras. Funciona **en cualquier circunstancia**, sin importar el tipo de Wi-Fi, sin importar si están en 2.4 GHz o 5 GHz, y sin necesidad de configurar el router:

1. Instala **Radmin VPN** (gratuito) o **Tailscale** en la PC Servidor y en las PCs Clientes.
2. Une las PCs a la misma red virtual.
3. El servidor te mostrará su IP virtual de Radmin VPN (por ejemplo `26.157.45.163`).
4. En cualquier PC cliente (sin importar en qué red esté), ejecuta:
   ```cmd
   powermonitor client 26.157.45.163
   ```
¡Se conectarán al instante con cero latencia y máxima seguridad!

### Solución B: Ajustes en el Router Wi-Fi
Si quieres usar la red local sin instalar VPN:
1. Accede al panel de administración de tu router (habitualmente `192.168.1.1` o `192.168.101.1`).
2. Ve a los ajustes de red inalámbrica (Wireless / Wi-Fi).
3. Busca la opción **"AP Isolation"**, **"Station Isolation"** o **"Aislamiento de AP"** y cámbiala a **Desactivado (Disabled)**.
4. Asegúrate de que las PCs no estén conectadas a la red Wi-Fi de Invitados (Guest Network).

---

## 4. Solución de Problemas Frecuentes

### 1) "EL PUERTO 52400 YA ESTÁ EN USO"
*(Error de Windows: `Solo se permite un uso de cada dirección de socket`)*
- **Causa:** Ya tienes una ventana con `powermonitor server` abierta y escuchando en el puerto 52400.
- **Solución 1:** Cierra la ventana anterior del servidor antes de abrir una nueva.
- **Solución 2:** O inicia este servidor en otro puerto alternativo:
  ```cmd
  powermonitor server 52401
  ```
  Y en los clientes:
  ```cmd
  powermonitor client 192.168.101.6:52401
  ```

### 2) "Tiempo de espera agotado al conectar" / "The operation was canceled"
- **Causa 1:** La dirección IP ingresada no pertenece a la PC que tiene el servidor abierto (por ejemplo, usar la IP de ejemplo `192.168.1.50` en lugar de la IP real de tu máquina). Usa la IP que muestra el servidor al iniciar.
- **Causa 2:** El Firewall de Windows está bloqueando las conexiones entrantes en el puerto 52400 en la PC Servidor.
  - Para permitir el puerto en el Firewall de Windows, abre PowerShell como Administrador en la PC Servidor y ejecuta:
    ```powershell
    netsh advfirewall firewall add rule name="PowerMonitor Server" dir=in action=allow protocol=TCP localport=52400
    ```

### 3) "Conexión rechazada"
- **Causa:** La IP de la máquina de destino es accesible, pero `powermonitor server` no está ejecutándose en ese momento.
- **Solución:** Inicia primero el servidor en la PC correspondiente antes de lanzar los clientes.

---

## 5. Referencia de Parámetros CLI

### Servidor (`powermonitor server`)
```cmd
powermonitor server [puerto] [opciones]
```
| Argumento | Descripción | Ejemplo |
|---|---|---|
| `[puerto]` | Puerto TCP a escuchar (por defecto `52400`). | `powermonitor server 52400` |
| `--port, -p` | Especificar puerto de forma explícita. | `powermonitor server --port 52401` |
| `--full, -f` | Modo de tabla completo (Nodo, Depto, CPU, GPU, Total). | `powermonitor server --full` |
| `--compact, -c` | Modo compacto (solo Nodo, Total W y Estado). | `powermonitor server --compact` |
| `--detailed, -d`| Modo detallado con Promedios y Máximos acumulados. | `powermonitor server --detailed` |
| `--minimal, -m` | Modo minimalista (solo resumen global en kW y por departamento). | `powermonitor server --minimal` |
| `--top, -n` | Limita la cantidad de nodos mostrados en pantalla (para +1000 PCs). | `powermonitor server --top 25` |
| `--dept, --filter`| Filtra nodos por nombre de departamento. | `powermonitor server --dept "Render"` |
| `--help, -h` | Muestra la ayuda interactiva del servidor. | `powermonitor server --help` |

### Cliente (`powermonitor client`)
```cmd
powermonitor client [servidor] [opciones]
```
| Argumento | Descripción | Ejemplo |
|---|---|---|
| `[servidor]` | IP o host del servidor (por defecto `127.0.0.1:52400`). | `powermonitor client 192.168.101.6` |
| `--server, -s` | Host alternativo del servidor. | `powermonitor client -s 26.157.45.163` |
| `--port, -p` | Puerto TCP si no se especificó en la IP. | `powermonitor client 192.168.101.6 -p 52400` |
| `--dept, -d` | Nombre del departamento o sector. | `--dept "Render"` o `-d "Oficina"` |
| `--tag, -t` | Etiqueta o nombre del nodo (por defecto: nombre de la PC). | `--tag "WORKSTATION-01"` |
| `--interval, -i` | Intervalo de envío de telemetría en segundos (por defecto `2s`). | `--interval 3` |
| `--help, -h` | Muestra la ayuda interactiva del cliente. | `powermonitor client --help` |

### Configuración y Preferencias (`powermonitor settings` / `config`)
```cmd
powermonitor settings                  :: Abre la mini GUI liviana y utilitaria
powermonitor config                    :: Muestra la configuración actual en la terminal
powermonitor config --price 120        :: Modifica el precio por kWh
powermonitor config --hours 8          :: Modifica horas de uso estimadas (ej. 8h oficina, 24h servidor)
powermonitor config --days 22          :: Modifica días de uso al mes (ej. 22 días hábiles)
powermonitor config --view compact     :: Cambia la vista por defecto de la terminal
```

---

## 6. Despliegue Masivo en Flotas de Miles de PCs (1.000 a 10.000+ máquinas)

Para organizaciones corporativas o campus con cientos o miles de computadoras:

1. **Instalación Silenciosa vía MSI (GPO / Microsoft Intune / SCCM):**
   ```cmd
   msiexec /i PowerMonitor-Setup.msi /qn /norestart
   ```
2. **Configuración Automática Machine-Wide:**
   Al desplegar el archivo `config.json` en `C:\ProgramData\PowerMonitor\config.json`, todos los clientes iniciarán automáticamente apuntando al servidor central corporativo sin requerir intervención de los usuarios ni abrir interfaces visuales.
3. **Servicio o Tarea Programada de Inicio Silencioso:**
   ```powershell
   # Registrar tarea en Windows para iniciar el agente al encender la PC (en segundo plano y sin ventana):
   schtasks /create /tn "PowerMonitorEnterpriseAgent" /tr "powermonitor client 10.0.0.50:52400" /sc onstart /ru SYSTEM
   ```
4. **Manejo de Carga en el Servidor:**
   El servidor TCP asíncrono soporta miles de conexiones simultáneas mediante I/O no bloqueante (`TcpClient` con streams asíncronos y semáforos de lectura). Para visualizar sin desbordar el búfer de la terminal de Windows:
   - Usa `--top 25` o `--top 50` para ver los nodos con mayor demanda energética en vivo.
   - Usa `--minimal` para ver el consumo agregado por piso o departamento en kW.
   - Usa `--dept "Render"` para monitorear únicamente un segmento crítico.


