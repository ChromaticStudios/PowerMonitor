# ⚖️ Términos de Servicio y Descargo de Responsabilidad (Disclaimer)

**PowerMonitor** es una herramienta de software desarrollada por **Chromatic Studios**.  
Al instalar, ejecutar o utilizar esta aplicación, aceptas los términos, limitaciones y condiciones detalladas a continuación.

---

## 1. Naturaleza de las Mediciones y Estimaciones (Disclaimer de Precisión)

### 1.1 Sensores de Silicio vs. Medidor de Pared (Enchufe Físico)
PowerMonitor obtiene información de telemetría a través de interfaces nativas del hardware y sistemas operativos:
- **CPU:** Registros RAPL (*Running Average Power Limit*) integrados por Intel y AMD en el propio procesador.
- **GPU:** Sensores de potencia reportados por el controlador gráfico a través de NVIDIA NVML o AMD ADL.
- **Discos y Basal:** Modelos matemáticos dinámicos calibrados según carga de bus, temperatura, estado de periféricos USB y tipo de componentes instalados (RAM, Chipset, ventiladores PWM).

**Importante:**  
PowerMonitor **no es un vatímetro físico de enchufe** (como un dispositivo Kill-A-Watt). Las lecturas reflejan la potencia de corriente continua (DC) demandada por los componentes internos del ordenador.  
El consumo real medido en el tomacorriente de la pared incluye pérdidas por la eficiencia de conversión de la fuente de alimentación (PSU), típicamente entre un 80% y un 94% según su certificación *80 PLUS* (Bronze, Silver, Gold, Platinum, Titanium). Para estimar el consumo de pared, la aplicación permite configurar la eficiencia de tu fuente de poder.

### 1.2 Facturación y Costos Eléctricos
Los cálculos financieros presentados en PowerMonitor (costo mensual proyectado, costo por hora, tarifas escalonadas con subsidios y presupuesto mensual) son **estimaciones de carácter informativo y orientativo**.  
Las tarifas reales de las empresas distribuidoras de energía eléctrica pueden verse afectadas por:
- Cargos fijos de servicio e impuestos gubernamentales (IVA, tasas municipales).
- Variaciones estacionales, factores de potencia y ajustes por combustible.
- Escalones tarifarios bimestrales o cargos por exceso de potencia reactiva.

**Chromatic Studios** no se responsabiliza por diferencias entre las proyecciones calculadas por el software y las facturas emitidas por tu proveedor de electricidad.

---

## 2. Seguridad del Hardware y Uso del Sistema

### 2.1 Operación de Solo Lectura (Non-Invasive)
PowerMonitor opera de manera estrictamente **pasiva y de solo lectura**. La aplicación:
- **No** modifica voltajes, frecuencias de reloj ni límites de energía (Power Limits / PL1 / PL2) del procesador o la tarjeta de video.
- **No** altera configuraciones de overclocking ni manipula curvas de ventiladores en la BIOS o el firmware del fabricante.
- Utiliza la biblioteca probada `LibreHardwareMonitorLib` para consultar registros públicos y seguros del sistema.

### 2.2 Limitación de Responsabilidad
Bajo ninguna circunstancia Chromatic Studios, sus directores, colaboradores o desarrolladores serán legalmente responsables por:
- Daños directos, indirectos o accidentales a cualquier componente de hardware.
- Pérdida de datos o interrupciones en la actividad laboral o de juego.
- Sobrecalentamiento atribuible a fallas preexistentes de ventilación o manipulación de hardware por parte del usuario.

---

## 3. Privacidad y Tratamiento de Datos

- **100% Local y Privado:** PowerMonitor **no recopila, no transmite ni vende tus datos**.
- Todas las lecturas históricas se guardan de forma exclusiva en una base de datos local SQLite (`power_log.db`) alojada en tu propio equipo.
- No existe telemetría externa obligatoria ni seguimiento analítico de usuario.
- La integración con **Discord Rich Presence** únicamente envía información pública a tu cliente local de Discord si activas la opción manualmente en la configuración.

---

## 4. Propiedad Intelectual

El software PowerMonitor, su código fuente, arquitectura, marcas comerciales, isotipos (emblema de Chromatic Studios) y logotipos tipográficos son propiedad exclusiva de **Chromatic Studios** y su creador **Gael Graff**.  
Queda prohibida la redistribución no autorizada, ingeniería inversa o comercialización de versiones modificadas sin consentimiento previo por escrito de Chromatic Studios.

---

© 2026 **Chromatic Studios**. Todos los derechos reservados.
