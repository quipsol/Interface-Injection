namespace InterfaceInjection.Tests.Groups;

/// What the injection changes in memory, as MethodTableInspector shows it.
[TestGroup]
public static class InspectorTests
{
    /// Genuinely implements IComparable, so the map has an original entry before ours.
    public sealed class InspectorTarget : IComparable
    {
        public int Number = 5;
        public int CompareTo(object? obj) => 0;
    }

    public interface IInspectorGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => name;
        int IGreeter.Count => ((InspectorTarget)(object)this).Number;
    }

    /// Prints the MethodTable before and after. Run the tests and read the output, or put a
    /// breakpoint here and paste the printed MethodTable address into the debugger's memory window.
    public static void Probe_BeforeAndAfter()
    {
        var instance = new InspectorTarget();
        Console.WriteLine(Indent(MethodTableInspector.Describe(instance)));

        InterfaceInjector.Inject<InspectorTarget, IInspectorGreeter>();
        Console.WriteLine(Indent(MethodTableInspector.Describe(typeof(InspectorTarget))));

        Assert.Equal(MethodTableInspector.GetMethodTable(typeof(InspectorTarget)), MethodTableInspector.GetMethodTable(instance));
    }

    private static string Indent(string text) => "      " + text.TrimEnd().Replace("\n", "\n      ");
}
