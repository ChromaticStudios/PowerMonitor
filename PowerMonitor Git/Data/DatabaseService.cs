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
                mode        TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_ts ON power_readings(timestamp);
            """);

        TryAddColumn("disk_watts", "REAL NOT NULL DEFAULT 0");
        TryAddColumn("basal_watts", "REAL NOT NULL DEFAULT 0");
        TryAddColumn("total_watts", "REAL NOT NULL DEFAULT 0");
    }

    private void TryAddColumn(string col, string def)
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
// ReadingsRepository — consultas para gráficos e histórico
// FIX CRÍTICO: los timestamps se guardan como DateTime.Now (hora local con offset
// ej: "2025-05-03T22:00:18.000-03:00"). SQLite datetime('now') devuelve UTC.
// Solución: usar substr(timestamp,1,10) para extraer "YYYY-MM-DD" y comparar
// contra date('now','localtime'). Esto evita todo el problema UTC/local.
// ─────────────────────────────────────────────────────────────────────────────

public sealed class ReadingsRepository
{
    private readonly SqliteConnection _conn;

    public ReadingsRepository(DatabaseService db) => _conn = db.Connection;

    public record PeriodStats(float AvgWatts, float MinWatts, float MaxWatts, int Count);
    public record ChartPoint(DateTime Time, float AvgWatts, float MinWatts, float MaxWatts);

    // ── Estadísticas del período ──────────────────────────────────────────────

    public PeriodStats GetTodayStats()
    {
        // Comparación de string: "2025-05-03" >= "2025-05-03"
        return QueryStats("""
            WHERE substr(timestamp, 1, 10) = date('now', 'localtime')
              AND total_watts > 0
            """);
    }

    public PeriodStats GetWeekStats()
    {
        return QueryStats("""
            WHERE substr(timestamp, 1, 10) >= date('now', 'localtime', '-7 days')
              AND total_watts > 0
            """);
    }

    public PeriodStats GetMonthStats()
    {
        return QueryStats("""
            WHERE substr(timestamp, 1, 10) >= date('now', 'localtime', 'start of month')
              AND total_watts > 0
            """);
    }

    public PeriodStats GetLastMonthStats()
    {
        return QueryStats("""
            WHERE substr(timestamp, 1, 10) BETWEEN
                  date('now', 'localtime', '-60 days') AND
                  date('now', 'localtime', '-30 days')
              AND total_watts > 0
            """);
    }

    private PeriodStats QueryStats(string whereClause)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT AVG(total_watts), MIN(total_watts), MAX(total_watts), COUNT(*)
            FROM power_readings
            {whereClause};
            """;
        using var r = cmd.ExecuteReader();
        if (r.Read() && !r.IsDBNull(0))
            return new PeriodStats(
                (float)r.GetDouble(0),
                (float)r.GetDouble(1),
                (float)r.GetDouble(2),
                r.GetInt32(3));
        return new PeriodStats(0, 0, 0, 0);
    }

    // ── Datos para gráficos históricos ────────────────────────────────────────

    /// <summary>Agrupado por hora — para el día actual.</summary>
    public List<ChartPoint> GetTodayChart()
    {
        return QueryChart("""
            SELECT
                substr(timestamp, 1, 13) || ':00:00' as t,
                AVG(total_watts), MIN(total_watts), MAX(total_watts)
            FROM power_readings
            WHERE substr(timestamp, 1, 10) = date('now', 'localtime')
              AND total_watts > 0
            GROUP BY substr(timestamp, 1, 13)
            ORDER BY t;
            """);
    }

    /// <summary>Agrupado por día — última semana.</summary>
    public List<ChartPoint> GetWeekChart()
    {
        return QueryChart("""
            SELECT
                substr(timestamp, 1, 10) || 'T12:00:00' as t,
                AVG(total_watts), MIN(total_watts), MAX(total_watts)
            FROM power_readings
            WHERE substr(timestamp, 1, 10) >= date('now', 'localtime', '-7 days')
              AND total_watts > 0
            GROUP BY substr(timestamp, 1, 10)
            ORDER BY t;
            """);
    }

    /// <summary>Agrupado por día — último mes.</summary>
    public List<ChartPoint> GetMonthChart()
    {
        return QueryChart("""
            SELECT
                substr(timestamp, 1, 10) || 'T12:00:00' as t,
                AVG(total_watts), MIN(total_watts), MAX(total_watts)
            FROM power_readings
            WHERE substr(timestamp, 1, 10) >= date('now', 'localtime', '-30 days')
              AND total_watts > 0
            GROUP BY substr(timestamp, 1, 10)
            ORDER BY t;
            """);
    }

    private List<ChartPoint> QueryChart(string sql)
    {
        var result = new List<ChartPoint>(32);
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            // Parsear la cadena ISO sin offset (ya extrajimos solo fecha/hora)
            if (DateTime.TryParse(r.GetString(0), out var dt))
                result.Add(new ChartPoint(
                    dt,
                    (float)r.GetDouble(1),
                    (float)r.GetDouble(2),
                    (float)r.GetDouble(3)));
        }
        return result;
    }

    // ── Exportar CSV ──────────────────────────────────────────────────────────

    public void ExportCsv(string outputPath, int lastDays = 30)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT timestamp, cpu_watts, gpu_watts, disk_watts, basal_watts, total_watts, mode
            FROM power_readings
            WHERE substr(timestamp, 1, 10) >= date('now', 'localtime', '-{lastDays} days')
            ORDER BY timestamp DESC;
            """;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# PowerMonitor Export");
        sb.AppendLine($"# GeneratedAt,{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"# RangeDays,{lastDays}");
        sb.AppendLine("#");
        sb.AppendLine("timestamp,cpu_watts,gpu_watts,disk_watts,basal_watts,total_watts,mode");

        double totalSum = 0;
        double min = double.MaxValue;
        double max = double.MinValue;
        int count = 0;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var total = r.GetDouble(5);
            totalSum += total;
            min = Math.Min(min, total);
            max = Math.Max(max, total);
            count++;

            sb.AppendLine(
                $"{r.GetString(0)}," +
                $"{(r.IsDBNull(1) ? "" : r.GetDouble(1).ToString("F2"))}," +
                $"{(r.IsDBNull(2) ? "" : r.GetDouble(2).ToString("F2"))}," +
                $"{r.GetDouble(3):F2},{r.GetDouble(4):F2}," +
                $"{total:F2},{r.GetString(6)}");
        }

        if (count > 0)
        {
            sb.AppendLine("#");
            sb.AppendLine("# Summary");
            sb.AppendLine($"# Samples,{count}");
            sb.AppendLine($"# AvgTotalWatts,{(totalSum / count):F2}");
            sb.AppendLine($"# MinTotalWatts,{min:F2}");
            sb.AppendLine($"# MaxTotalWatts,{max:F2}");
        }

        System.IO.File.WriteAllText(outputPath, sb.ToString());
    }
}
