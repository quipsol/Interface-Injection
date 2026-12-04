using System.Runtime.CompilerServices;

namespace InterfaceInjection.Tests;

/// <summary>
/// Hides an object's exact type from the JIT. Every cast on a target in the tests goes through <see cref="Of"/>.
/// <para>
/// A test method is compiled before it runs, so before the injection it makes. With <c>new Target()</c> and a cast
/// in the same method, fully optimized code (e.g. with tiered compilation off) answers the cast while compiling,
/// from the map as it was then: an <c>is</c> becomes a constant <c>false</c>, and a cast that "must fail" becomes
/// the throw followed by a breakpoint instruction. Once the injection makes that cast succeed, the breakpoint is
/// reached and the process crashes. See <c>CachingTests.Probe_OptimizedCodeCompiledBeforeInjection</c>.
/// </para>
/// </summary>
internal static class Opaque
{
    /// Returns <paramref name="value"/> unchanged, but the caller's JIT only knows it is an object.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object Of(object value) => value;
}
