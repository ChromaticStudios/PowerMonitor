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
        // 1. Usar siempre el binario en ejecución si es válido (evita apuntar a rutas viejas o desactualizadas)
        string current = Environment.ProcessPath ?? "";
        if (!string.IsNullOrEmpty(current) && File.Exists(current) && !current.Contains("Uninstall", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        // 2. Fallback a Program Files si existe una instalación del sistema
        string progFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerMonitor",
            "PowerMonitor.exe");

        if (File.Exists(progFilesPath))
        {
            return progFilesPath;
        }

        return current;
    }

    public static void SetAutoStart(bool enable, bool startMinimized = false, int delaySeconds = 15)
    {
        string exePath = GetExecutablePath();
        if (string.IsNullOrEmpty(exePath)) return;

        int clampedDelay = Math.Clamp(delaySeconds, 0, 300);
        string delayStr = $"0000:{clampedDelay:D2}";
        string trArg = startMinimized ? $"'{exePath}' --minimized" : $"'{exePath}'";

        // 1. Programador de Tareas de Windows con privilegios elevados (/rl highest)
        // Permite que PowerMonitor inicie automáticamente con Windows como Administrador
        // para acceder a sensores a nivel de kernel (WinRing0) sin saltar el cartel de UAC.
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (enable)
            {
                psi.ArgumentList.Add("/create");
                psi.ArgumentList.Add("/tn");
                psi.ArgumentList.Add(TASK_NAME);
                psi.ArgumentList.Add("/tr");
                psi.ArgumentList.Add(trArg);
                psi.ArgumentList.Add("/sc");
                psi.ArgumentList.Add("onlogon");
                if (clampedDelay > 0)
                {
                    psi.ArgumentList.Add("/delay");
                    psi.ArgumentList.Add(delayStr);
                }
                psi.ArgumentList.Add("/rl");
                psi.ArgumentList.Add("highest");
                psi.ArgumentList.Add("/f");
            }
            else
            {
                psi.ArgumentList.Add("/delete");
                psi.ArgumentList.Add("/tn");
                psi.ArgumentList.Add(TASK_NAME);
                psi.ArgumentList.Add("/f");
            }

            using var proc = Process.Start(psi);
            proc?.WaitForExit(4000);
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
                    key.SetValue(APP_NAME, startMinimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"");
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
        // Verificar en Registro HKCU
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY, false);
            if (key?.GetValue(APP_NAME) != null) return true;
        }
        catch { }

        // Verificar en Programador de Tareas
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            psi.ArgumentList.Add("/query");
            psi.ArgumentList.Add("/tn");
            psi.ArgumentList.Add(TASK_NAME);

            using var proc = Process.Start(psi);
            proc?.WaitForExit(2000);
            if (proc?.ExitCode == 0) return true;
        }
        catch { }

        return false;
    }
}
