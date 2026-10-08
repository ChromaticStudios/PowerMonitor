using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using PowerMonitor.Config;

namespace PowerMonitor.Services;

public readonly record struct GamingMetrics(
    bool IsActive,
    string GameName,
    float Fps,
    float FpsPerWatt,
    float JoulesPerFrame,
    float FpsPerKilowatt
);

/// <summary>
/// Servicio de integración directa con el OSD (On-Screen Display) de RivaTuner Statistics Server (RTSS / MSI Afterburner).
/// Escribe la telemetría de consumo en la memoria compartida "RTSSSharedMemoryV2" para mostrar los Watts en pantalla completa dentro de juegos.
/// Si RTSS no está abierto, opera con 0% de sobrecarga y sin excepciones.
/// </summary>
public sealed class RtssService : IDisposable
{
    private const string MAP_NAME = "RTSSSharedMemoryV2";
    private const uint SIGNATURE = 0x52545353; // 'RTSS' (1381258067 en MSVC multichar literal)
    private const string APP_ID = "PowerMonitor";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr OpenFileMapping(uint dwDesiredAccess, bool bInheritHandle, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private const uint FILE_MAP_ALL_ACCESS = 0x000F001F;
    private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);

    private bool _disposed;
    private bool _hasWrittenBefore;

    public GamingMetrics CurrentGamingMetrics { get; private set; }

