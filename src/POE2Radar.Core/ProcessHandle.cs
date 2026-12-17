using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using POE2Radar.Core.Game;
using POE2Radar.Core.Native;

namespace POE2Radar.Core;

/// <summary>
/// Owns the OS-level handle returned by OpenProcess plus the resolved main-module base + size.
/// Lives for the duration of one attach session; release via Dispose.
///
/// <para>On the ACE-protected Chinese client, OpenProcess(PROCESS_VM_READ) is denied. When a
/// MiniDrv service is loaded (device <c>\\.\MiniDrv</c>) this class falls back to reading through
/// the signed kernel helper. The query handle remains a normal PROCESS_QUERY_LIMITED_INFORMATION
/// handle so VirtualQueryEx still works for VAD enumeration.</para>
/// </summary>
public sealed class ProcessHandle : IDisposable
{
    private const uint MiniDrvRead = 0xC0012004;
    private const nint InvalidHandle = -1;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint GenericReadWrite = 0xC0000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct MiniDrvReadRequest
    {
        public ulong ProcessId;
        public ulong Address;
        public ulong Buffer;
        public ulong Size;
        public ulong Result;
    }

    public int ProcessId { get; }
    public string ProcessName { get; }
    public string ModulePath { get; }
    public nint MainModuleBase { get; }
    public uint MainModuleSize { get; }
    internal nint Handle { get; private set; }

    /// <summary>True when reads go through the MiniDrv kernel device instead of NtReadVirtualMemory.</summary>
    public bool IsDriverBacked { get; }

    /// <summary>True for the ACE-protected WeGame/CN client layout (detected from the module path).</summary>
    public bool IsChineseClient { get; }

    private nint _driverHandle;

    private ProcessHandle(
        int processId, string processName, string modulePath, nint mainModuleBase, uint mainModuleSize,
        nint handle, nint driverHandle, bool isDriverBacked, bool isChineseClient)
    {
        ProcessId = processId;
        ProcessName = processName;
        ModulePath = modulePath;
        MainModuleBase = mainModuleBase;
        MainModuleSize = mainModuleSize;
        Handle = handle;
        _driverHandle = driverHandle;
        IsDriverBacked = isDriverBacked;
        IsChineseClient = isChineseClient;
    }

    /// <summary>
    /// Find a running PoE client by process name, open it for read access, and resolve the EXE module base.
    /// Returns null if no matching process is running.
    /// </summary>
    /// <param name="candidateNames">Process names to search for (without ".exe"). Defaults cover standalone + Steam clients.</param>
    public static ProcessHandle? AttachToPoE(IReadOnlyList<string>? candidateNames = null)
    {
        // PoE2 client process names (window title "Path of Exile 2"). Source: GameHelper2
        // GameProcessName.cs — see resources/community-offsets.md.
        candidateNames ??= ["PathOfExile", "PathOfExileSteam", "PathOfExile_x64", "PathOfExile_KG", "PathOfExileEGS"];

        foreach (var name in candidateNames)
        {
            var procs = Process.GetProcessesByName(name);
            try
            {
                if (procs.Length == 0) continue;
                var proc = procs[0]; // ambiguous-multiple-instances is a "deal with later" problem
                return AttachToProcess(proc.Id, name);
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }
        }

        return null;
    }

