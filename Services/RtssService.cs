using System.IO;
using System.IO.MemoryMappedFiles;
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
    private const uint SIGNATURE = 0x53535452; // 'RTSS'
    private const string APP_ID = "PowerMonitor";

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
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

    public bool UpdateOsd(float totalWatts, float? cpuWatts, float? gpuWatts, float? cpuTempC, float? gpuTempC, bool showFps = true)
    {
        if (_disposed) return false;

        IntPtr hMap = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, MAP_NAME);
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
            if (sig != SIGNATURE) return false;

            uint ver = (uint)Marshal.ReadInt32(pBase, 4);
            if (ver < 0x00020000) return false;

            int appEntrySize = Marshal.ReadInt32(pBase, 8);  // dwAppEntrySize
            int appArrOffset = Marshal.ReadInt32(pBase, 12); // dwAppArrOffset
            int appArrSize   = Marshal.ReadInt32(pBase, 16); // dwAppArrSize

            int osdEntrySize = Marshal.ReadInt32(pBase, 20); // dwOSDEntrySize
            int osdArrOffset = Marshal.ReadInt32(pBase, 24); // dwOSDArrOffset
            int osdArrSize   = Marshal.ReadInt32(pBase, 28); // dwOSDArrSize

            if (osdEntrySize <= 0 || osdArrSize <= 0 || osdArrOffset <= 0) return false;

            // Detectar si hay un juego/app 3D corriendo para calcular FPS / Watt
            float detectedFps = 0f;
            string detectedGame = "";

            if (appEntrySize >= 296 && appArrOffset > 0 && appArrSize > 0)
            {
                for (int i = 0; i < appArrSize; i++)
                {
                    IntPtr appEntryPtr = IntPtr.Add(pBase, appArrOffset + (i * appEntrySize));
                    uint pid = (uint)Marshal.ReadInt32(appEntryPtr, 0);
                    if (pid == 0) continue;

                    string name = ReadAnsiString(IntPtr.Add(appEntryPtr, 4), 260);
                    int statFpsRaw = Marshal.ReadInt32(appEntryPtr, 292); // dwStatFramerate (* 10)
                    int frameTimeUs = Marshal.ReadInt32(appEntryPtr, 280); // dwFrameTime (microseconds)

                    float fps = 0f;
                    if (statFpsRaw > 0)
                    {
                        fps = statFpsRaw / 10.0f;
                    }
                    else if (frameTimeUs > 0)
                    {
                        fps = 1_000_000.0f / frameTimeUs;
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

            // Formatear texto con formato de color nativo de RTSS (<C=RRGGBB>)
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

            // Buscar slot propio o libre
            int targetIndex = -1;
            int emptyIndex = -1;

            for (int i = 0; i < osdArrSize; i++)
            {
                IntPtr entryPtr = IntPtr.Add(pBase, osdArrOffset + (i * osdEntrySize));
                string owner = ReadAnsiString(entryPtr, 256);

                if (owner == APP_ID)
                {
                    targetIndex = i;
                    break;
                }
                if (string.IsNullOrEmpty(owner) && emptyIndex == -1)
                {
                    emptyIndex = i;
                }
            }

            int useIndex = (targetIndex != -1) ? targetIndex : emptyIndex;
            if (useIndex == -1) return false;

            IntPtr slotPtr = IntPtr.Add(pBase, osdArrOffset + (useIndex * osdEntrySize));
            WriteAnsiString(slotPtr, 256, APP_ID);

            IntPtr textPtr = IntPtr.Add(slotPtr, 256);
            int maxTextLen = Math.Max(0, osdEntrySize - 256);
            WriteAnsiString(textPtr, maxTextLen, text);

            // Incrementar dwOSDFrame (offset 32) para avisar a RTSS que redibuje
            int frame = Marshal.ReadInt32(pBase, 32);
            Marshal.WriteInt32(pBase, 32, frame + 1);

            uint msg = RegisterWindowMessage("RTSSSharedMemory");
            if (msg != 0)
            {
                PostMessage(HWND_BROADCAST, msg, IntPtr.Zero, IntPtr.Zero);
            }

            _hasWrittenBefore = true;
            return true;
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

        IntPtr hMap = OpenFileMapping(FILE_MAP_ALL_ACCESS, false, MAP_NAME);
        if (hMap == IntPtr.Zero) return;

        IntPtr pBase = IntPtr.Zero;
        try
        {
            pBase = MapViewOfFile(hMap, FILE_MAP_ALL_ACCESS, 0, 0, UIntPtr.Zero);
            if (pBase == IntPtr.Zero) return;

            int osdEntrySize = Marshal.ReadInt32(pBase, 20);
            int osdArrOffset = Marshal.ReadInt32(pBase, 24);
            int osdArrSize   = Marshal.ReadInt32(pBase, 28);

            for (int i = 0; i < osdArrSize; i++)
            {
                IntPtr entryPtr = IntPtr.Add(pBase, osdArrOffset + (i * osdEntrySize));
                string owner = ReadAnsiString(entryPtr, 256);
                if (owner == APP_ID)
                {
                    IntPtr textPtr = IntPtr.Add(entryPtr, 256);
                    WriteAnsiString(textPtr, Math.Max(0, osdEntrySize - 256), "");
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
