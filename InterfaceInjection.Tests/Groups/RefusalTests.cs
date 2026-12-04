namespace InterfaceInjection.Tests.Groups;

/// Injections that must be refused with InjectionException, leaving everything as it was.
[TestGroup]
public static class RefusalTests
{
    public sealed class IncompleteTarget;

    // Deliberately not IInjectInto: InjectAll (DiscoveryTests) scans the whole assembly and would try it.
    public interface IIncompleteGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => name;
        // Count is missing
    }

    public interface IParsableThing<TSelf>
    {
        static abstract TSelf Parse(string s);
    }

    public sealed class StaticAbstractTarget;

    public interface IStaticAbstractImpl : IParsableThing<StaticAbstractTarget>;

    /// A class, passed where an interface is expected.
    public sealed class PlainClass;

    /// The missing member is only found after the map was patched (GetInterfaceMap asks the runtime),
    /// so this also runs MethodTablePatcher.Revert.
    public static void Incomplete_IsRefusedAndNothingChanges()
    {
        var e = Assert.Throws<InjectionException>(() => InterfaceInjector.Inject<IncompleteTarget, IIncompleteGreeter>());
        Assert.True(e.Message.Contains("get_Count"));

        Assert.False(Opaque.Of(new IncompleteTarget()) is IGreeter);
        Assert.False(InterfaceInjector.Implements(typeof(IncompleteTarget), typeof(IGreeter)));
    }

    public static void StaticAbstractMembers_AreRefused()
    {
        Assert.Throws<InjectionException>(() => InterfaceInjector.Inject(typeof(StaticAbstractTarget), typeof(IStaticAbstractImpl)));
    }

    public static void BadArguments_AreRefused()
    {
        Assert.Throws<InjectionException>(() => InterfaceInjector.Inject(typeof(PlainClass), typeof(PlainClass)));  // implementation is a class
        Assert.Throws<InjectionException>(() => InterfaceInjector.Inject(typeof(IGreeter), typeof(IHasDefault)));   // target is an interface
        Assert.Throws<InjectionException>(() => InterfaceInjector.Inject(typeof(int), typeof(IHasDefault)));        // target is a value type
    }
}
