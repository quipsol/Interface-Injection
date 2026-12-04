using System.Runtime.CompilerServices;
using System.Text;
using InterfaceInjection.Internal;

namespace InterfaceInjection;

/// <summary>
/// Read-only view of the runtime data the injector works with, for learning and debugging.
/// Prints a type's MethodTable (raw bytes and the fields the injector uses) and its interface map,
/// marking what was injected. The addresses can be pasted into a debugger's memory window.
/// <para>Never writes anything. Same platform requirements as the injector.</para>
/// </summary>
public static unsafe class MethodTableInspector
{
    private const int HEADER_BYTES = MethodTable.INTERFACE_MAP_OFFSET + 8; // up to and including the interface map pointer

    /// The address of <paramref name="type"/>'s MethodTable.
    public static IntPtr GetMethodTable(Type type) => type.TypeHandle.Value;

    /// <summary>
    /// The MethodTable pointer stored in <paramref name="instance"/>'s first 8 bytes. It is the same
    /// address as <c>GetMethodTable(instance.GetType())</c>: every object points at its type's MethodTable.
    /// </summary>
    public static IntPtr GetMethodTable(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        // A managed reference to the first field, so the GC can move the object while we read.
        // The MethodTable pointer sits right before it.
        ref byte firstField = ref Unsafe.As<RawObject>(instance).FirstField;
        return Unsafe.Add(ref Unsafe.As<byte, IntPtr>(ref firstField), -1);
    }

    /// Describes <paramref name="instance"/>'s object header, then its type's MethodTable.
    public static string Describe(object instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ref byte firstField = ref Unsafe.As<RawObject>(instance).FirstField;
        IntPtr address = (IntPtr)Unsafe.AsPointer(ref firstField) - IntPtr.Size;
        IntPtr headerWord = Unsafe.Add(ref Unsafe.As<byte, IntPtr>(ref firstField), -2);
        IntPtr mt = GetMethodTable(instance);
        Type type = instance.GetType();

        var sb = new StringBuilder();
        sb.AppendLine($"Object of {InterfaceInjector.Format(type)} at 0x{address:X} (the GC may move it at any time)");
        sb.AppendLine($"  -0x08  object header (sync block / hash code / lock bits): 0x{headerWord:X16}");
        sb.AppendLine($"  +0x00  MethodTable pointer: 0x{mt:X16}" +
                      (mt == GetMethodTable(type) ? "  (= typeof(T).TypeHandle.Value)" : "  (!) differs from the type's handle"));
        sb.AppendLine("  +0x08  the object's fields...");
        sb.Append(Describe(type));
        return sb.ToString();
    }

    /// Describes <paramref name="type"/>'s MethodTable and interface map.
    public static string Describe(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!type.IsClass || type.ContainsGenericParameters)
            return $"{InterfaceInjector.Format(type)}: only closed class types are supported.";
        MethodTablePatcher.EnsureSupported();

        var methodTable = MethodTable.Of(type);
        var sb = new StringBuilder();
        sb.AppendLine($"MethodTable of {InterfaceInjector.Format(type)} at 0x{methodTable.Address:X}");

        // Raw bytes, 16 per row, the way a memory window shows them by default.
        sb.AppendLine("  Raw header bytes:");
        for (int row = 0; row < HEADER_BYTES; row += 16)
        {
            sb.Append($"    +0x{row:X2}  ");
            for (int i = 0; i < 16; i++) sb.Append($"{methodTable.Read<byte>(row + i):X2} ");
            sb.AppendLine();
        }

        // The same memory as 8-byte values, which is how pointers are easiest to read in a memory
        // window. Each 8-byte value is printed most significant byte first, so the bytes appear in
        // the reverse order of the raw view (x64 stores numbers little-endian).
        int count = methodTable.InterfaceCount;
        int injected = MethodTablePatcher.InjectedCount(methodTable);
        MethodTable? parent = methodTable.Parent;
        MethodTable? expectedParent = type.BaseType is { } baseType ? MethodTable.Of(baseType) : null;

        string parentText = parent == expectedParent
            ? parent is { } p ? InterfaceInjector.Format(p.Type) : "none"
            : $"(!) reflection says {expectedParent?.ToString() ?? "none"}";
        string countText = injected > 0 ? $"{count} ({count - injected} original + {injected} injected)" : $"{count}";
        string mapText = MethodTablePatcher.IsOwnMap(methodTable.InterfaceMapAddress)
            ? "allocated by InterfaceInjection, replacing the runtime's own"
            : "the runtime's own";

        sb.AppendLine("  As 8-byte values (Memory window: right-click > 8-byte Integer, and Hexadecimal Display):");
        for (int offset = 0; offset < HEADER_BYTES; offset += 8)
        {
            string meaning = offset switch
            {
                0x00 => $"left half: base size 0x{methodTable.BaseSize:X} = {methodTable.BaseSize} bytes per instance | right half: flags",
                0x08 => $"leftmost 2 bytes: interface count = {countText} | next 2: virtual methods = {methodTable.VirtualMethodCount} | rest: flags, token",
                MethodTable.PARENT_OFFSET => $"parent's MethodTable = {parentText}",
                MethodTable.INTERFACE_MAP_OFFSET => $"interface map pointer ({mapText})",
                _ => "(runtime data the injector doesn't use)",
            };
            sb.AppendLine($"    +0x{offset:X2}  {methodTable.Read<ulong>(offset):X16}  {meaning}");
        }

        // The interface map: one MethodTable pointer per interface.
        var interfaces = methodTable.Interfaces;
        sb.AppendLine($"  Interface map at 0x{methodTable.InterfaceMapAddress:X} ({interfaces.Length} entries of 8 bytes; each is an interface's MethodTable):");
        if (interfaces.Length == 0) sb.AppendLine("    (empty)");
        for (int i = 0; i < interfaces.Length; i++)
        {
            string mark = i >= interfaces.Length - injected ? "  <- injected" : "";
            sb.AppendLine($"    +0x{i * 8:X2}  {(ulong)interfaces[i].Address:X16}  {InterfaceInjector.Format(interfaces[i].Type)}{mark}");
        }

        return sb.ToString();
    }

    /// Lets us take a managed reference to an object's first field, whatever its real type.
    private sealed class RawObject
    {
        public byte FirstField;
    }
}