    /// <summary>
    /// Open the given PID for read access, locate the main EXE module, and return a handle wrapper.
    /// Tries the normal process handle first; on access-denied (error 5) it falls back to a loaded
    /// <c>\\.\MiniDrv</c> device. Throws Win32Exception if neither path is available.
    /// </summary>
    public static ProcessHandle AttachToProcess(int processId, string? expectedProcessName = null)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_VM_READ | NativeMethods.PROCESS_QUERY_INFORMATION,
            false,
            (uint)processId);

        var openError = 0;
        if (handle == 0) openError = Marshal.GetLastWin32Error();
        else
        {
            try
            {
                var (modulePath, baseAddr, size) = ResolveMainModule(handle, expectedProcessName);
                var name = expectedProcessName ?? Path.GetFileNameWithoutExtension(modulePath);
                var isCn = IsChineseClientPath(modulePath);
                var result = new ProcessHandle(processId, name, modulePath, baseAddr, size, handle, 0,
                    isDriverBacked: false, isChineseClient: isCn);
                handle = 0; // ownership transferred to result
                GameLayout.IsCn = isCn;
                return result;
            }
            catch
            {
                if (handle != 0) NativeMethods.CloseHandle(handle);
                handle = 0;
                // Fall through to the driver path; the client may deny PSAPI/VM access.
            }
        }

        if (TryAttachViaDriver(processId, expectedProcessName, out var driverResult, out var driverError))
        {
            GameLayout.IsCn = driverResult!.IsChineseClient;
            return driverResult;
        }

        throw new Win32Exception(openError,
            $"OpenProcess({processId}) failed (MiniDrv fallback error {driverError})");
    }

    private static unsafe bool TryAttachViaDriver(
        int processId, string? expectedProcessName, out ProcessHandle? result, out int error)
    {
        result = null;
        error = 0;

        var driver = NativeMethods.CreateFileW(
            @"\\.\MiniDrv", GenericReadWrite, FileShareReadWrite, 0, OpenExisting, 0, 0);
        if (driver == 0 || driver == InvalidHandle)
        {
            error = Marshal.GetLastWin32Error();
            return false;
        }

        var limited = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (limited == 0)
        {
            error = Marshal.GetLastWin32Error();
            NativeMethods.CloseHandle(driver);
            return false;
        }

        try
        {
            // Image path (also used to identify the WeGame/CN layout).
            var pathBuf = new char[1024];
            uint pathLen = (uint)pathBuf.Length;
            var modulePath = NativeMethods.QueryFullProcessImageNameW(limited, 0, pathBuf, ref pathLen)
                ? new string(pathBuf, 0, (int)pathLen)
                : string.Empty;

            var status = NativeMethods.NtQueryInformationProcess(
                limited, 0, out var pbi,
                (uint)Marshal.SizeOf<NativeMethods.ProcessBasicInformation>(), out _);
            if (status != 0 || pbi.PebBaseAddress == 0)
            {
                error = status;
                return false;
            }

            ulong imageBase;
            if (!TryReadDriver(driver, processId, pbi.PebBaseAddress + 0x10,
                    &imageBase, 8, out var bytesRead) || bytesRead < 8 ||
                imageBase < 0x10000 || imageBase > 0x7FFF_FFFF_FFFFUL)
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }

            // Parse the PE header at the PEB image base for SizeOfImage.
            Span<byte> header = stackalloc byte[0x1000];
            fixed (byte* hdr = header)
            {
                if (!TryReadDriver(driver, processId, (nint)imageBase, hdr, 0x1000, out bytesRead) ||
                    bytesRead < 0x40 || hdr[0] != (byte)'M' || hdr[1] != (byte)'Z')
                {
                    error = Marshal.GetLastWin32Error();
                    return false;
                }

                var eLfanew = BitConverter.ToInt32(header[0x3C..0x40]);
                if (eLfanew <= 0 || eLfanew > 0x1000 - 0x60)
                {
                    error = -1;
                    return false;
                }

                var sizeOfImage = BitConverter.ToUInt32(header[(eLfanew + 24 + 0x38)..(eLfanew + 24 + 0x3C)]);
                if (sizeOfImage == 0 || sizeOfImage > 0x8000_0000u)
                {
                    error = -1;
                    return false;
                }

                var name = !string.IsNullOrEmpty(modulePath)
                    ? Path.GetFileNameWithoutExtension(modulePath)
                    : (expectedProcessName ?? "unknown");
                var isCn = IsChineseClientPath(modulePath);
                result = new ProcessHandle(processId, name, modulePath, (nint)imageBase, sizeOfImage,
                    limited, driver, isDriverBacked: true, isChineseClient: isCn);
                limited = 0;
                driver = 0;
                return true;
            }
        }
        finally
        {
            if (limited != 0) NativeMethods.CloseHandle(limited);
            if (driver != 0) NativeMethods.CloseHandle(driver);
        }
    }

    private static bool IsChineseClientPath(string modulePath)
        => !string.IsNullOrEmpty(modulePath) &&
           (modulePath.Contains("rail_apps", StringComparison.OrdinalIgnoreCase) ||
            modulePath.Contains("WeGame", StringComparison.OrdinalIgnoreCase) ||
            modulePath.Contains("流放之路", StringComparison.Ordinal));

    /// <summary>
    /// Read from the target process. Native mode uses NtReadVirtualMemory; driver mode sends the
    /// request to \\.\MiniDrv, which performs MmCopyVirtualMemory into the provided user buffer.
    /// </summary>
    public unsafe bool TryReadMemory(nint address, void* buffer, nuint size, out nuint bytesRead)
    {
        bytesRead = 0;
        if (address == 0 || buffer == null || size == 0 || size > uint.MaxValue)
            return false;

        if (IsDriverBacked)
            return TryReadDriver(_driverHandle, ProcessId, address, buffer, size, out bytesRead);

        var status = NativeMethods.NtReadVirtualMemory(Handle, address, buffer, size, out bytesRead);
        return status == 0 && bytesRead == size;
    }

    private static unsafe bool TryReadDriver(
        nint driver, int processId, nint address, void* buffer, nuint size, out nuint bytesRead)
    {
        bytesRead = 0;
        if (driver == 0 || driver == InvalidHandle || address == 0 || buffer == null ||
            size == 0 || size > uint.MaxValue)
            return false;

        var request = new MiniDrvReadRequest
        {
            ProcessId = (ulong)processId,
            Address = (ulong)address,
            Buffer = (ulong)(nuint)buffer,
            Size = (ulong)size,
            Result = 0,
        };
        var ok = NativeMethods.DeviceIoControl(
            driver, MiniDrvRead, &request, (uint)sizeof(MiniDrvReadRequest),
            &request, (uint)sizeof(MiniDrvReadRequest), out _, 0);
        bytesRead = (nuint)request.Result;
        return ok && request.Result == (ulong)size;
    }

    private static (string ModulePath, nint BaseAddress, uint Size) ResolveMainModule(nint handle, string? expectedName)
    {
        // First call to size the buffer.
        if (!NativeMethods.EnumProcessModulesEx(handle, null, 0, out var needed, NativeMethods.LIST_MODULES_ALL))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumProcessModulesEx (sizing) failed");

        var moduleCount = needed / (uint)nint.Size;
        var modules = new nint[moduleCount];
        if (!NativeMethods.EnumProcessModulesEx(handle, modules, needed, out _, NativeMethods.LIST_MODULES_ALL))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumProcessModulesEx failed");

        // The first module returned is always the EXE itself for the process.
        // We still verify the filename matches what the caller expected (when supplied), to fail loud if the OS reorders things.
        var nameBuf = new char[1024];
        var len = NativeMethods.GetModuleFileNameEx(handle, modules[0], nameBuf, (uint)nameBuf.Length);
        if (len == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GetModuleFileNameEx failed for main module");

        var modulePath = new string(nameBuf, 0, (int)len);
        var moduleName = Path.GetFileNameWithoutExtension(modulePath);

        if (expectedName != null && !string.Equals(moduleName, expectedName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"Main module name '{moduleName}' does not match expected '{expectedName}'. " +
                $"This indicates EnumProcessModulesEx returned an unexpected ordering.");

        if (!NativeMethods.GetModuleInformation(handle, modules[0], out var info, (uint)Marshal.SizeOf<NativeMethods.ModuleInformation>()))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "GetModuleInformation failed");

        return (modulePath, info.LpBaseOfDll, info.SizeOfImage);
    }

    /// <summary>
    /// Walk the entire user-space address range of the target process via VirtualQueryEx.
    /// Yields each contiguous region. Filter by State / Type / Protect to find scannable pages.
    /// </summary>
    private const long UserModeAddressUpperBound = 0x7FFF_FFFF_FFFFL; // user-mode upper bound on x64 Windows

    internal IEnumerable<NativeMethods.MemoryBasicInformation> EnumerateRegions(
        nint startAddress = 0,
        nint endAddress = 0)
    {
        if (endAddress == 0) endAddress = unchecked((nint)UserModeAddressUpperBound);
        if (Handle == 0) throw new ObjectDisposedException(nameof(ProcessHandle));

        var addr = startAddress;
        var mbiSize = (nuint)Marshal.SizeOf<NativeMethods.MemoryBasicInformation>();
        while (addr < endAddress)
        {
            var written = NativeMethods.VirtualQueryEx(Handle, addr, out var mbi, mbiSize);
            if (written == 0) yield break; // either past end or process is gone

            yield return mbi;

            var next = (nint)((long)mbi.BaseAddress + (long)mbi.RegionSize);
            if (next <= addr) yield break; // defensive: avoid infinite loop on malformed responses
            addr = next;
        }
    }

    /// <summary>Convenience filter: only committed, readable, non-guard regions — what's safe to scan.</summary>
    public IEnumerable<(nint Address, long Size)> EnumerateReadableRegions(
        bool privateOnly = true,
        bool excludeImage = false)
    {
        foreach (var mbi in EnumerateRegions())
        {
            if (mbi.State != NativeMethods.MEM_COMMIT) continue;
            if ((mbi.Protect & NativeMethods.PAGE_GUARD) != 0) continue;
            if ((mbi.Protect & NativeMethods.READABLE_PROTECT_MASK) == 0) continue;
            if (privateOnly && mbi.Type != NativeMethods.MEM_PRIVATE) continue;
            if (excludeImage && mbi.Type == NativeMethods.MEM_IMAGE) continue;

            yield return (mbi.BaseAddress, (long)mbi.RegionSize);
        }
    }

    public void Dispose()
    {
        if (_driverHandle != 0)
        {
            NativeMethods.CloseHandle(_driverHandle);
            _driverHandle = 0;
        }
        if (Handle != 0)
        {
            NativeMethods.CloseHandle(Handle);
            Handle = 0;
        }
        GC.SuppressFinalize(this);
    }
}
