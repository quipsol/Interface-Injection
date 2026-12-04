using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using InterfaceInjection.Internal.Platform;

namespace InterfaceInjection.Internal;

/// <summary>
/// Appends interfaces to a loaded type's CoreCLR MethodTable interface map, so that casts
/// (<c>is</c>, <c>as</c>, <c>castclass</c>, covariant array stores) succeed.
/// <para>
/// This only changes what the runtime thinks the type <i>is</i>. It does not give the type an
/// implementation of the interface's methods; the runtime finds those as default interface
/// methods of the injected implementation interface (see README.md).
/// </para>
/// Reads go through <see cref="MethodTable"/>, which also holds the field offsets. This class is the
/// only place that writes to a MethodTable (<see cref="Append"/> and <see cref="Revert"/>). Before each
/// write, the operating system's <see cref="IPageProtection"/> (Platform/) makes sure the memory is writable.
/// </summary>
internal static unsafe class MethodTablePatcher
{
    /// The runtime major version the offsets in <see cref="MethodTable"/> were taken from. The offsets are
    /// re-checked against real types before every write.
    private const int SUPPORTED_RUNTIME_MAJOR = 9;

    private static readonly object Lock = new(); // Since we are doing memory manipulation as part of this, locking everything.
    private static bool _environmentChecked;

    /// How many interfaces we appended to each MethodTable, so validation can tell our own
    /// earlier writes apart from a layout mismatch.
    private static readonly Dictionary<MethodTable, int> Appended = [];

    /// The interface maps we allocated (never freed), so the inspector can point them out.
    private static readonly HashSet<IntPtr> OwnMaps = [];

    /// Makes sure runtime memory is writable before each write. Chosen for this OS by <see cref="EnsureSupported"/>;
    /// the tests swap in a fake.
    internal static IPageProtection? Protection { get; set; }

