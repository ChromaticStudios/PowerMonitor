using Microsoft.Win32;
using System;
using System.IO;

namespace PowerMonitor.Helpers;

public static class SystemHelper
{
    private const string RUN_KEY = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string APP_NAME = "PowerMonitor";

    public static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RUN_KEY, true);
            if (key == null) return;

            if (enable)
                key.SetValue(APP_NAME, $"\"{Environment.ProcessPath}\" --minimized");
            else
                key.DeleteValue(APP_NAME, false);
        }
        catch { /* Silencioso si no hay permisos de registro */ }
    }
}