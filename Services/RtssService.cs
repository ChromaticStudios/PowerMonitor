using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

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

    public bool UpdateOsd(float totalWatts, float? cpuWatts, float? gpuWatts, float? cpuTempC, float? gpuTempC, bool showFps = true)
    {
        if (_disposed) return false;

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

            // 2. Formatear texto con formato de color nativo de RTSS (<C=RRGGBB>)
            string cpuStr = cpuWatts.HasValue ? $"{cpuWatts.Value:F1}W" : "N/D";
            string gpuStr = gpuWatts.HasValue ? $"{gpuWatts.Value:F1}W" : "N/D";
            
            string text;
            if (CurrentGamingMetrics.IsActive && showFps)
            {
                text = $"<C=00E5FF>PWR:<C> <C=FFFF00>{totalWatts:F1} W<C>  [CPU: {cpuStr} | GPU: {gpuStr}] | <C=00FF7F>{CurrentGamingMetrics.Fps:F0} FPS<C> (<C=FFD700>{CurrentGamingMetrics.FpsPerWatt:F2} Frames/W<C>)";
            }
            else
            {
                text = $"<C=00E5FF>PWR:<C> <C=FFFF00>{totalWatts:F1} W<C>  [CPU: {cpuStr} | GPU: {gpuStr}]";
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
                        // Escribir en szOSD regular (máximo 255 caracteres)
                        WriteAnsiString(szOSDPtr, 256, text);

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
