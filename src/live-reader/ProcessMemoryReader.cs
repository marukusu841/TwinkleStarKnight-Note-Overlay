using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TskBattle.LiveReader;

internal readonly record struct MemoryRegion(long BaseAddress, long Size, uint State, uint Protect, uint Type);

/// <summary>
/// Strictly read-only Windows process memory reader.
/// Requests only PROCESS_VM_READ | PROCESS_QUERY_INFORMATION (no writes, no allocations, no thread suspension, no hooks).
/// </summary>
internal sealed class ProcessMemoryReader : IDisposable
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint MemPrivate = 0x20000;
    private const uint MemMapped = 0x40000;
    private const uint PageNoAccess = 0x01;
    private const uint PageGuard = 0x100;
    private const uint PageReadOnly = 0x02;
    private const uint PageReadWrite = 0x04;
    private const uint PageWriteCopy = 0x08;
    private const uint PageExecuteRead = 0x20;
    private const uint PageExecuteReadWrite = 0x40;
    private const uint PageExecuteWriteCopy = 0x80;

    private readonly Process process;
    private readonly SafeProcessHandle handle;

    public int ProcessId => process.Id;
    public bool HasExited
    {
        get
        {
            try { return process.HasExited; }
            catch { return true; }
        }
    }

    private ProcessMemoryReader(Process process, SafeProcessHandle handle)
    {
        this.process = process;
        this.handle = handle;
    }

    public static ProcessMemoryReader OpenReadOnly(Process target)
    {
        if (!Environment.Is64BitProcess)
        {
            throw new InvalidOperationException("A 64-bit process environment is required.");
        }

        var handle = Native.OpenProcess(ProcessVmRead | ProcessQueryInformation, false, target.Id);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error, "Failed to open game process in read-only mode.");
        }

        try
        {
            if (!Native.IsWow64Process2(handle, out ushort machine, out ushort native) || machine != 0 || native != 0x8664)
            {
                throw new InvalidOperationException("Only x64 game processes on x64 Windows are supported.");
            }

            return new ProcessMemoryReader(target, handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public static bool IsValidUserPointer(long address) =>
        address >= 0x10000 && address < 0x00007FFFFFFFFFFFL;

    public bool TryReadBytes(long address, Span<byte> destination)
    {
        if (!IsValidUserPointer(address) || destination.IsEmpty || handle.IsClosed)
        {
            return false;
        }

        ref byte ptr = ref MemoryMarshal.GetReference(destination);
        return Native.ReadProcessMemory(handle, (nint)address, ref ptr, (nuint)destination.Length, out nuint read)
            && read == (nuint)destination.Length;
    }

    public bool TryRead<T>(long address, out T value) where T : unmanaged
    {
        value = default;
        if (!IsValidUserPointer(address) || handle.IsClosed)
        {
            return false;
        }

        Span<byte> bytes = stackalloc byte[Unsafe.SizeOf<T>()];
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = MemoryMarshal.Read<T>(bytes);
        return true;
    }

    public bool TryReadPointer(long address, out long pointer) => TryRead(address, out pointer);

    public bool TryReadInt32(long address, out int value) => TryRead(address, out value);

    public bool TryReadInt64(long address, out long value) => TryRead(address, out value);

    public bool TryReadSingle(long address, out float value) => TryRead(address, out value);

    public bool TryReadByte(long address, out byte value) => TryRead(address, out value);

    public bool TryReadAsciiZ(long address, int maxBytes, out string value)
    {
        value = string.Empty;
        if (!IsValidUserPointer(address) || maxBytes <= 0)
        {
            return false;
        }

        byte[] buffer = maxBytes <= 256 ? new byte[maxBytes] : new byte[256];
        int toRead = Math.Min(maxBytes, buffer.Length);
        if (!TryReadPartial(address, buffer.AsSpan(0, toRead), out int read) || read <= 0)
        {
            return false;
        }

        int zero = Array.IndexOf(buffer, (byte)0, 0, read);
        if (zero < 0)
        {
            return false;
        }

        value = Encoding.ASCII.GetString(buffer, 0, zero);
        return true;
    }

    public string ReadIl2CppString(long stringObjectPtr, int maxChars = 64)
    {
        if (!IsValidUserPointer(stringObjectPtr))
        {
            return string.Empty;
        }

        // IL2CPP System.String: +0x10 int32 length, +0x14 UTF-16LE chars
        if (!TryReadInt32(stringObjectPtr + 0x10, out int length) || length <= 0 || length > 512)
        {
            return string.Empty;
        }

        int chars = Math.Min(length, maxChars);
        byte[] bytes = new byte[chars * 2];
        if (!TryReadBytes(stringObjectPtr + 0x14, bytes))
        {
            return string.Empty;
        }

        return Encoding.Unicode.GetString(bytes);
    }

    public bool TryReadPartial(long address, Span<byte> destination, out int bytesRead)
    {
        bytesRead = 0;
        if (!IsValidUserPointer(address) || destination.IsEmpty || handle.IsClosed)
        {
            return false;
        }

        ref byte ptr = ref MemoryMarshal.GetReference(destination);
        bool ok = Native.ReadProcessMemory(handle, (nint)address, ref ptr, (nuint)destination.Length, out nuint read);
        bytesRead = (int)read;
        return ok || bytesRead > 0;
    }

    public List<MemoryRegion> EnumerateReadableRegions(bool privateReadWriteOnly)
    {
        var regions = new List<MemoryRegion>(512);
        long cursor = 0x10000;
        const long maxAddress = 0x00007FFFFFFFFFFFL;
        nuint mbiSize = (nuint)Marshal.SizeOf<MemoryBasicInformation>();

        while (cursor < maxAddress)
        {
            if (Native.VirtualQueryEx(handle, (nint)cursor, out var info, mbiSize) == 0)
            {
                break;
            }

            long baseAddr = info.BaseAddress.ToInt64();
            long size = (long)info.RegionSize;
            if (size <= 0)
            {
                break;
            }

            bool readable = info.State == MemCommit
                && (info.Protect & (PageGuard | PageNoAccess)) == 0
                && IsReadableProtect(info.Protect);

            if (readable)
            {
                if (!privateReadWriteOnly)
                {
                    if (info.Type is MemPrivate or MemMapped)
                    {
                        regions.Add(new MemoryRegion(baseAddr, size, info.State, info.Protect, info.Type));
                    }
                }
                else if (info.Type == MemPrivate && (info.Protect & 0xFF) == PageReadWrite)
                {
                    regions.Add(new MemoryRegion(baseAddr, size, info.State, info.Protect, info.Type));
                }
            }

            long next = baseAddr + size;
            if (next <= cursor)
            {
                break;
            }

            cursor = next;
        }

        return regions;
    }

    public nint FindGameWindowHandle()
    {
        try
        {
            process.Refresh();
            nint main = process.MainWindowHandle;
            if (main != 0 && Native.IsWindowVisible(main))
            {
                return main;
            }
        }
        catch
        {
            // Fall back to EnumWindows below.
        }

        nint best = 0;
        long bestArea = 0;
        int pid = process.Id;
        Native.EnumWindows((hwnd, _) =>
        {
            if (!Native.IsWindowVisible(hwnd))
            {
                return true;
            }

            Native.GetWindowThreadProcessId(hwnd, out int windowPid);
            if (windowPid != pid)
            {
                return true;
            }

            if (Native.GetClientRect(hwnd, out var rect))
            {
                long area = (long)(rect.Right - rect.Left) * (rect.Bottom - rect.Top);
                if (area > bestArea)
                {
                    bestArea = area;
                    best = hwnd;
                }
            }

            return true;
        }, 0);

        return best;
    }

    public static bool TryGetClientRectOnScreen(nint hwnd, out int left, out int top, out int width, out int height, out bool minimized)
    {
        left = top = width = height = 0;
        minimized = false;
        if (hwnd == 0 || !Native.IsWindowVisible(hwnd))
        {
            return false;
        }

        if (Native.IsIconic(hwnd))
        {
            minimized = true;
            return false;
        }

        if (!Native.GetClientRect(hwnd, out var rect))
        {
            return false;
        }

        width = rect.Right - rect.Left;
        height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        var origin = new PointStruct { X = 0, Y = 0 };
        if (!Native.ClientToScreen(hwnd, ref origin))
        {
            return false;
        }

        left = origin.X;
        top = origin.Y;
        return true;
    }

    public static bool IsWindowForeground(nint hwnd) => hwnd != 0 && Native.GetForegroundWindow() == hwnd;

    private static bool IsReadableProtect(uint protect)
    {
        uint baseProtect = protect & 0xFF;
        return baseProtect is PageReadOnly or PageReadWrite or PageWriteCopy
            or PageExecuteRead or PageExecuteReadWrite or PageExecuteWriteCopy;
    }

    public void Dispose()
    {
        handle.Dispose();
        process.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X, Y;
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    private static class Native
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool IsWow64Process2(SafeProcessHandle process, out ushort processMachine, out ushort nativeMachine);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(SafeProcessHandle process, nint baseAddress, ref byte buffer, nuint size, out nuint bytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern nuint VirtualQueryEx(SafeProcessHandle process, nint address, out MemoryBasicInformation buffer, nuint length);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(nint hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(nint hwnd);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(nint hwnd, out RectStruct rect);

        [DllImport("user32.dll")]
        public static extern bool ClientToScreen(nint hwnd, ref PointStruct point);

        [DllImport("user32.dll")]
        public static extern nint GetForegroundWindow();
    }
}
