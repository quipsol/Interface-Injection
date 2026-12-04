using System.Runtime.CompilerServices;

namespace InterfaceInjection.Internal;

/// <summary>
/// A read-only view of one CoreCLR MethodTable.<br/>
/// Every object's first 8 bytes point at its type's MethodTable.
/// <para>
/// This struct only holds the MethodTable's address. Each property reads the live memory at the
/// moment you ask, so copying the struct is harmless (it copies the address), and expanding it in
/// the debugger's Locals or Watch window shows the current values.
/// </para>
/// <para>
/// There are no setters on purpose. The runtime's memory is changed in exactly two places:<br/>
/// <see cref="MethodTablePatcher.Append"/> and <see cref="MethodTablePatcher.Revert"/>.<br/>
/// They write through <c>WriteProtected</c> (the memory may be read-only) and in a specific order.
/// </para>
/// Offsets are for CoreCLR 9.0.x, 64-bit.<br/>
/// The runtime's own managed copy is the internal MethodTable struct in RuntimeHelpers.CoreCLR.cs).
/// <see cref="MethodTablePatcher.EnsureSupported"/> checks them against real types before anything is written.
/// </summary>
internal readonly unsafe struct MethodTable : IEquatable<MethodTable>
{
    // Offsets are for CoreCLR 9.0.x, 64-bit
    // Where each field sits, in bytes from the start of the MethodTable.
    internal const int BASE_SIZE_OFFSET = 0x04;       // uint          m_BaseSize
    internal const int NUM_VIRTUALS_OFFSET = 0x0C;    // ushort        m_wNumVirtuals
    internal const int INTERFACE_COUNT_OFFSET = 0x0E; // ushort        m_wNumInterfaces
    internal const int PARENT_OFFSET = 0x10;          // MethodTable*  m_pParentMethodTable
    internal const int INTERFACE_MAP_OFFSET = 0x38;   // MethodTable** m_pInterfaceMap

    /// No real type comes close to this many interfaces; more means the offsets are wrong.
    private const int MAX_PLAUSIBLE_INTERFACES = 1024;

    public MethodTable(IntPtr address)
    {
        if (address == IntPtr.Zero) throw new ArgumentException("A MethodTable address cannot be zero.", nameof(address));
        Address = address;
    }

    /// The MethodTable of <paramref name="type"/>. Loads the type, but does NOT run static or instance constructors!
    public static MethodTable Of(Type type) => new(type.TypeHandle.Value);

    /// Where this MethodTable is in memory.<br/>(the same value as <c>typeof(T).TypeHandle.Value</c>).
    public IntPtr Address { get; }

    /// The type this MethodTable describes.
    public Type Type => Type.GetTypeFromHandle(RuntimeTypeHandle.FromIntPtr(Address))!;

    /// Size of one instance in bytes, including the object header and the MethodTable pointer.
    public uint BaseSize => Read<uint>(BASE_SIZE_OFFSET);

    /// Number of virtual method slots, inherited ones included.
    public int VirtualMethodCount => Read<ushort>(NUM_VIRTUALS_OFFSET);

    /// Number of entries in the interface map.
    public int InterfaceCount => Read<ushort>(INTERFACE_COUNT_OFFSET);

    /// The base class's MethodTable, or null for <see cref="object"/>.
    public MethodTable? Parent
    {
        get
        {
            IntPtr parent = Read<IntPtr>(PARENT_OFFSET);
            return parent == IntPtr.Zero ? null : new MethodTable(parent);
        }
    }

    /// Where the interface map is: an array of <see cref="InterfaceCount"/> MethodTable pointers.
    public IntPtr InterfaceMapAddress => Read<IntPtr>(INTERFACE_MAP_OFFSET);

    /// A copy of the interface map, taken now: every interface's MethodTable, as casts see them (injected ones included).
    public MethodTable[] Interfaces
    {
        get
        {
            // Count first, then the pointer: Append swaps the pointer before it raises the count, so
            // reading in this order never pairs a raised count with the old, shorter map.
            int count = InterfaceCount;
            if (count == 0) return [];

            var map = (IntPtr*)InterfaceMapAddress;
            if (map == null || count > MAX_PLAUSIBLE_INTERFACES)
                throw new InvalidOperationException($"Implausible interface map (count={count}, map=0x{(nint)map:X}).");

            var result = new MethodTable[count];
            for (var i = 0; i < count; i++) result[i] = new MethodTable(map[i]);
            return result;
        }
    }

    /// Reads a <typeparamref name="T"/> at <paramref name="offset"/> bytes from the start. For the
    /// properties above, and for fields without one (the inspector's raw view).
    public T Read<T>(int offset) where T : unmanaged => Unsafe.ReadUnaligned<T>((byte*)Address + offset);

    // Two MethodTables are the same if they are at the same address: one MethodTable per type.
    public bool Equals(MethodTable other) => Address == other.Address;
    public override bool Equals(object? obj) => obj is MethodTable other && Equals(other);
    public override int GetHashCode() => Address.GetHashCode();
    public static bool operator ==(MethodTable left, MethodTable right) => left.Equals(right);
    public static bool operator !=(MethodTable left, MethodTable right) => !left.Equals(right);

    public override string ToString() => $"0x{Address:X} ({InterfaceInjector.Format(Type)})";
}
