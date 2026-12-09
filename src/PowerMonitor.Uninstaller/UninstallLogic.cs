using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PowerMonitor.Uninstaller;

public static class UninstallLogic
{
    public static async Task<bool> PerformUninstallAsync(
        bool purgeData,
        bool killProcesses,
        string? originDir,
        Action<string>? progressCallback)
    {
        return await Task.Run(() =>
        {
            try
            {
                // 1. Cerrar procesos activos de PowerMonitor
                if (killProcesses)
                {
                    progressCallback?.Invoke("Cerrando procesos activos de PowerMonitor...");
                    KillProcessByName("PowerMonitor");
                    KillProcessByName("PowerMonitor.Headless");
                    System.Threading.Thread.Sleep(500);
                }

                // 2. Ejecutar desinstalación vía MSI si está registrado en Windows Installer
                progressCallback?.Invoke("Buscando registro en Windows Installer...");
                string? productCode = FindMsiProductCode();
                if (!string.IsNullOrEmpty(productCode))
                {
                    progressCallback?.Invoke($"Ejecutando desinstalación de Windows Installer ({productCode})...");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "msiexec.exe",
                        Arguments = $"/x {productCode} /qn /norestart",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(30000);
                }

                // 3. Limpiar archivos remanentes en el directorio de instalación
                string installFolder = originDir ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "PowerMonitor");

                if (Directory.Exists(installFolder) && IsSafeToDelete(installFolder))
                {
                    progressCallback?.Invoke("Limpiando archivos de instalación...");
                    try
                    {
                        foreach (var file in Directory.GetFiles(installFolder, "*", SearchOption.AllDirectories))
                        {
                            try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } catch { }
                        }
                        Directory.Delete(installFolder, recursive: true);
                    }
                    catch { }
                }

                // 4. Limpiar accesos directos y tareas de inicio programadas
                progressCallback?.Invoke("Eliminando accesos directos y tareas de inicio...");
                try
                {
                    using var p = Process.Start(new ProcessStartInfo
                    {
                        FileName = "schtasks.exe",
                        Arguments = "/delete /tn \"PowerMonitor\" /f",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                    p?.WaitForExit(2000);
                }
                catch { }

                try
                {
                    using var runKey = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                    runKey?.DeleteValue("PowerMonitor", false);
                }
                catch { }
                string commonStartMenu = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                    "PowerMonitor");
                if (Directory.Exists(commonStartMenu))
                {
                    try { Directory.Delete(commonStartMenu, true); } catch { }
                }

                string userStartMenu = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                    "PowerMonitor");
                if (Directory.Exists(userStartMenu))
                {
                    try { Directory.Delete(userStartMenu, true); } catch { }
                }

                // 5. Eliminar base de datos histórica y configuraciones si el usuario lo solicitó
                if (purgeData)
                {
                    progressCallback?.Invoke("Eliminando bases de datos, historial y configuraciones...");

                    // %AppData%\Chromatic Studios\PowerMonitor
                    string appDataPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "Chromatic Studios",
                        "PowerMonitor");
                    if (Directory.Exists(appDataPath))
                    {
                        try { Directory.Delete(appDataPath, true); } catch { }
                    }

                    // %LocalAppData%\PowerMonitor
                    string localAppDataPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "PowerMonitor");
                    if (Directory.Exists(localAppDataPath))
                    {
                        try { Directory.Delete(localAppDataPath, true); } catch { }
                    }

                    // C:\ProgramData\PowerMonitor
                    string programDataPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                        "PowerMonitor");
                    if (Directory.Exists(programDataPath))
                    {
                        try { Directory.Delete(programDataPath, true); } catch { }
                    }

                    // Registry entries
                    try
                    {
                        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Chromatic Studios\PowerMonitor", false);
                        Registry.LocalMachine.DeleteSubKeyTree(@"Software\Chromatic Studios\PowerMonitor", false);
                    }
                    catch { }
                }

                progressCallback?.Invoke("¡Desinstalación completada con éxito!");
                return true;
            }
            catch (Exception ex)
            {
                progressCallback?.Invoke($"Error durante la desinstalación: {ex.Message}");
                return false;
            }
        });
    }

    private static void KillProcessByName(string name)
    {
        try
        {
            var procs = Process.GetProcessesByName(name);
            foreach (var p in procs)
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(2000);
                }
                catch { }
            }
        }
        catch { }
    }

    private static string? FindMsiProductCode()
    {
        string[] registryRoots =
        [
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        ];

        foreach (var root in registryRoots)
        {
            using var key = Registry.LocalMachine.OpenSubKey(root);
            if (key == null) continue;

            foreach (var subKeyName in key.GetSubKeyNames())
            {
                using var subKey = key.OpenSubKey(subKeyName);
                if (subKey == null) continue;

                var displayName = subKey.GetValue("DisplayName") as string;
                if (!string.IsNullOrEmpty(displayName) &&
                    (displayName.Equals("PowerMonitor", StringComparison.OrdinalIgnoreCase) ||
                     displayName.Equals("PowerMonitor Headless", StringComparison.OrdinalIgnoreCase)))
                {
                    // Si el nombre de la subclave es un GUID, es el ProductCode
                    if (subKeyName.StartsWith("{") && subKeyName.EndsWith("}"))
                    {
                        return subKeyName;
                    }

                    // Sino buscar en UninstallString
                    var uninst = subKey.GetValue("UninstallString") as string;
                    if (!string.IsNullOrEmpty(uninst))
                    {
                        int idx = uninst.IndexOf('{');
                        int end = uninst.IndexOf('}');
                        if (idx >= 0 && end > idx)
                        {
                            return uninst.Substring(idx, end - idx + 1);
                        }
                    }
                }
            }
        }

        return null;
    }

    private static bool IsSafeToDelete(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd('\\', '/');
        string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\', '/');
        string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\', '/');

        // Solo permitir si termina en PowerMonitor o PowerMonitor Headless y está dentro de Program Files o carpetas de app
        return (full.EndsWith("PowerMonitor", StringComparison.OrdinalIgnoreCase) ||
                full.EndsWith("PowerMonitor Headless", StringComparison.OrdinalIgnoreCase)) &&
               (full.StartsWith(progFiles, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(progFilesX86, StringComparison.OrdinalIgnoreCase));
    }
}