    /// Throws if the process or the MethodTable layout is not the one this patcher was written for. <br/>
    /// Writes nothing.
    public static void EnsureSupported()
    {
        lock (Lock)
        {
            if (_environmentChecked) return;

            // The operating system first: anything but Windows, Linux or macOS is refused right here.
            var protection = IPageProtection.ForCurrentPlatform();

            // x64: Windows, Linux, Intel Macs (and Apple Silicon Macs running the game through Rosetta).
            // arm64: Apple Silicon Macs running natively. The MethodTable layout is the same on both,
            // and ValidateLayout below would catch it if it weren't.
            if (!Environment.Is64BitProcess || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
                throw new NotSupportedException($"Only x64 and arm64 processes are supported (this is {RuntimeInformation.ProcessArchitecture}).");
            if (RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework") || Type.GetType("Mono.Runtime") != null)
                throw new NotSupportedException("Only CoreCLR is supported.");
            if (Environment.Version.Major != SUPPORTED_RUNTIME_MAJOR)
                throw new NotSupportedException($"Runtime is {Environment.Version}; the MethodTable offsets were written for " +
                                                $"{SUPPORTED_RUNTIME_MAJOR}.0.x and must be re-verified before use.");

            // Check the offsets against Base Class Library (BCL) types whose interfaces reflection can tell us.
            // A failure here means this runtime's layout is not the one the offsets were written for, which is
            // what NotSupportedException stands for: callers (InjectAll, Implements) handle it as "unsupported".
            try
            {
                ValidateLayout(typeof(string));
                ValidateLayout(typeof(System.Text.StringBuilder));
                ValidateLayout(typeof(List<object>));
                ValidateLayout(typeof(Dictionary<string, object>));
            }
            catch (Exception e)
            {
                throw new NotSupportedException($"The MethodTable layout of runtime {Environment.Version} does not match " +
                                                $"the assumed offsets: {e.Message}", e);
            }

            Protection ??= protection; // a test may have set a fake already
            _environmentChecked = true;
        }
    }

    /// A Write made by <see cref="Append"/>, which <see cref="Revert"/> can undo.
    public sealed class MapPatch
    {
        internal MapPatch(Type target, IReadOnlyList<Type> added, IntPtr oldMap, int oldCount, IntPtr newMap)
        {
            Target = target; Added = added; OldMap = oldMap; OldCount = oldCount; NewMap = newMap;
        }

        public Type Target { get; }
        /// The interfaces that were appended (those already in the map are skipped).
        public IReadOnlyList<Type> Added { get; }
        internal IntPtr OldMap { get; }
        internal int OldCount { get; }
        internal IntPtr NewMap { get; }
    }

    /// <summary>
    /// Appends each of the <paramref name="interfaces"/> that is not already in <paramref name="target"/>'s
    /// interface map. Returns null if there was nothing to add.
    /// </summary>
    public static MapPatch? Append(Type target, IReadOnlyList<Type> interfaces)
    {
        EnsureSupported();

        lock (Lock)
        {
            // Getting the MethodTable loads the type.
            // It does NOT run static or instance constructors. Very important for sts2!
            var methodTable = MethodTable.Of(target);
            ValidateLayout(target);

            var originalInterfaces = methodTable.Interfaces;
            var toAdd = interfaces
                .Select(MethodTable.Of)
                .Distinct()
                .Where(anInterface => !originalInterfaces.Contains(anInterface))
                .ToArray();
            if (toAdd.Length == 0) return null; // no interfaces to add

            var currentInterfaceCount = originalInterfaces.Length;
            var newInterfaceCount = currentInterfaceCount + toAdd.Length;
            if (newInterfaceCount > ushort.MaxValue) throw new InvalidOperationException("Interface map is full."); // should never happen realistically.

            // The old map lives in the loader heap and has no room to grow (it may also be shared):
            // build a new one and leak it on purpose
            IntPtr* newMap = (IntPtr*)NativeMemory.AllocZeroed((nuint)newInterfaceCount, (nuint)sizeof(IntPtr));
            for (var i = 0; i < currentInterfaceCount; i++) newMap[i] = originalInterfaces[i].Address;
            for (var i = 0; i < toAdd.Length; i++) newMap[currentInterfaceCount + i] = toAdd[i].Address;

            // Order matters for readers on other threads: they read count, then the map.
            // Swap the pointer first (the new map is a superset), then raise the count.
            // On arm64 the CPU may swap a reader's two reads, so a cast running at this exact moment could
            // pair the new count with the old map and get a wrong "no". Injection runs at mod start-up,
            // so that is accepted.
            IntPtr oldMap = methodTable.InterfaceMapAddress;
            WriteProtected(methodTable, MethodTable.INTERFACE_MAP_OFFSET, (IntPtr)newMap);
            Thread.MemoryBarrier();
            try
            {
                WriteProtected(methodTable, MethodTable.INTERFACE_COUNT_OFFSET, (ushort)newInterfaceCount);
            }
            catch
            {
                // The count's memory was refused (it can be on a different page than the pointer's).
                // Put the old map back so nothing has changed; the new one stays leaked, a reader may have seen it.
                WriteProtected(methodTable, MethodTable.INTERFACE_MAP_OFFSET, oldMap);
                throw;
            }
            Thread.MemoryBarrier();

            // Read back. Do NOT verify with interface.IsAssignableFrom(target): reflection answers from
            // its own cached interface list (filled by ValidateLayout above) and keeps reporting false.
            var afterInterfaces = methodTable.Interfaces;
            if (afterInterfaces.Length != newInterfaceCount || !toAdd.All(a => afterInterfaces.Contains(a)))
                throw new InvalidOperationException("Interface map read-back does not match what was written.");

            Appended[methodTable] = Appended.GetValueOrDefault(methodTable) + toAdd.Length;
            OwnMaps.Add((IntPtr)newMap); // This is technically a reference, but it's for the inspector so assumed to not be real.
            var added = interfaces.Where(i => toAdd.Contains(MethodTable.Of(i))).Distinct().ToArray();
            return new MapPatch(target, added, oldMap, currentInterfaceCount, (IntPtr)newMap);
        }
    }

    /// <summary>
    /// Undoes <paramref name="patch"/>. Only valid while it is still the latest write to that MethodTable.<br/>
    /// The new map is not freed, since another thread may still be reading it.
    /// </summary>
    public static void Revert(MapPatch patch)
    {
        lock (Lock)
        {
            var methodTable = MethodTable.Of(patch.Target);
            if (methodTable.InterfaceMapAddress != patch.NewMap)
                throw new InvalidOperationException($"Cannot revert {patch.Target}: its interface map changed since.");

            // Reverse order of Append: lower the count first, then swap the pointer back.
            WriteProtected(methodTable, MethodTable.INTERFACE_COUNT_OFFSET, (ushort)patch.OldCount);
            Thread.MemoryBarrier();
            WriteProtected(methodTable, MethodTable.INTERFACE_MAP_OFFSET, patch.OldMap);
            Thread.MemoryBarrier();

            var left = Appended.GetValueOrDefault(methodTable) - patch.Added.Count;
            if (left > 0) Appended[methodTable] = left; else Appended.Remove(methodTable);
        }
    }

    /// True if <paramref name="iface"/> is in <paramref name="type"/>'s raw interface map
    /// (what the runtime's casts see, including our injections).
    public static bool MapContains(Type type, Type iface)
    {
        EnsureSupported();
        return MethodTable.Of(type).Interfaces.Contains(MethodTable.Of(iface));
    }

    /// How many entries at the end of this MethodTable's interface map were appended by us.
    public static int InjectedCount(MethodTable methodTable)
    {
        lock (Lock) return Appended.GetValueOrDefault(methodTable);
    }

    /// True if <paramref name="map"/> is an interface map this patcher allocated.
    public static bool IsOwnMap(IntPtr map)
    {
        lock (Lock) return OwnMaps.Contains(map);
    }

    /// Compares what the assumed offsets produce with what reflection reports.
    private static void ValidateLayout(Type type)
    {
        var reflectionInterfaces = type.GetInterfaces();
        var methodTable = MethodTable.Of(type);
        var rawInterfaces = methodTable.Interfaces;
        var ours = Appended.GetValueOrDefault(methodTable);

        // check if the interface count matches the expected count. (If someone else manipulated it this will throw! Not a concern really)
        if (rawInterfaces.Length != reflectionInterfaces.Length + ours)
            throw new InvalidOperationException($"Layout check failed for {type}: map count {rawInterfaces.Length}, " +
                                                $"reflection reports {reflectionInterfaces.Length}" + (ours > 0 ? $" (+{ours} injected)." : "."));

        // Generic interface instantiations may be stored differently, so only non-generic ones are compared exactly.
        foreach (var i in reflectionInterfaces.Where(i => !i.IsGenericType))
            if (!rawInterfaces.Contains(MethodTable.Of(i)))
                throw new InvalidOperationException($"Layout check failed for {type}: {i} missing from the raw interface map.");
    }

    // ---- writing to possibly read-only runtime memory ----

    /// Writes <paramref name="value"/> to the field at <paramref name="offset"/> in <paramref name="methodTable"/>,
    /// after <see cref="Protection"/> made sure that memory is writable (or refused, and nothing is written).
    private static void WriteProtected<T>(MethodTable methodTable, int offset, T value) where T : unmanaged
    {
        var address = (byte*)methodTable.Address + offset;

        // The write itself stays here, as one aligned store: other threads see the old value or the new one, never half of each.
        using (Protection!.MakeWritable((IntPtr)address, sizeof(T)))
            Unsafe.WriteUnaligned(address, value);
    }
}
