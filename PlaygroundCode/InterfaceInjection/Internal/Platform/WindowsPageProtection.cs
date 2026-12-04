using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace InterfaceInjection.Internal.Platform;

/// <summary>
/// Windows: asks for the memory's protection with <see cref="VirtualQuery"/>. If it isn't writable,
/// makes it writable for the Write with <see cref="VirtualProtect"/>, and puts the old protection back afterwards.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsPageProtection : IPageProtection
{
    private const uint MEM_COMMIT = 0x1000; // MemoryBasicInformation.State of memory that is actually there
    private const uint PAGE_READWRITE = 0x04;
    private const uint PAGE_EXECUTE_READWRITE = 0x40;
    private const uint WRITABLE = 0x04 | 0x08 | 0x40 | 0x80;   // READWRITE, WRITECOPY, EXECUTE_READWRITE, EXECUTE_WRITECOPY
    private const uint EXECUTABLE = 0x10 | 0x20 | 0x40 | 0x80; // EXECUTE, EXECUTE_READ, EXECUTE_READWRITE, EXECUTE_WRITECOPY

    public IDisposable MakeWritable(IntPtr address, int size)
    {
        if (VirtualQuery(address, out var region, (nuint)sizeof(MemoryBasicInformation)) == 0)
            throw new InjectionException($"VirtualQuery failed for 0x{address:X} (error {Marshal.GetLastWin32Error()}); refusing to write.");
        if (region.State != MEM_COMMIT)
            throw new InjectionException($"0x{address:X} is not in committed memory; refusing to write.");

        // The region is the run of pages that all have this protection. If the range ran past its end,
        // part of it could have a different protection.
        if ((ulong)address + (ulong)size > (ulong)region.BaseAddress + region.RegionSize)
            throw new InjectionException($"0x{address:X} (+{size} bytes) spans memory with different protections; refusing to write.");

        if ((region.Protect & WRITABLE) != 0) return ProtectionScope.Unchanged;

        // Keep execute permission if the page had it: code on that page could be running on another thread.
        uint newProtect = (region.Protect & EXECUTABLE) != 0 ? PAGE_EXECUTE_READWRITE : PAGE_READWRITE;
        if (!VirtualProtect(address, (nuint)size, newProtect, out uint oldProtect))
            throw new InjectionException($"VirtualProtect failed for 0x{address:X} (error {Marshal.GetLastWin32Error()}); refusing to write.");

        return new ProtectionScope(() => VirtualProtect(address, (nuint)size, oldProtect, out _));
    }

    /// Must match Windows' order
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    /// <summary>
    /// Asks Windows in what kind of memory the <paramref name="address"/> is in.
    /// </summary>
    /// <param name="address">Any address. Windows rounds it down to the start of its page.</param>
    /// <param name="buffer"> Filled in by Windows with the description of those pages. </param>
    /// <param name="length">The size of <paramref name="buffer"/> in bytes, so Windows knows how much it may write.</param>
    /// <returns>
    /// How many bytes Windows wrote into <paramref name="buffer"/>, or 0 if the call failed
    /// (<see cref="Marshal.GetLastWin32Error"/> then says why).
    /// </returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nuint VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, nuint length);

    /// <summary>
    /// Changes the protection of the memory from <paramref name="address"/> to <paramref name="address"/> + <paramref name="size"/>.<br/>
    /// Windows protects whole pages (usually 4 KB), so every page the range touches changes, not just those bytes.
    /// Our writes are at most 8 aligned bytes, so that is always exactly one page.
    /// </summary>
    /// <param name="address">Where the range starts. Windows rounds it down to the start of its page.</param>
    /// <param name="size">The range's length in bytes.</param>
    /// <param name="newProtect">The protection to set, a PAGE_* value. Here 0x04 (PAGE_READWRITE) or 0x40 (PAGE_EXECUTE_READWRITE).</param>
    /// <param name="oldProtect">
    /// Filled in by Windows with the protection the (first) page had before this call.
    /// Pass it back as <paramref name="newProtect"/> later to restore the page.
    /// </param>
    /// <returns>
    /// True if the protection was changed. False if it failed. <see cref="Marshal.GetLastWin32Error"/> says why.
    /// </returns>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr address, nuint size, uint newProtect, out uint oldProtect);
}
