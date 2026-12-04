using System.Globalization;
using System.Runtime.Versioning;

namespace InterfaceInjection.Internal.Platform;

/// <summary>
/// Linux: checks only. Looks the address up in <c>/proc/self/maps</c> and refuses unless that memory is writable.
/// <para>
/// The runtime allocates the memory MethodTables live in as read-write, so this should never refuse.
/// Changing the protection (<c>mprotect</c>) is left out on purpose until a real case needs it: it
/// could not be tested, and a check that refuses is safe, while a wrong protection change is not.
/// </para>
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxPageProtection : IPageProtection
{
    /// <summary>
    /// A text file the kernel generates for whichever process reads it: one line per memory range, e.g.
    /// <c>7f3a1c000000-7f3a1c021000 rw-p 00000000 00:00 0</c>. First the range (start-end, hexadecimal,
    /// end exclusive), then the permissions: r(ead), w(rite), x (execute), then p(rivate) or s(hared).
    /// </summary>
    private const string MAPS_FILE = "/proc/self/maps";

    private readonly string _mapsFile;

    /// <param name="mapsFile">Only for tests: a file in the same format to read instead.</param>
    public LinuxPageProtection(string mapsFile = MAPS_FILE)
    {
        if (!File.Exists(mapsFile)) throw new FileNotFoundException($"{mapsFile} does not exist.", mapsFile);
        _mapsFile = mapsFile;
    }

    public IDisposable MakeWritable(IntPtr address, int size)
    {
        ulong start = (ulong)address;
        ulong end = start + (ulong)size;

        foreach (var line in File.ReadLines(_mapsFile))
        {
            if (!TryParse(line, out ulong rangeStart, out ulong rangeEnd, out string permissions)) continue;
            if (start < rangeStart || start >= rangeEnd) continue;

            if (end > rangeEnd)
                throw new InjectionException($"0x{start:X} (+{size} bytes) runs past the end of its memory range; refusing to write.");
            if (permissions.Length < 2 || permissions[1] != 'w')
                throw new InjectionException($"0x{start:X} is in memory that is not writable ({permissions}); refusing to write.");
            return ProtectionScope.Unchanged;
        }

        throw new InjectionException($"0x{start:X} is not in any memory range listed in {_mapsFile}; refusing to write.");
    }

    /// Reads the range and the permissions from one line of the maps file. False if the line doesn't look like one.
    private static bool TryParse(string line, out ulong start, out ulong end, out string permissions)
    {
        start = end = 0;
        permissions = "";

        var fields = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries); // range, permissions, rest
        if (fields.Length < 2) return false;
        int dash = fields[0].IndexOf('-');
        if (dash < 0) return false;

        permissions = fields[1];
        return ulong.TryParse(fields[0].AsSpan(0, dash), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out start)
               && ulong.TryParse(fields[0].AsSpan(dash + 1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out end);
    }
}
