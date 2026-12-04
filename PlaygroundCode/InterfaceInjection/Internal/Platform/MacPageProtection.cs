using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace InterfaceInjection.Internal.Platform;

/// <summary>
/// macOS, Intel and Apple Silicon: checks only. Asks the kernel about the memory with <see cref="mach_vm_region"/>
/// and refuses unless it is writable.
/// <para>
/// macOS has no <c>/proc</c>, so this uses the Mach kernel API (macOS's kernel is built on Mach), which
/// C# reaches through libSystem, the system's C library.
/// </para>
/// <para>
/// Changing the protection is left out on purpose: it could not be tested, and on Apple Silicon memory can
/// never be writable and executable at the same time, so the Windows approach is not available anyway.
/// The runtime allocates the memory MethodTables live in as read-write, so this should never refuse.
/// </para>
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe class MacPageProtection : IPageProtection
{
    private const string LIB_SYSTEM = "/usr/lib/libSystem.dylib";

    private const int KERN_SUCCESS = 0;              // what Mach functions return when they worked
    private const int VM_REGION_BASIC_INFO_64 = 9;   // which kind of description mach_vm_region should fill in
    private const int VM_PROT_WRITE = 0x02;          // in VmRegionBasicInfo64.Protection: READ 0x01, WRITE 0x02, EXECUTE 0x04

    /// This process's "task port": Mach's handle to a process. Mach functions take it to know whose memory to look at.
    private readonly uint _task;

    public MacPageProtection()
    {
        // Look up everything now, so that anything missing fails here (and the platform is refused)
        // instead of at the first write.
        IntPtr library = NativeLibrary.Load(LIB_SYSTEM);
        NativeLibrary.GetExport(library, nameof(mach_vm_region));

        // C code gets the task port with mach_task_self(), which is a macro that reads the global variable
        // mach_task_self_. C# can't use C macros, so read the variable directly.
        IntPtr taskSelfVariable = NativeLibrary.GetExport(library, "mach_task_self_");
        _task = *(uint*)taskSelfVariable;
    }

    public IDisposable MakeWritable(IntPtr address, int size)
    {
        ulong start = (ulong)address;
        ulong end = start + (ulong)size;

        ulong regionStart = start;
        uint infoCount = (uint)(sizeof(VmRegionBasicInfo64) / sizeof(int));
        int result = mach_vm_region(_task, ref regionStart, out ulong regionSize, VM_REGION_BASIC_INFO_64,
                                    out var info, ref infoCount, out _);
        if (result != KERN_SUCCESS)
            throw new InjectionException($"mach_vm_region failed for 0x{start:X} (kern_return_t {result}); refusing to write.");

        // mach_vm_region describes the first region at OR AFTER the address, so the address may not be in it.
        if (start < regionStart || end > regionStart + regionSize)
            throw new InjectionException($"0x{start:X} (+{size} bytes) is not inside one memory region; refusing to write.");
        if ((info.Protection & VM_PROT_WRITE) == 0)
            throw new InjectionException($"0x{start:X} is in memory that is not writable (protection 0x{info.Protection:X}); refusing to write.");

        return ProtectionScope.Unchanged;
    }

    /// Must match the C struct vm_region_basic_info_64, which mach/vm_region.h packs to 4 bytes
    /// (so Offset starts at byte 20, not 24, and the whole struct is 36 bytes).
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct VmRegionBasicInfo64
    {
        public int Protection;
        public int MaxProtection;
        public uint Inheritance;
        public int Shared;
        public int Reserved;
        public ulong Offset;
        public int Behavior;
        public ushort UserWiredCount;
    }

    /// <summary>
    /// Asks the kernel about the memory region that contains <paramref name="address"/>, or, if that address
    /// isn't in any region, about the next region after it.
    /// </summary>
    /// <param name="targetTask">Whose memory: our own task port.</param>
    /// <param name="address">In: the address to look up. Out: where the region that was found starts.</param>
    /// <param name="size">Filled in by the kernel with the region's size in bytes.</param>
    /// <param name="flavor">Which description to fill in: <see cref="VM_REGION_BASIC_INFO_64"/>.</param>
    /// <param name="info">Filled in by the kernel with the description; we use its <c>Protection</c>.</param>
    /// <param name="infoCount">In: the size of <paramref name="info"/>, counted in 4-byte units. Out: how many the kernel filled in.</param>
    /// <param name="objectName">Filled in with an obsolete value; ignored.</param>
    /// <returns><see cref="KERN_SUCCESS"/> (0) if it worked, otherwise a Mach error code.</returns>
    [DllImport(LIB_SYSTEM)]
    private static extern int mach_vm_region(uint targetTask, ref ulong address, out ulong size, int flavor,
                                             out VmRegionBasicInfo64 info, ref uint infoCount, out uint objectName);
}
