using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace PowerMonitor.Uninstaller;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string[] args = e.Args;
        string currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? Environment.ProcessPath ?? "";
        string currentDir = Path.GetDirectoryName(currentExe) ?? "";

        bool isWorker = args.Any(a => a.Equals("--worker", StringComparison.OrdinalIgnoreCase));
        bool isSilent = args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.OrdinalIgnoreCase));
        bool purgeData = args.Any(a => a.Equals("--purge-data", StringComparison.OrdinalIgnoreCase) || a.Equals("-p", StringComparison.OrdinalIgnoreCase));

        string? originDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--origin", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                originDir = args[i + 1].Trim('"');
            }
        }

        // Si se ejecuta directamente desde la carpeta de instalación, reubicarse en %TEMP% para no bloquear archivos
        if (!isWorker && (File.Exists(Path.Combine(currentDir, "PowerMonitor.exe")) ||
                          File.Exists(Path.Combine(currentDir, "PowerMonitor.Headless.exe")) ||
                          currentDir.Contains("Program Files", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                string tempFolder = Path.Combine(Path.GetTempPath(), "PowerMonitor-Uninstaller");
                Directory.CreateDirectory(tempFolder);
                string tempExe = Path.Combine(tempFolder, "Uninstall.exe");

                File.Copy(currentExe, tempExe, overwrite: true);

                // Copiar DLLs y configuraciones de runtime necesarias
                foreach (var file in Directory.GetFiles(currentDir, "*.dll"))
                {
                    try { File.Copy(file, Path.Combine(tempFolder, Path.GetFileName(file)), overwrite: true); } catch { }
                }
                foreach (var file in Directory.GetFiles(currentDir, "*.json"))
                {
                    try { File.Copy(file, Path.Combine(tempFolder, Path.GetFileName(file)), overwrite: true); } catch { }
                }

                // Relanzar desde %TEMP%
                string extraArgs = string.Join(" ", args.Where(a => !a.Equals("--worker", StringComparison.OrdinalIgnoreCase)));
                var psi = new ProcessStartInfo
                {
                    FileName = tempExe,
                    Arguments = $"--worker --origin \"{currentDir}\" {extraArgs}",
                    UseShellExecute = true
                };
                Process.Start(psi);
                Shutdown(0);
                return;
            }
            catch { }
        }

        if (isSilent)
        {
            bool success = await UninstallLogic.PerformUninstallAsync(
                purgeData,
                killProcesses: true,
                originDir: originDir ?? currentDir,
                progressCallback: msg => Console.WriteLine(msg));

            Shutdown(success ? 0 : 1);
            return;
        }

        var mainWindow = new MainWindow(originDir ?? currentDir);
        mainWindow.Show();
    }
}
