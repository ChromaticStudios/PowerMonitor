using System.IO;

namespace PowerMonitor.Config;

/// <summary>
/// Gestiona las rutas de almacenamiento persistente centralizado de PowerMonitor.
/// Toda la información (base de datos SQLite histórica y configuración) se guarda
/// de forma permanente en %AppData%\Chromatic Studios\PowerMonitor\ para evitar
/// pérdidas de datos al recompilar, actualizar versiones o alternar entre ejecutables.
/// </summary>
public static class AppPaths
{
    private static readonly string _appDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Chromatic Studios",
        "PowerMonitor");

    public static string AppDataDir
    {
        get
        {
            if (!Directory.Exists(_appDataDir))
            {
                Directory.CreateDirectory(_appDataDir);
            }
            return _appDataDir;
        }
    }

    public static string ConfigPath => Path.Combine(AppDataDir, "config.json");
    public static string DatabasePath => Path.Combine(AppDataDir, "power_log.db");

    /// <summary>
    /// Inicializa las carpetas y migra automáticamente bases de datos o configuraciones
    /// existentes previas (ej: de compilaciones anteriores en la carpeta del ejecutable).
    /// </summary>
    public static void EnsureInitialized()
    {
        try
        {
            if (!Directory.Exists(AppDataDir))
            {
                Directory.CreateDirectory(AppDataDir);
            }

            var baseDir = AppContext.BaseDirectory;

            // 1. Migración de Base de Datos SQLite (power_log.db)
            if (!File.Exists(DatabasePath))
            {
                // Buscar posibles bases de datos anteriores para no perder el historial de ayer
                var candidateDbs = new[]
                {
                    Path.Combine(baseDir, "power_log.db"),
                    Path.Combine(baseDir, "..", "AppPublish", "power_log.db"),
                    Path.Combine(baseDir, "..", "..", "..", "bin", "AppPublish", "power_log.db"),
                    Path.Combine(baseDir, "..", "..", "..", "publish", "power_log.db"),
                    @"E:\Downloads\PowerMonitor\bin\AppPublish\power_log.db",
                    @"E:\Downloads\PowerMonitor\publish\power_log.db"
                };

                string? bestSource = null;
                long bestSize = -1;

                foreach (var candidate in candidateDbs)
                {
                    try
                    {
                        if (File.Exists(candidate))
                        {
                            var fi = new FileInfo(candidate);
                            if (fi.Length > bestSize)
                            {
                                bestSize = fi.Length;
                                bestSource = candidate;
                            }
                        }
                    }
                    catch { }
                }

                if (bestSource != null)
                {
                    try
                    {
                        File.Copy(bestSource, DatabasePath, overwrite: false);
                        // También copiar WAL/SHM si existen
                        var wal = bestSource + "-wal";
                        var shm = bestSource + "-shm";
                        if (File.Exists(wal)) File.Copy(wal, DatabasePath + "-wal", overwrite: true);
                        if (File.Exists(shm)) File.Copy(shm, DatabasePath + "-shm", overwrite: true);
                    }
                    catch { }
                }
            }

            // 2. Migración de archivo de configuración (config.json)
            if (!File.Exists(ConfigPath))
            {
                var candidateConfigs = new[]
                {
                    Path.Combine(baseDir, "config.json"),
                    @"E:\Downloads\PowerMonitor\bin\AppPublish\config.json"
                };

                foreach (var candidate in candidateConfigs)
                {
                    if (File.Exists(candidate))
                    {
                        try
                        {
                            File.Copy(candidate, ConfigPath, overwrite: false);
                            break;
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
    }
}
