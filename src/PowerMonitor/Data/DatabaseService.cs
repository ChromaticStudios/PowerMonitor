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
    public readonly object Lock = new();

    public DatabaseService(string dbPath)
    {
        var dir = System.IO.Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);

        _conn = new SqliteConnection($"Data Source={dbPath}");
        _conn.Open();
        Exec("PRAGMA busy_timeout=5000;");
        Exec("PRAGMA journal_mode=WAL;");
        Exec("PRAGMA synchronous=NORMAL;");
        Exec("PRAGMA wal_autocheckpoint=200;");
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
        lock (Lock)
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
    }

    public int CleanupOldReadings(int keepDays = 90)
    {
        lock (Lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "DELETE FROM power_readings WHERE substr(timestamp,1,10) < date('now','localtime','-' || $days || ' days');";
            cmd.Parameters.AddWithValue("$days", keepDays);
            int deleted = cmd.ExecuteNonQuery();
            if (deleted > 0)
            {
                Exec("PRAGMA wal_checkpoint(TRUNCATE);");
            }
            return deleted;
        }
    }

    private void Exec(string sql)
    {
        lock (Lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    public SqliteConnection Connection => _conn;
    public void Dispose()
    {
        lock (Lock)
        {
            try
            {
                using var cmd = _conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
                cmd.ExecuteNonQuery();
            }
            catch { }
            _conn.Close();
            _conn.Dispose();
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────────
// ReadingsRepository
// ─────────────────────────────────────────────────────────────────────────────

public sealed class ReadingsRepository
{
    private readonly DatabaseService _db;
    private readonly SqliteConnection _conn;

    public ReadingsRepository(DatabaseService db)
    {
        _db = db;
        _conn = db.Connection;
    }

    public record PeriodStats(float AvgWatts, float MinWatts, float MaxWatts, int Count);
    public record ChartPoint(DateTime Time, float AvgWatts, float MinWatts, float MaxWatts);

    // ── Estadísticas ──────────────────────────────────────────────────────────

    public PeriodStats GetTodayStats() => QueryStats(
        "WHERE substr(timestamp,1,10) = date('now','localtime') AND total_watts > 0");

    public PeriodStats GetWeekStats() => QueryStats(
        "WHERE substr(timestamp,1,10) >= date('now','localtime','-7 days') AND total_watts > 0");

    public PeriodStats GetMonthStats() => QueryStats(
        "WHERE substr(timestamp,1,10) >= date('now','localtime','start of month') AND total_watts > 0");

    public PeriodStats GetYearStats() => QueryStats(
        "WHERE substr(timestamp,1,10) >= date('now','localtime','-365 days') AND total_watts > 0");

    private PeriodStats QueryStats(string where)
    {
        lock (_db.Lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = $"SELECT AVG(total_watts),MIN(total_watts),MAX(total_watts),COUNT(*) FROM power_readings {where};";
            using var r = cmd.ExecuteReader();
            if (r.Read() && !r.IsDBNull(0))
                return new PeriodStats((float)r.GetDouble(0), (float)r.GetDouble(1), (float)r.GetDouble(2), r.GetInt32(3));
            return new PeriodStats(0, 0, 0, 0);
        }
    }

    // ── Gráficos ─────────────────────────────────────────────────────────────

    /// <summary>
    /// HOY: Agrupa por horas completas (00:00, 01:00, ..., 23:00) para graficar una curva horaria limpia.
    /// </summary>
    public List<ChartPoint> GetTodayChart()
    {
        lock (_db.Lock)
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
    public List<ChartPoint> GetWeekChart()
    {
        lock (_db.Lock)
        {
            return QueryChart("""
                SELECT
                    substr(timestamp,1,10) || 'T12:00:00' as t,
                    AVG(total_watts),
                    MIN(total_watts),
                    MAX(total_watts)
                FROM power_readings
                WHERE substr(timestamp,1,10) >= date('now','localtime','-7 days')
                  AND total_watts > 0
                GROUP BY substr(timestamp,1,10)
                ORDER BY t;
                """);
        }
    }

    /// <summary>MES: agrupado por día, últimos 30 días.</summary>
    public List<ChartPoint> GetMonthChart()
    {
        lock (_db.Lock)
        {
            return QueryChart("""
                SELECT
                    substr(timestamp,1,10) || 'T12:00:00' as t,
                    AVG(total_watts),
                    MIN(total_watts),
                    MAX(total_watts)
                FROM power_readings
                WHERE substr(timestamp,1,10) >= date('now','localtime','-30 days')
                  AND total_watts > 0
                GROUP BY substr(timestamp,1,10)
                ORDER BY t;
                """);
        }
    }

    /// <summary>AÑO: agrupado por mes, últimos 12 meses (máximo 12 puntos).</summary>
    public List<ChartPoint> GetYearChart()
    {
        lock (_db.Lock)
        {
            return QueryChart("""
                SELECT
                    substr(timestamp,1,7) || '-01T12:00:00' as t,
                    AVG(total_watts),
                    MIN(total_watts),
                    MAX(total_watts)
                FROM power_readings
                WHERE substr(timestamp,1,10) >= date('now','localtime','-365 days')
                  AND total_watts > 0
                GROUP BY substr(timestamp,1,7)
                ORDER BY t;
                """);
        }
    }

    private List<ChartPoint> QueryChart(string sql)
    {
        var result = new List<ChartPoint>(128);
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
        lock (_db.Lock)
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = """
                SELECT timestamp, cpu_watts, gpu_watts, disk_watts, basal_watts, total_watts, mode
                FROM power_readings
                WHERE substr(timestamp,1,10) >= date('now','localtime','-' || $days || ' days')
                ORDER BY timestamp ASC;
                """;
            cmd.Parameters.AddWithValue("$days", lastDays);

            var stats = QueryStats($"WHERE substr(timestamp,1,10) >= date('now','localtime','-{lastDays} days') AND total_watts > 0");

            var sb = new System.Text.StringBuilder();

            sb.AppendLine("# ══════════════════════════════════════════════════════════");
            sb.AppendLine("#   PowerMonitor — Exportación de datos");
            sb.AppendLine("#   Chromatic Studios");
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
            double sumWatts = 0;
            int count = 0;
            DateTime? prevTs = null;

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

                DateTime currentTs = DateTime.TryParse(ts, out var parsed) ? parsed : DateTime.Now;
                double dtHours = prevTs.HasValue ? Math.Max(0.0001, Math.Min((currentTs - prevTs.Value).TotalHours, 1.0)) : (5.0 / 60.0);
                prevTs = currentTs;

                double kwh = (total / 1000.0) * dtHours;
                double cost = (total / 1000.0) * pricePerKwh; // Costo horario instantáneo
                totalKwh += kwh;
                sumWatts += total;
                count++;

                string fecha = ts.Length >= 10 ? ts[..10] : ts;
                string hora = ts.Length >= 19 ? ts[11..19] : "";

                sb.AppendLine($"{fecha};{hora};{cpu};{gpu};{disk};{basal};{total:F2};{currency} {cost:F4};{mode}");
            }

            if (count > 0)
            {
                double avgWatts = sumWatts / count;
                sb.AppendLine();
                sb.AppendLine("# ──────────────────────────────────────────────────────────");
                sb.AppendLine($"# RESUMEN FINANCIERO ({count} lecturas)");
                sb.AppendLine($"# kWh acumulados (integración): {totalKwh:F3} kWh");
                sb.AppendLine($"# Costo total acumulado:       {currency} {totalKwh * pricePerKwh:N2}");
                sb.AppendLine($"# Promedio de consumo:         {avgWatts:F1} W");
                sb.AppendLine($"# Costo mensual proyectado:    {currency} {(avgWatts / 1000.0 * 24 * 30 * pricePerKwh):N2}");
                sb.AppendLine("# ══════════════════════════════════════════════════════════");
            }

            System.IO.File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
    }
}