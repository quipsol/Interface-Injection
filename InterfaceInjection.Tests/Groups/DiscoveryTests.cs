namespace InterfaceInjection.Tests.Groups;

/// <summary>
/// InjectAll finds the IInjectInto interfaces in an assembly.
/// <para>
/// Runs last: InjectAll scans the whole test assembly, not just this group, so it also injects every
/// other group's IInjectInto interfaces. Run earlier, it would inject them before their own tests do,
/// and those tests would still pass without testing what they claim to.
/// </para>
/// </summary>
[TestGroup(Order = int.MaxValue)]
public static class DiscoveryTests
{
    public sealed class DiscoveredTarget
    {
        public int Id = 12;
    }

    public interface IDiscoveredValue : IInjectInto<DiscoveredTarget>, IValue<int>
    {
        int IValue<int>.Value => Self.Id;
    }

    /// Complete, but does not extend IInjectInto, so InjectAll must leave it alone.
    public interface INotDiscovered : IValue<string>
    {
        string IValue<string>.Value => "not discovered";
    }

    public static void InjectAll_FindsIInjectIntoInterfaces()
    {
        var results = InterfaceInjector.InjectAll(typeof(DiscoveryTests).Assembly);

        Assert.True(results.Any(r => r.Target == typeof(DiscoveredTarget) && r.Interfaces.Count > 0));
        Assert.Equal(12, ((IValue<int>)Opaque.Of(new DiscoveredTarget())).Value);
        Assert.False(results.Any(r => r.Implementation == typeof(INotDiscovered)));
    }
}
