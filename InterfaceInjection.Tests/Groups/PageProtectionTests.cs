using System.Runtime.InteropServices;
using InterfaceInjection.Internal;
using InterfaceInjection.Internal.Platform;

namespace InterfaceInjection.Tests.Groups;

/// The operating-system layer: the right backend is chosen, every write asks it first, and a refusal changes nothing.
[TestGroup]
public static class PageProtectionTests
{
    public sealed class RecordedTarget;

    public interface IRecordedTargetGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => "recorded " + name;
        int IGreeter.Count => 0;
    }

    public sealed class RefusedTarget;

    public interface IRefusedTargetGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => "refused " + name;
        int IGreeter.Count => 0;
    }

    public sealed class HalfRefusedTarget;

    public interface IHalfRefusedTargetGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => "half " + name;
        int IGreeter.Count => 0;
    }

    /// The backend for this OS was picked. Prints which, so a run on Linux (e.g. WSL) or macOS shows it.
    public static void BackendMatchesOperatingSystem()
    {
        var protection = MethodTablePatcher.Protection;
        Console.WriteLine($"      {RuntimeInformation.OSDescription}: {protection?.GetType().Name}");
        if (OperatingSystem.IsWindows()) Assert.True(protection is WindowsPageProtection);
        if (OperatingSystem.IsLinux()) Assert.True(protection is LinuxPageProtection);
        if (OperatingSystem.IsMacOS()) Assert.True(protection is MacPageProtection);
    }

    /// Both writes of an injection (map pointer, then count) ask the backend first, for exactly the bytes
    /// written, and each scope is disposed afterwards (which puts changed protection back).
    public static void EveryWriteAsksTheBackend()
    {
        var fake = new FakePageProtection(MethodTablePatcher.Protection!);
        WithProtection(fake, () => InterfaceInjector.Inject<RecordedTarget, IRecordedTargetGreeter>());

        var methodTable = MethodTable.Of(typeof(RecordedTarget));
        Assert.Equal(2, fake.Calls.Count);
        Assert.Equal((methodTable.Address + MethodTable.INTERFACE_MAP_OFFSET, 8), fake.Calls[0]);
        Assert.Equal((methodTable.Address + MethodTable.INTERFACE_COUNT_OFFSET, 2), fake.Calls[1]);
        Assert.Equal(2, fake.Disposed);
        Assert.Equal("recorded r", ((IGreeter)Opaque.Of(new RecordedTarget())).Greet("r"));
    }

    /// A backend that refuses the first write: the injection fails with InjectionException and nothing changes.
    public static void RefusedWrite_NothingChanges()
    {
        var methodTable = MethodTable.Of(typeof(RefusedTarget));
        var mapBefore = methodTable.InterfaceMapAddress;
        var countBefore = methodTable.InterfaceCount;

        var fake = new FakePageProtection(MethodTablePatcher.Protection!, 1);
        WithProtection(fake, () => Assert.Throws<InjectionException>(() => InterfaceInjector.Inject<RefusedTarget, IRefusedTargetGreeter>()));

        Assert.Equal(1, fake.Calls.Count);
        Assert.Equal(mapBefore, methodTable.InterfaceMapAddress);
        Assert.Equal(countBefore, methodTable.InterfaceCount);
        Assert.False(Opaque.Of(new RefusedTarget()) is IGreeter);
    }

    /// A backend that allows the map pointer but refuses the count: the pointer is put back, so again nothing
    /// has changed, and a later injection into the same class still works.
    public static void RefusedSecondWrite_PointerIsPutBack()
    {
        var methodTable = MethodTable.Of(typeof(HalfRefusedTarget));
        var mapBefore = methodTable.InterfaceMapAddress;
        var countBefore = methodTable.InterfaceCount;

        var fake = new FakePageProtection(MethodTablePatcher.Protection!, 2);
        WithProtection(fake, () => Assert.Throws<InjectionException>(() => InterfaceInjector.Inject<HalfRefusedTarget, IHalfRefusedTargetGreeter>()));

        Assert.Equal(3, fake.Calls.Count); // map pointer, count (refused), map pointer put back
        Assert.Equal(mapBefore, methodTable.InterfaceMapAddress);
        Assert.Equal(countBefore, methodTable.InterfaceCount);
        Assert.False(Opaque.Of(new HalfRefusedTarget()) is IGreeter);

        InterfaceInjector.Inject<HalfRefusedTarget, IHalfRefusedTargetGreeter>();
        Assert.Equal("half h", ((IGreeter)Opaque.Of(new HalfRefusedTarget())).Greet("h"));
    }

#pragma warning disable CA1416 // The backend is Linux-only in the mod; here it only reads the file it is given, which works anywhere.
    /// The Linux backend's reading of /proc/self/maps, tested on any OS with a file in the same format.
    public static void LinuxBackend_ReadsMapsFile()
    {
        string file = Path.GetTempFileName();
        File.WriteAllLines(file,
        [
            "00400000-00452000 r-xp 00000000 08:02 173521      /usr/bin/example",
            "00651000-00652000 rw-p 00051000 08:02 173521      /usr/bin/example",
            "7f0000000000-7f0000001000 r--p 00000000 00:00 0",
            "7f0000001000-7f0000002000 rw-p 00000000 00:00 0",
        ]);

        try
        {
            var linux = new LinuxPageProtection(file);
            Assert.True(ReferenceEquals(ProtectionScope.Unchanged, linux.MakeWritable(new IntPtr(0x651008), 8))); // rw-p: allowed, nothing to change
            Assert.True(ReferenceEquals(ProtectionScope.Unchanged, linux.MakeWritable(new IntPtr(0x7f0000001ff8), 8))); // last 8 bytes of a rw-p range
            Assert.Throws<InjectionException>(() => linux.MakeWritable(new IntPtr(0x400008), 8));       // r-xp: refused
            Assert.Throws<InjectionException>(() => linux.MakeWritable(new IntPtr(0x7f0000000ffc), 8)); // starts in r--p, runs into the next range: refused
            Assert.Throws<InjectionException>(() => linux.MakeWritable(new IntPtr(0x500000), 8));       // in no range: refused
        }
        finally
        {
            File.Delete(file);
        }
    }
#pragma warning restore CA1416

    /// Runs <paramref name="action"/> with <paramref name="protection"/> as the backend, then puts the real one back.
    private static void WithProtection(IPageProtection protection, Action action)
    {
        var real = MethodTablePatcher.Protection;
        MethodTablePatcher.Protection = protection;
        try { action(); }
        finally { MethodTablePatcher.Protection = real; }
    }
}
