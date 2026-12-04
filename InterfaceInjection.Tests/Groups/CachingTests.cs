using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace InterfaceInjection.Tests.Groups;

/// <summary>
/// What sees an injection when something was asked, cached or compiled before it.
/// <para>
/// Casts (<c>is</c>, <c>as</c>, <c>(IFoo)x</c>) read the interface map every time and always see it. Reflection can
/// answer from a cache filled before the injection, which is why <see cref="InterfaceInjector.Implements"/> reads
/// the map itself. Optimized code compiled before the injection can contain the old answer as a constant, which is
/// why injections have to happen early.
/// </para>
/// </summary>
[TestGroup]
public static class CachingTests
{
    public sealed class CastBeforeTarget;

    public interface ICastBeforeGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => "late " + name;
        int IGreeter.Count => 0;
    }

    public sealed class AskedBeforeTarget;

    public interface IAskedBeforeGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => name;
        int IGreeter.Count => 0;
    }

    public sealed class ReflectionCacheTarget;

    public interface IReflectionCacheGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => name;
        int IGreeter.Count => 0;
    }

    public sealed class JitFoldTarget;

    public interface IJitFoldGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => name;
        int IGreeter.Count => 0;
    }

    /// A cast evaluated (and found false) before the injection sees the interface afterwards:
    /// ordinary interface casts read the interface map every time instead of caching.
    public static void CastEvaluatedBeforeInjection_SeesItAfterwards()
    {
        Assert.False(IsGreeter(new CastBeforeTarget()));
        InterfaceInjector.Inject<CastBeforeTarget, ICastBeforeGreeter>();
        Assert.True(IsGreeter(new CastBeforeTarget()));
        Assert.True(InterfaceInjector.Implements(typeof(CastBeforeTarget), typeof(IGreeter)));
    }

    /// <summary>
    /// IsAssignableFrom goes through the runtime's cast cache (which casts don't use). A "false" it gave before the
    /// injection can stay in that cache, and then it keeps saying false afterwards. Whether the entry survives is up to
    /// the cache (it drops entries when it grows), so that part is printed; Implements must be right either way.
    /// <para>
    /// Goes through <see cref="IsAssignable"/>: written as <c>typeof(A).IsAssignableFrom(typeof(B))</c>, the JIT
    /// answers it while compiling this method (in Release builds), so before the injection, and nothing is asked at run time.
    /// </para>
    /// </summary>
    public static void IsAssignableFrom_AskedBeforeInjection_MayKeepSayingFalse()
    {
        Assert.False(IsAssignable(typeof(IGreeter), typeof(AskedBeforeTarget)));
        InterfaceInjector.Inject<AskedBeforeTarget, IAskedBeforeGreeter>();
        bool after = IsAssignable(typeof(IGreeter), typeof(AskedBeforeTarget));

        Assert.True(IsGreeter(new AskedBeforeTarget()));
        Assert.True(InterfaceInjector.Implements(typeof(AskedBeforeTarget), typeof(IGreeter))); // reads the map if reflection says no
        Console.WriteLine($"      IsAssignableFrom after the injection: {after}" +
                          (after ? " (the cache no longer had the old answer)" : " (the answer cached before the injection)"));
    }

    /// <summary>
    /// GetInterfaces answers from reflection's own cache for the type. Inject fills that cache (its layout check)
    /// just before it writes, so right afterwards the injected interfaces are missing.
    /// <para>
    /// The cache is only weakly held: once a GC drops it, it is rebuilt from the patched map and lists them. So the
    /// first part runs with GCs paused, and the part after a GC is printed, since when the GC drops it is up to the GC.
    /// </para>
    /// </summary>
    public static void GetInterfaces_AnswersFromReflectionCache()
    {
        Assert.True(GC.TryStartNoGCRegion(16 * 1024 * 1024)); // no GC until EndNoGCRegion, so the cache can't be dropped
        try
        {
            InterfaceInjector.Inject<ReflectionCacheTarget, IReflectionCacheGreeter>();
            Assert.True(IsGreeter(new ReflectionCacheTarget()));
            Assert.False(typeof(ReflectionCacheTarget).GetInterfaces().Contains(typeof(IGreeter)));
        }
        finally
        {
            if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) GC.EndNoGCRegion();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Console.WriteLine($"      After a full GC, GetInterfaces() lists it: {typeof(ReflectionCacheTarget).GetInterfaces().Contains(typeof(IGreeter))}");
    }

    /// <summary>
    /// Optimized code compiled before the injection, where the JIT knows the exact type: it answers the cast while
    /// compiling and puts the answer into the code as a constant, which the injection can't change.
    /// <para>
    /// <see cref="KnownTypeIsGreeter"/> is compiled fully optimized at its first call (AggressiveOptimization skips the
    /// unoptimized tiers). Debug builds turn the JIT's optimizations off for the whole assembly, so there it only says so.
    /// Prints rather than asserts: whether the JIT folds the cast is up to the JIT.
    /// </para>
    /// </summary>
    public static void Probe_OptimizedCodeCompiledBeforeInjection()
    {
        if (typeof(CachingTests).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true)
        {
            Console.WriteLine("      Skipped: in a Debug build the JIT optimizes nothing. Run it with `dotnet run -c Release -- Caching`.");
            return;
        }

        bool before = KnownTypeIsGreeter(); // compiled now, before the injection
        InterfaceInjector.Inject<JitFoldTarget, IJitFoldGreeter>();
        bool after = KnownTypeIsGreeter();
        Console.WriteLine($"      `new JitFoldTarget() is IGreeter`, before: {before}, after: {after}" +
                          (after ? "" : " (the JIT compiled the answer into the code)"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsGreeter(object o) => o is IGreeter;

    /// The types are parameters here, so the JIT can't answer this while compiling and the runtime is really asked.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAssignable(Type iface, Type type) => iface.IsAssignableFrom(type);

    /// The JIT sees the exact type here, so optimized code can contain the answer as a constant.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static bool KnownTypeIsGreeter()
    {
        object o = new JitFoldTarget();
        return o is IGreeter;
    }
}
