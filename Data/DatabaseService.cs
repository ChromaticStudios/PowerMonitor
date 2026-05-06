using Microsoft.Data.Sqlite;

namespace PowerMonitor.Data;

public readonly record struct PowerReading(
    DateTime Timestamp,
    float? CpuWatts,
    float? GpuWatts,
    float DiskWatts,
    float BasalWatts,
    float TotalWatts,
    string Mode);

public sealed class DatabaseService : IDisposable
{
    private readonly SqliteConnection _conn;

    public DatabaseService(string dbPath)
    {
        var dir = System.IO.Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

        _conn = new SqliteConnection($"Data Source={dbPath}");
        _conn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=NORMAL;");
        Exec("PRAGMA cache_size=-4096;");
        InitSchema();
    }

    private void InitSchema()
    {
        Exec("""
            CREATE TABLE IF NOT EXISTS power_readings (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp   TEXT    NOT NULL,
                cpu_watts   REAL,
                gpu_watts   REAL,
                disk_watts  REAL    NOT NULL DEFAULT 0,
                basal_watts REAL    NOT NULL DEFAULT 0,
                total_watts REAL    NOT NULL DEFAULT 0,
                mode        TEXT    NOT NULL DEFAULT 'Media'
            );
            CREATE INDEX IF NOT EXISTS idx_ts ON power_readings(timestamp);
            """);

        TryAddCol("disk_watts", "REAL NOT NULL DEFAULT 0");
        TryAddCol("basal_watts", "REAL NOT NULL DEFAULT 0");
        TryAddCol("total_watts", "REAL NOT NULL DEFAULT 0");
        TryAddCol("mode", "TEXT NOT NULL DEFAULT 'Media'");
    }

    private void TryAddCol(string col, string def)
    {
        try { Exec($"ALTER TABLE power_readings ADD COLUMN {col} {def};"); }
        catch (SqliteException) { }
    }

    public void Insert(PowerReading r)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO power_readings
                (timestamp, cpu_watts, gpu_watts, disk_watts, basal_watts, total_watts, mode)
            VALUES ($ts, $cpu, $gpu, $disk, $basal, $total, $mode);
            """;
        cmd.Parameters.AddWithValue("$ts", r.Timestamp.ToString("o"));
        cmd.Parameters.AddWithValue("$cpu", (object?)r.CpuWatts ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gpu", (object?)r.GpuWatts ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$disk", r.DiskWatts);
        cmd.Parameters.AddWithValue("$basal", r.BasalWatts);
        cmd.Parameters.AddWithValue("$total", r.TotalWatts);
        cmd.Parameters.AddWithValue("$mode", r.Mode);
        cmd.ExecuteNonQuery();
    }

    private void Exec(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public SqliteConnection Connection => _conn;
    public void Dispose() { _conn.Close(); _conn.Dispose(); }
}

// ─────────────────────────────────────────────────────────────────────────────
// ReadingsRepository
//
// CRÍTICO — Por qué usamos substr(timestamp,1,10):
// Los timestamps se guardan con offset local, ej: "2026-05-04T15:18:05.000-03:00"
// SQLite date('now') devuelve UTC. date('now','localtime') devuelve hora local.
// substr(timestamp,1,10) extrae "2026-05-04" que es SIEMPRE la fecha local.
// Comparar esa string con date('now','localtime') funciona correctamente.
//
// CRÍTICO — Promedio real:
// AVG(total_watts) es el promedio matemático de TODAS las lecturas del período.
// NO es (MIN+MAX)/2. El gráfico muestra la línea de promedio real.
// ─────────────────────────────────────────────────────────────────────────────

public sealed class ReadingsRepository
{
    private readonly SqliteConnection _conn;

    public ReadingsRepository(DatabaseService db) => _conn = db.Connection;

    public record PeriodStats(float AvgWatts, float MinWatts, float MaxWatts, int Count);
    public record ChartPoint(DateTime Time, float AvgWatts, float MinWatts, float MaxWatts);

    // ── Estadísticas ──────────────────────────────────────────────────────────

    public PeriodStats GetTodayStats() => QueryStats(
        "WHERE substr(timestamp,1,10) = date('now','localtime') AND total_watts > 0");

    public PeriodStats GetWeekStats() => QueryStats(
        "WHERE substr(timestamp,1,10) >= date('now','localtime','-7 days') AND total_watts > 0");

    public PeriodStats GetMonthStats() => QueryStats(
        "WHERE substr(timestamp,1,10) >= date('now','localtime','start of month') AND total_watts > 0");

    private PeriodStats QueryStats(string where)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT AVG(total_watts),MIN(total_watts),MAX(total_watts),COUNT(*) FROM power_readings {where};";
        using var r = cmd.ExecuteReader();
        if (r.Read() && !r.IsDBNull(0))
            return new PeriodStats((float)r.GetDouble(0), (float)r.GetDouble(1), (float)r.GetDouble(2), r.GetInt32(3));
        return new PeriodStats(0, 0, 0, 0);
    }

    // ── Gráficos ─────────────────────────────────────────────────────────────

    /// <summary>
    /// HOY: Detecta si hay datos de solo 1 hora.
    /// Si es así, agrupa por MINUTO. Si hay múltiples horas, agrupa por HORA.
    /// </summary>
    public List<ChartPoint> GetTodayChart()
    {
        // Primero, verificar el rango de horas disponibles hoy
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT 
                COUNT(DISTINCT substr(timestamp,1,13)) as hour_count,
                MIN(substr(timestamp,1,13)) as first_hour,
                MAX(substr(timestamp,1,13)) as last_hour
            FROM power_readings
            WHERE substr(timestamp,1,10) = date('now','localtime')
              AND total_watts > 0;
            """;

