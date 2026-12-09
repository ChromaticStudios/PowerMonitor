#!/usr/bin/env node
// PowerMonitor MCP (stdio) - sin dependencias. Requiere Node 18+ y PowerMonitor corriendo.
// Consulta la API local http://127.0.0.1:52415 (sin permisos de Administrador).
// Variable opcional: POWERMONITOR_URL (por defecto http://127.0.0.1:52415)

const BASE = (process.env.POWERMONITOR_URL || "http://127.0.0.1:52415").replace(/\/$/, "");

async function api(path, init) {
  const res = await fetch(BASE + path, { signal: AbortSignal.timeout(4000), ...init });
  if (!res.ok) throw new Error(`HTTP ${res.status} en ${path}`);
  return res.json();
}

const text = (obj) => ({ content: [{ type: "text", text: typeof obj === "string" ? obj : JSON.stringify(obj, null, 2) }] });

const TOOLS = [
  {
    name: "get_battery",
    description: "Batería solar de PowerMonitor: % restante, Wh, tiempo aproximado restante, generación solar (W), balance y clima. Solo útil si el Modo Solar está activo.",
    inputSchema: { type: "object", properties: {}, additionalProperties: false },
    run: async () => {
      const b = await api("/api/battery");
      if (!b.solarEnabled) return text("Modo Solar desactivado en PowerMonitor.");
      const mins = b.estimatedRemainingMinutes;
      return text({
        resumen: `Batería ${b.batteryPercent}% (${b.batteryRemainingWh}/${b.batteryTotalWh} Wh) | ${b.batteryAutonomyDisplay} | Solar ${b.solarGenerationWatts} W (${b.weatherCondition}) | ${b.solarBalanceDisplay}`,
        enBateria: b.isOnBattery,
        minutosRestantes: mins ?? null,
        ...b,
      });
    },
  },
  {
    name: "get_status",
    description: "Telemetría completa de PowerMonitor: consumo total/CPU/GPU/basal en Watts, temperaturas, proceso top y estado solar/batería.",
    inputSchema: { type: "object", properties: {}, additionalProperties: false },
    run: async () => text(await api("/api/status")),
  },
  {
    name: "can_run_task",
    description: "Responde si la batería alcanza para una tarea de N minutos al consumo actual (con margen de seguridad del 20%).",
    inputSchema: {
      type: "object",
      properties: { minutes: { type: "number", description: "Duración estimada de la tarea en minutos" } },
      required: ["minutes"],
      additionalProperties: false,
    },
    run: async ({ minutes }) => {
      const b = await api("/api/battery");
      if (!b.solarEnabled) return text({ ok: true, motivo: "Modo Solar desactivado: no hay límite de batería que monitorear." });
      if (!b.isOnBattery || b.estimatedRemainingMinutes == null)
        return text({ ok: true, motivo: `Sin drenaje neto (${b.batteryAutonomyDisplay}).`, bateria: b.batteryPercent });
      const needed = Number(minutes) * 1.2;
      const ok = b.estimatedRemainingMinutes >= needed;
      return text({
        ok,
        minutosDisponibles: b.estimatedRemainingMinutes,
        minutosNecesariosConMargen: Math.round(needed),
        bateria: b.batteryPercent,
        consumoWatts: b.totalConsumptionWatts,
      });
    },
  },
];

function send(msg) {
  process.stdout.write(JSON.stringify(msg) + "\n");
}

async function handle(req) {
  const { id, method, params } = req;
  try {
    if (method === "initialize") {
      return send({
        jsonrpc: "2.0", id,
        result: {
          protocolVersion: params?.protocolVersion || "2024-11-05",
          capabilities: { tools: {} },
          serverInfo: { name: "powermonitor", version: "0.1.0" },
        },
      });
    }
    if (method === "ping") return send({ jsonrpc: "2.0", id, result: {} });
    if (method === "tools/list") {
      return send({ jsonrpc: "2.0", id, result: { tools: TOOLS.map(({ run, ...t }) => t) } });
    }
    if (method === "tools/call") {
      const tool = TOOLS.find((t) => t.name === params?.name);
      if (!tool) return send({ jsonrpc: "2.0", id, error: { code: -32602, message: `Tool desconocida: ${params?.name}` } });
      try {
        return send({ jsonrpc: "2.0", id, result: await tool.run(params.arguments || {}) });
      } catch (e) {
        const hint = e.name === "TimeoutError" || e.cause ? " ¿PowerMonitor está abierto y la API Local activada (puerto 52415)?" : "";
        return send({ jsonrpc: "2.0", id, result: { isError: true, content: [{ type: "text", text: `Error: ${e.message}.${hint}` }] } });
      }
    }
    if (id !== undefined) send({ jsonrpc: "2.0", id, error: { code: -32601, message: `Método no soportado: ${method}` } });
  } catch (e) {
    if (id !== undefined) send({ jsonrpc: "2.0", id, error: { code: -32603, message: e.message } });
  }
}

let buf = "";
process.stdin.setEncoding("utf8");
process.stdin.on("data", (chunk) => {
  buf += chunk;
  let i;
  while ((i = buf.indexOf("\n")) >= 0) {
    const line = buf.slice(0, i).trim();
    buf = buf.slice(i + 1);
    if (!line) continue;
    try { handle(JSON.parse(line)); } catch { /* línea inválida: ignorar */ }
  }
});
