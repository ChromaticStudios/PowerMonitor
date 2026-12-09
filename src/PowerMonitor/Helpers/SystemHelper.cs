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
        // 1. Prioridad máxima: Si existe la instalación oficial en Program Files, usarla siempre
        string progFilesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "PowerMonitor",
            "PowerMonitor.exe");

        if (File.Exists(progFilesPath))
        {
            return progFilesPath;
        }

        // 2. Fallback al binario en ejecución si es válido (modo portable o desarrollo)
        string current = Environment.ProcessPath ?? "";
        if (!string.IsNullOrEmpty(current) && File.Exists(current) && !current.Contains("Uninstall", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return current;
    }

    public static void SetAutoStart(bool enable, bool startMinimized = false, int delaySeconds = 15)
    {
        string exePath = GetExecutablePath();
        if (string.IsNullOrEmpty(exePath)) return;
        string workDir = Path.GetDirectoryName(exePath) ?? "";

        // 1. Programador de Tareas de Windows con XML completo y privilegios elevados (/rl highest)
        // Permite ejecutar como Administrador sin UAC, funcionar en batería/solar, con WorkingDirectory correcto.
        try
        {
            if (enable)
            {
                // Un retraso mínimo de 5s al iniciar sesión garantiza que el subsistema gráfico D3D de Windows,
                // el explorador de tareas y los controladores de kernel (WinRing0/NVAPI) estén 100% listos.
                int effectiveDelay = Math.Clamp(Math.Max(delaySeconds, 5), 5, 300);
                string delayXml = $"<Delay>PT{effectiveDelay}S</Delay>";
                string args = startMinimized ? "--minimized" : "";

                string taskXml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Author>PowerMonitor</Author>
    <Description>Inicio automático de PowerMonitor con privilegios de administrador para acceso a sensores</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      {delayXml}
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{exePath}</Command>
      <Arguments>{args}</Arguments>
      <WorkingDirectory>{workDir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

                string tmpXml = Path.Combine(Path.GetTempPath(), "PowerMonitor_Task.xml");
                File.WriteAllText(tmpXml, taskXml, System.Text.Encoding.Unicode);

                var psi = new ProcessStartInfo("schtasks.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/create");
                psi.ArgumentList.Add("/tn");
                psi.ArgumentList.Add(TASK_NAME);
                psi.ArgumentList.Add("/xml");
                psi.ArgumentList.Add(tmpXml);
                psi.ArgumentList.Add("/f");

                using (var proc = Process.Start(psi))
                {
                    proc?.WaitForExit(4000);
                }

                try { File.Delete(tmpXml); } catch { }
            }
            else
            {
                var psi = new ProcessStartInfo("schtasks.exe")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                psi.ArgumentList.Add("/delete");
                psi.ArgumentList.Add("/tn");
                psi.ArgumentList.Add(TASK_NAME);
                psi.ArgumentList.Add("/f");

                using var proc = Process.Start(psi);
                proc?.WaitForExit(4000);
            }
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