        int hourCount = 0;
        using (var r = cmd.ExecuteReader())
        {
            if (r.Read() && !r.IsDBNull(0))
                hourCount = r.GetInt32(0);
        }

        // Si solo hay datos de 1 hora, agrupar por MINUTO. Sino, por HORA
        if (hourCount <= 1)
        {
            return QueryChart("""
                SELECT
                    substr(timestamp,1,16) || ':00' as t,
                    AVG(total_watts),
                    MIN(total_watts),
                    MAX(total_watts)
                FROM power_readings
                WHERE substr(timestamp,1,10) = date('now','localtime')
                  AND total_watts > 0
                GROUP BY substr(timestamp,1,16)
                ORDER BY t;
                """);
        }
        else
        {
            return QueryChart("""
                SELECT
                    substr(timestamp,1,13) || ':00:00' as t,
                    AVG(total_watts),
                    MIN(total_watts),
                    MAX(total_watts)
                FROM power_readings
                WHERE substr(timestamp,1,10) = date('now','localtime')
                  AND total_watts > 0
                GROUP BY substr(timestamp,1,13)
                ORDER BY t;
                """);
        }
    }

    /// <summary>SEMANA: agrupado por día, últimos 7 días.</summary>
    public List<ChartPoint> GetWeekChart() => QueryChart("""
        SELECT
            substr(timestamp,1,10) || 'T12:00:00' as t,
            AVG(total_watts),
            MIN(total_watts),
            MAX(total_watts)
        FROM power_readings
        WHERE datetime(substr(timestamp,1,19)) >= datetime((SELECT date('now','localtime')),'-7 days')
          AND total_watts > 0
        GROUP BY substr(timestamp,1,10)
        ORDER BY t;
        """);

    /// <summary>MES: agrupado por día, últimos 30 días.</summary>
    public List<ChartPoint> GetMonthChart() => QueryChart("""
        SELECT
            substr(timestamp,1,10) || 'T12:00:00' as t,
            AVG(total_watts),
            MIN(total_watts),
            MAX(total_watts)
        FROM power_readings
        WHERE datetime(substr(timestamp,1,19)) >= datetime((SELECT date('now','localtime')),'-30 days')
          AND total_watts > 0
        GROUP BY substr(timestamp,1,10)
        ORDER BY t;
        """);

    private List<ChartPoint> QueryChart(string sql)
    {
        var result = new List<ChartPoint>(64);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (DateTime.TryParse(r.GetString(0), out var dt))
                result.Add(new ChartPoint(dt, (float)r.GetDouble(1), (float)r.GetDouble(2), (float)r.GetDouble(3)));
        return result;
    }

    // ── Exportar CSV ──────────────────────────────────────────────────────────

    public void ExportCsv(string path, int lastDays, float pricePerKwh, string currency)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT timestamp, cpu_watts, gpu_watts, disk_watts, basal_watts, total_watts, mode
            FROM power_readings
            WHERE substr(timestamp,1,10) >= date('now','localtime','-{lastDays} days')
            ORDER BY timestamp ASC;
            """;

        // Calcular stats rápido primero
        var stats = QueryStats($"WHERE substr(timestamp,1,10) >= date('now','localtime','-{lastDays} days') AND total_watts > 0");

        var sb = new System.Text.StringBuilder();

        sb.AppendLine("# ══════════════════════════════════════════════════════════");
        sb.AppendLine("#   PowerMonitor — Exportación de datos");
        sb.AppendLine("#   Chromatic Studios | Gael Graff, CEO");
        sb.AppendLine("# ══════════════════════════════════════════════════════════");
        sb.AppendLine($"# Exportado:  {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        sb.AppendLine($"# Período:    Últimos {lastDays} días");
        sb.AppendLine($"# Precio kWh: {currency} {pricePerKwh:F2}");
        if (stats.Count > 0)
        {
            sb.AppendLine($"# Promedio:   {stats.AvgWatts:F1} W");
            sb.AppendLine($"# Mínimo:     {stats.MinWatts:F1} W");
            sb.AppendLine($"# Máximo:     {stats.MaxWatts:F1} W");
            sb.AppendLine($"# Lecturas:   {stats.Count}");
        }
        sb.AppendLine("# ──────────────────────────────────────────────────────────");
        sb.AppendLine();
        sb.AppendLine("Fecha;Hora;CPU (W);GPU (W);Discos (W);Extras (W);Total (W);Costo/hora;Modo");
        sb.AppendLine();

        double totalKwh = 0;
        int count = 0;

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var ts = r.GetString(0);
            string cpu = r.IsDBNull(1) ? "N/D" : r.GetDouble(1).ToString("F2");
            string gpu = r.IsDBNull(2) ? "N/D" : r.GetDouble(2).ToString("F2");
            string disk = r.GetDouble(3).ToString("F2");
            string basal = r.GetDouble(4).ToString("F2");
            double total = r.GetDouble(5);
            string mode = r.GetString(6);

            double kwh = total / 1000.0;
            double cost = kwh * pricePerKwh;
            totalKwh += kwh;
            count++;

            string fecha = ts.Length >= 10 ? ts[..10] : ts;
            string hora = ts.Length >= 19 ? ts[11..19] : "";

            sb.AppendLine($"{fecha};{hora};{cpu};{gpu};{disk};{basal};{total:F2};{currency} {cost:F4};{mode}");
        }

        if (count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("# ──────────────────────────────────────────────────────────");
            sb.AppendLine($"# RESUMEN FINANCIERO ({count} lecturas)");
            sb.AppendLine($"# kWh acumulados (estimado):  {totalKwh:F3} kWh");
            sb.AppendLine($"# Costo total estimado:       {currency} {totalKwh * pricePerKwh:N2}");
            sb.AppendLine($"# Promedio de consumo:        {(totalKwh / count * 1000):F1} W");
            sb.AppendLine($"# Costo mensual proyectado:   {currency} {(totalKwh / count * 1000 / 1000 * 24 * 30 * pricePerKwh):N2}");
            sb.AppendLine("# ══════════════════════════════════════════════════════════");
        }

        System.IO.File.WriteAllText(path, sb.ToString(), System.Text.Encoding.UTF8);
    }
}