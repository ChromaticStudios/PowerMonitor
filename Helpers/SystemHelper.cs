using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace PowerMonitor.Helpers;

public static class SystemHelper
{
    private const string RUN_KEY = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string APP_NAME = "PowerMonitor";
    private const string TASK_NAME = "PowerMonitor";

    public static string GetExecutablePath()
    {
        string progFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerMonitor",
            "PowerMonitor.exe");

        if (File.Exists(progFilesPath))
        {
            return progFilesPath;
        }

        string current = Environment.ProcessPath ?? "";
        if (!string.IsNullOrEmpty(current) && File.Exists(current) && !current.Contains("Uninstall", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return progFilesPath;
    }

    public static void SetAutoStart(bool enable)
    {
        string exePath = GetExecutablePath();

        // 1. Programador de Tareas de Windows con privilegios elevados (/rl highest)
        // Permite que PowerMonitor inicie automáticamente con Windows como Administrador
        // para acceder a sensores a nivel de kernel (WinRing0) sin saltar el cartel de UAC.
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = enable
                    ? $"/create /tn \"{TASK_NAME}\" /tr \"\\\"{exePath}\\\" --minimized\" /sc onlogon /rl highest /f"
                    : $"/delete /tn \"{TASK_NAME}\" /f",
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(3000);
        }
        catch { }

        // 2. Registro de Windows (HKCU\\...\\Run) para redundancia y compatibilidad con Administrador de Tareas
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY, true);
            if (key != null)
            {
                if (enable)
                {
                    key.SetValue(APP_NAME, $"\"{exePath}\" --minimized");
                }
                else
                {
                    key.DeleteValue(APP_NAME, false);
                }
            }
        }
        catch { }
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY, false);
            if (key?.GetValue(APP_NAME) != null) return true;
        }
        catch { }

        return false;
    }
}