    private static IntPtr OpenRtssMap()
    {
        IntPtr hMap = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, MAP_NAME);
        if (hMap == IntPtr.Zero) hMap = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, @"Global\" + MAP_NAME);
        if (hMap == IntPtr.Zero) hMap = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, @"Local\" + MAP_NAME);
        return hMap;
    }

    public static string StripRtssTags(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return Regex.Replace(text, @"<[^>]+>", "");
    }

    public static string FormatCustomString(
        string template,
        float totalWatts,
        float? cpuWatts,
        float? gpuWatts,
        float? cpuTempC,
        float? gpuTempC,
        float? basalWatts,
        GamingMetrics metrics)
    {
        if (string.IsNullOrWhiteSpace(template)) return "";

        string t = template.Replace(@"\n", "\n");

        float cpuW = cpuWatts ?? 0f;
        float gpuW = gpuWatts ?? 0f;
        float cpuT = cpuTempC ?? 0f;
        float gpuT = gpuTempC ?? 0f;
        float basalW = basalWatts ?? 0f;

        return t
            .Replace("{watts:F1}", totalWatts.ToString("F1"))
            .Replace("{watts}", totalWatts.ToString("F1"))
            .Replace("{cpu:F1}", cpuW.ToString("F1"))
            .Replace("{cpu}", cpuW.ToString("F1"))
            .Replace("{cpu_w}", cpuW.ToString("F1"))
            .Replace("{cputemp:F0}", cpuT.ToString("F0"))
            .Replace("{cputemp}", cpuT.ToString("F0"))
            .Replace("{cpu_temp}", cpuT.ToString("F0"))
            .Replace("{gpu:F1}", gpuW.ToString("F1"))
            .Replace("{gpu}", gpuW.ToString("F1"))
            .Replace("{gpu_w}", gpuW.ToString("F1"))
            .Replace("{gputemp:F0}", gpuT.ToString("F0"))
            .Replace("{gputemp}", gpuT.ToString("F0"))
            .Replace("{gpu_temp}", gpuT.ToString("F0"))
            .Replace("{basal:F1}", basalW.ToString("F1"))
            .Replace("{basal}", basalW.ToString("F1"))
            .Replace("{basal_w}", basalW.ToString("F1"))
            .Replace("{fps:F0}", metrics.Fps.ToString("F0"))
            .Replace("{fps}", metrics.Fps.ToString("F0"))
            .Replace("{efficiency:F2}", metrics.FpsPerWatt.ToString("F2"))
            .Replace("{efficiency}", metrics.FpsPerWatt.ToString("F2"))
            .Replace("{fps_w}", metrics.FpsPerWatt.ToString("F2"))
            .Replace("{fps_watt}", metrics.FpsPerWatt.ToString("F2"))
            .Replace("{joules:F3}", metrics.JoulesPerFrame.ToString("F3"))
            .Replace("{joules}", metrics.JoulesPerFrame.ToString("F3"))
            .Replace("{game}", metrics.GameName ?? "");
    }

    public static string BuildOsdText(
        float totalWatts,
        float? cpuWatts,
        float? gpuWatts,
        float? cpuTempC,
        float? gpuTempC,
        float? basalWatts,
        GamingMetrics metrics,
        MonitorConfig? config = null)
    {
        config ??= new MonitorConfig();

        if (config.RtssCustomFormatEnabled && !string.IsNullOrWhiteSpace(config.RtssCustomFormat))
        {
            return FormatCustomString(config.RtssCustomFormat, totalWatts, cpuWatts, gpuWatts, cpuTempC, gpuTempC, basalWatts, metrics);
        }

        if (config.RtssVerticalLayout)
        {
            var lines = new List<string>();

            // 1. Total Watts
            if (config.RtssShowTotalWatts)
            {
                lines.Add($"<C=00E5FF>PWR :<C> <C=FFFF00>{totalWatts:F1} W<C>");
            }

            // 2. GPU
            if (config.RtssShowGpu)
            {
                string gpuW = gpuWatts.HasValue ? $"{gpuWatts.Value:F1} W" : "N/D";
                if (config.RtssShowTemperatures && gpuTempC.HasValue && gpuTempC.Value > 0)
                {
                    lines.Add($"<C=00E5FF>GPU :<C> <C=FF8000>{gpuTempC.Value:F0}°C<C>  <C=FFFF00>{gpuW}<C>");
                }
                else
                {
                    lines.Add($"<C=00E5FF>GPU :<C> <C=FFFF00>{gpuW}<C>");
                }
            }

            // 3. CPU
            if (config.RtssShowCpu)
            {
                string cpuW = cpuWatts.HasValue ? $"{cpuWatts.Value:F1} W" : "N/D";
                if (config.RtssShowTemperatures && cpuTempC.HasValue && cpuTempC.Value > 0)
                {
                    lines.Add($"<C=00E5FF>CPU :<C> <C=FF8000>{cpuTempC.Value:F0}°C<C>  <C=FFFF00>{cpuW}<C>");
                }
                else
                {
                    lines.Add($"<C=00E5FF>CPU :<C> <C=FFFF00>{cpuW}<C>");
                }
            }

            // 4. Basal
            if (config.RtssShowBasal && basalWatts.HasValue && basalWatts.Value > 0)
            {
                lines.Add($"<C=00E5FF>BAS :<C> <C=FFFF00>{basalWatts.Value:F1} W<C>");
            }

            // 5. FPS & Eficiencia
            if (config.ShowFpsInOsd && metrics.IsActive)
            {
                lines.Add($"<C=00E5FF>FPS :<C> <C=00FF7F>{metrics.Fps:F0} FPS<C>  <C=808080>(<C><C=FFD700>{metrics.FpsPerWatt:F2} F/W<C><C=808080>)<C>");
            }

            if (lines.Count == 0)
            {
                lines.Add($"<C=00E5FF>PWR :<C> <C=FFFF00>{totalWatts:F1} W<C>");
            }

            return string.Join("\n", lines);
        }
        else
        {
            // Horizontal layout
            var parts = new List<string>();

            if (config.RtssShowTotalWatts)
            {
                parts.Add($"<C=00E5FF>PWR:<C> <C=FFFF00>{totalWatts:F1} W<C>");
            }

            if (config.RtssShowGpu)
            {
                string gpuW = gpuWatts.HasValue ? $"{gpuWatts.Value:F1}W" : "N/D";
                if (config.RtssShowTemperatures && gpuTempC.HasValue && gpuTempC.Value > 0)
                    parts.Add($"GPU: <C=FF8000>{gpuTempC.Value:F0}°C<C> <C=FFFF00>{gpuW}<C>");
                else
                    parts.Add($"GPU: <C=FFFF00>{gpuW}<C>");
            }

            if (config.RtssShowCpu)
            {
                string cpuW = cpuWatts.HasValue ? $"{cpuWatts.Value:F1}W" : "N/D";
                if (config.RtssShowTemperatures && cpuTempC.HasValue && cpuTempC.Value > 0)
                    parts.Add($"CPU: <C=FF8000>{cpuTempC.Value:F0}°C<C> <C=FFFF00>{cpuW}<C>");
                else
                    parts.Add($"CPU: <C=FFFF00>{cpuW}<C>");
            }

            if (config.RtssShowBasal && basalWatts.HasValue && basalWatts.Value > 0)
            {
                parts.Add($"BAS: <C=FFFF00>{basalWatts.Value:F1}W<C>");
            }

            if (config.ShowFpsInOsd && metrics.IsActive)
            {
                parts.Add($"<C=00FF7F>{metrics.Fps:F0} FPS<C> (<C=FFD700>{metrics.FpsPerWatt:F2} F/W<C>)");
            }

            if (parts.Count == 0)
            {
                parts.Add($"<C=00E5FF>PWR:<C> <C=FFFF00>{totalWatts:F1} W<C>");
            }

            return string.Join(" | ", parts);
        }
    }

    public bool UpdateOsd(float totalWatts, float? cpuWatts, float? gpuWatts, float? cpuTempC, float? gpuTempC, bool showFps = true)
    {
        var cfg = new MonitorConfig
        {
            RtssOsdEnabled = true,
            ShowFpsInOsd = showFps,
            RtssVerticalLayout = true,
            RtssShowTotalWatts = true,
            RtssShowGpu = true,
            RtssShowCpu = true,
            RtssShowTemperatures = true
        };
        return UpdateOsd(totalWatts, cpuWatts, gpuWatts, cpuTempC, gpuTempC, null, cfg);
    }

    public bool UpdateOsd(
        float totalWatts,
        float? cpuWatts,
        float? gpuWatts,
        float? cpuTempC,
        float? gpuTempC,
        float? basalWatts = null,
        MonitorConfig? config = null)
    {
        if (_disposed) return false;
        config ??= new MonitorConfig();

        IntPtr hMap = OpenRtssMap();
        if (hMap == IntPtr.Zero)
        {
            _hasWrittenBefore = false;
            CurrentGamingMetrics = default;
            return false;
        }

        IntPtr pBase = IntPtr.Zero;
        try
        {
            pBase = MapViewOfFile(hMap, FILE_MAP_ALL_ACCESS, 0, 0, UIntPtr.Zero);
            if (pBase == IntPtr.Zero) return false;

            uint sig = (uint)Marshal.ReadInt32(pBase, 0);
            if (sig != SIGNATURE && sig != 0x53535452) return false;

            uint ver = (uint)Marshal.ReadInt32(pBase, 4);
            if (ver < 0x00020000) return false;

            int appEntrySize = Marshal.ReadInt32(pBase, 8);  // dwAppEntrySize
            int appArrOffset = Marshal.ReadInt32(pBase, 12); // dwAppArrOffset
            int appArrSize   = Marshal.ReadInt32(pBase, 16); // dwAppArrSize

            int osdEntrySize = Marshal.ReadInt32(pBase, 20); // dwOSDEntrySize
            int osdArrOffset = Marshal.ReadInt32(pBase, 24); // dwOSDArrOffset
            int osdArrSize   = Marshal.ReadInt32(pBase, 28); // dwOSDArrSize

            if (osdEntrySize <= 0 || osdArrSize <= 0 || osdArrOffset <= 0) return false;

            // 1. Detectar si hay un juego/app 3D corriendo para calcular FPS / Watt
            float detectedFps = 0f;
            string detectedGame = "";

            if (appEntrySize >= 316 && appArrOffset > 0 && appArrSize > 0)
            {
                for (int i = 0; i < appArrSize; i++)
                {
                    IntPtr appEntryPtr = IntPtr.Add(pBase, appArrOffset + (i * appEntrySize));
                    uint pid = (uint)Marshal.ReadInt32(appEntryPtr, 0);
                    if (pid == 0) continue;

                    string name = ReadAnsiString(IntPtr.Add(appEntryPtr, 4), 260);

                    // Offset 308: dwStatFramerateAvg (* 10)
                    int statFpsAvgRaw = Marshal.ReadInt32(appEntryPtr, 308);
                    // Offset 280: dwFrameTime (microsegundos)
                    int frameTimeUs = Marshal.ReadInt32(appEntryPtr, 280);
                    // Offsets 268 y 272: dwTime0 y dwTime1, 276: dwFrames
                    int time0 = Marshal.ReadInt32(appEntryPtr, 268);
                    int time1 = Marshal.ReadInt32(appEntryPtr, 272);
                    int frames = Marshal.ReadInt32(appEntryPtr, 276);

                    float fps = 0f;
                    if (statFpsAvgRaw > 0)
                    {
                        fps = statFpsAvgRaw / 10.0f;
                    }
                    else if (frameTimeUs > 0)
                    {
                        fps = 1_000_000.0f / frameTimeUs;
                    }
                    else if (time1 > time0 && frames > 0)
                    {
                        fps = 1000.0f * frames / (time1 - time0);
                    }

                    if (fps > 0)
                    {
                        detectedFps = fps;
                        detectedGame = Path.GetFileName(name);
                        break;
                    }
                }
            }

            if (detectedFps > 0)
            {
                float fpsPerWatt = totalWatts > 0 ? (detectedFps / totalWatts) : 0f;
                float joulesPerFrame = detectedFps > 0 ? (totalWatts / detectedFps) : 0f;
                float fpsPerKw = fpsPerWatt * 1000f;
                CurrentGamingMetrics = new GamingMetrics(true, detectedGame, detectedFps, fpsPerWatt, joulesPerFrame, fpsPerKw);
            }
            else
            {
                CurrentGamingMetrics = default;
            }

            // 2. Formatear texto según configuración
            string text = BuildOsdText(totalWatts, cpuWatts, gpuWatts, cpuTempC, gpuTempC, basalWatts, CurrentGamingMetrics, config);

            // Para szOSD regular (256 bytes): si se excede la longitud, usar texto plano sin tags
            string textForLegacy = text;
            if (Encoding.Default.GetByteCount(textForLegacy) >= 255)
            {
                textForLegacy = StripRtssTags(text);
                if (Encoding.Default.GetByteCount(textForLegacy) >= 255)
                {
                    textForLegacy = textForLegacy.Substring(0, Math.Min(textForLegacy.Length, 250));
                }
            }

            // 3. Escribir en memoria compartida siguiendo la especificación del SDK de RTSS:
            // Cada entrada RTSS_SHARED_MEMORY_OSD_ENTRY contiene:
            //   offset 0   : char szOSD[256];
            //   offset 256 : char szOSDOwner[256];
            //   offset 512 : char szOSDEx[4096];
            // Paso 0: buscar slot previamente reservado por APP_ID
            // Paso 1: si no existe, buscar primer slot libre (szOSDOwner vacío) y asignarlo a APP_ID
            // NOTA: Se inicia en entry = 1 porque el slot 0 está reservado para MSI Afterburner / cliente primario.
            bool written = false;
            for (int pass = 0; pass < 2 && !written; pass++)
            {
                for (int entry = 1; entry < osdArrSize; entry++)
                {
                    IntPtr entryPtr = IntPtr.Add(pBase, osdArrOffset + (entry * osdEntrySize));
                    IntPtr szOSDPtr = entryPtr;
                    IntPtr szOSDOwnerPtr = IntPtr.Add(entryPtr, 256);
                    IntPtr szOSDExPtr = IntPtr.Add(entryPtr, 512);

                    string owner = ReadAnsiString(szOSDOwnerPtr, 256);

                    if (pass == 1 && string.IsNullOrEmpty(owner))
                    {
                        WriteAnsiString(szOSDOwnerPtr, 256, APP_ID);
                        owner = APP_ID;
                    }

                    if (owner == APP_ID)
                    {
                        // Escribir en szOSD regular
                        WriteAnsiString(szOSDPtr, 256, textForLegacy);

                        if (ver >= 0x00020007)
                        {
                            // En versiones >= 2.14 existe soporte para lockeo dwBusy (offset 36 en pBase)
                            if (ver >= 0x0002000e)
                            {
                                int busy = Marshal.ReadInt32(pBase, 36);
                                if ((busy & 1) == 0)
                                {
                                    Marshal.WriteInt32(pBase, 36, busy | 1);
                                    WriteAnsiString(szOSDExPtr, Math.Min(osdEntrySize - 512, 4096), text);
                                    Marshal.WriteInt32(pBase, 36, 0);
                                }
                            }
                            else
                            {
                                WriteAnsiString(szOSDExPtr, Math.Min(osdEntrySize - 512, 4096), text);
                            }
                        }

                        // Incrementar dwOSDFrame (offset 32) para avisar a RTSS que redibuje
                        int frame = Marshal.ReadInt32(pBase, 32);
                        Marshal.WriteInt32(pBase, 32, frame + 1);

                        // Broadcast RTSSSharedMemory
                        uint msg = RegisterWindowMessage("RTSSSharedMemory");
                        if (msg != 0)
                        {
                            PostMessage(HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
                        }

                        written = true;
                        _hasWrittenBefore = true;
                        break;
                    }
                }
            }

            return written;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (pBase != IntPtr.Zero) UnmapViewOfFile(pBase);
            if (hMap != IntPtr.Zero) CloseHandle(hMap);
        }
    }

    public void ClearOsd()
    {
        if (!_hasWrittenBefore) return;

        IntPtr hMap = OpenRtssMap();
        if (hMap == IntPtr.Zero) return;

        IntPtr pBase = IntPtr.Zero;
        try
        {
            pBase = MapViewOfFile(hMap, FILE_MAP_ALL_ACCESS, 0, 0, UIntPtr.Zero);
            if (pBase == IntPtr.Zero) return;

            int osdEntrySize = Marshal.ReadInt32(pBase, 20);
            int osdArrOffset = Marshal.ReadInt32(pBase, 24);
            int osdArrSize   = Marshal.ReadInt32(pBase, 28);

            for (int entry = 1; entry < osdArrSize; entry++)
            {
                IntPtr entryPtr = IntPtr.Add(pBase, osdArrOffset + (entry * osdEntrySize));
                IntPtr szOSDOwnerPtr = IntPtr.Add(entryPtr, 256);
                string owner = ReadAnsiString(szOSDOwnerPtr, 256);

                if (owner == APP_ID)
                {
                    ZeroMemory(entryPtr, Math.Min(osdEntrySize, 512 + 4096));
                    int frame = Marshal.ReadInt32(pBase, 32);
                    Marshal.WriteInt32(pBase, 32, frame + 1);
                    break;
                }
            }

            uint msg = RegisterWindowMessage("RTSSSharedMemory");
            if (msg != 0) PostMessage(HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
        finally
        {
            if (pBase != IntPtr.Zero) UnmapViewOfFile(pBase);
            if (hMap != IntPtr.Zero) CloseHandle(hMap);
            _hasWrittenBefore = false;
        }
    }

    private static void ZeroMemory(IntPtr ptr, int length)
    {
        byte[] zeros = new byte[Math.Min(length, 4096)];
        int remaining = length;
        IntPtr current = ptr;
        while (remaining > 0)
        {
            int toWrite = Math.Min(remaining, zeros.Length);
            Marshal.Copy(zeros, 0, current, toWrite);
            current = IntPtr.Add(current, toWrite);
            remaining -= toWrite;
        }
    }

    private static string ReadAnsiString(IntPtr ptr, int maxLen)
    {
        byte[] buffer = new byte[maxLen];
        Marshal.Copy(ptr, buffer, 0, maxLen);
        int nullIdx = Array.IndexOf(buffer, (byte)0);
        if (nullIdx == 0) return "";
        if (nullIdx == -1) nullIdx = maxLen;
        return Encoding.Default.GetString(buffer, 0, nullIdx);
    }

    private static void WriteAnsiString(IntPtr ptr, int maxLen, string text)
    {
        byte[] bytes = Encoding.Default.GetBytes(text);
        int writeLen = Math.Min(bytes.Length, maxLen - 1);
        Marshal.Copy(bytes, 0, ptr, writeLen);
        Marshal.WriteByte(ptr, writeLen, 0); // null terminator
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { ClearOsd(); } catch { }
    }
}
