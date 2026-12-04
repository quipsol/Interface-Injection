using System.Runtime.CompilerServices;

namespace InterfaceInjection.Tests.Groups;

/// The basic promise on a sealed class: casts and calls work by every route, and a second injection changes nothing.
[TestGroup]
public static class CastsAndCallsTests
{
    /// Genuinely implements IGreeter; used to JIT an interface call site before the injection.
    public sealed class RealGreeter : IGreeter
    {
        public string Greet(string name) => "real " + name;
        public int Count => 1;
    }

    public sealed class SealedTarget
    {
        public string Prefix = "hello";
    }

    public interface ISealedTargetGreeter : IInjectInto<SealedTarget>, IGreeter
    {
        string IGreeter.Greet(string name) => $"{Self.Prefix} {name}";
        int IGreeter.Count => 7;
    }

    public static void SealedTarget_CastsAndCallsWork()
    {
        // JIT an interface call site and a cast while SealedTarget has nothing injected yet.
        Assert.Equal("real a", CallGreet(new RealGreeter(), "a"));

        InterfaceInjector.Inject<SealedTarget, ISealedTargetGreeter>();
        object target = Opaque.Of(new SealedTarget { Prefix = "hi" });

        // Casts
        Assert.True(target is IGreeter);
        Assert.True(target is ISealedTargetGreeter);
        Assert.True(target as IGreeter != null);
        var array = new IGreeter[1];
        array[0] = (IGreeter)target; // castclass + covariant array store

        // Calls, by every route the runtime offers
        var greeter = (IGreeter)target;
        Assert.Equal("hi bob", greeter.Greet("bob"));
        Assert.Equal(7, greeter.Count);
        Assert.Equal("hi pre", CallGreet(greeter, "pre")); // call site compiled before the injection
        Assert.Equal("hi gen", CallGreetGeneric(greeter, "gen")); // constrained call in generic code
        Func<string, string> greet = greeter.Greet;
        Assert.Equal("hi del", greet("del"));
        Assert.Equal("hi refl", typeof(IGreeter).GetMethod(nameof(IGreeter.Greet))!.Invoke(target, ["refl"]));

        // Genuine implementers are unaffected.
        Assert.Equal("real b", CallGreet(new RealGreeter(), "b"));

        Assert.True(InterfaceInjector.Implements(typeof(SealedTarget), typeof(IGreeter)));
    }

    /// Needs SealedTarget_CastsAndCallsWork to have injected first.
    public static void InjectingTwice_IsANoOp()
    {
        var again = InterfaceInjector.Inject<SealedTarget, ISealedTargetGreeter>();
        Assert.Equal(0, again.Interfaces.Count);
        Assert.Equal("hello q", ((IGreeter)Opaque.Of(new SealedTarget())).Greet("q"));
    }

    /// Reflection: IsAssignableFrom asks the runtime and sees the injection. GetInterfaces() answers from
    /// reflection's own cache, which may have been filled before the patch (or not), so it is unreliable.
    /// Needs SealedTarget_CastsAndCallsWork to have injected first.
    public static void Reflection_IsAssignableFromSeesInjection()
    {
        Assert.True(typeof(IGreeter).IsAssignableFrom(typeof(SealedTarget)));
        bool listed = typeof(SealedTarget).GetInterfaces().Contains(typeof(IGreeter));
        Console.WriteLine($"      GetInterfaces() lists it this time: {listed} (not reliable either way)");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string CallGreet(IGreeter greeter, string name) => greeter.Greet(name);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string CallGreetGeneric<T>(T greeter, string name) where T : IGreeter => greeter.Greet(name);
}
