using System.Reflection;
using System.Runtime.InteropServices;
using InterfaceInjection.Internal;

namespace InterfaceInjection.Tests;

/// <summary>
/// Minimal test runner. Every class marked <see cref="TestGroupAttribute"/> is a group, and every public static
/// parameterless method of a group is a test. Groups run by <see cref="TestGroupAttribute.Order"/>, then by name;
/// the tests of a group run in declaration order.
/// <para>
/// Everything runs once, in one process. Injections are global and cannot be undone, so each group defines its own
/// target classes. Groups must not depend on each other; tests inside a group may depend on the ones before them.
/// </para>
/// Run all groups with <c>dotnet run</c>, or some with <c>dotnet run -- Hierarchy Caching</c> (group names, start is enough).
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.WriteLine($"Runtime {Environment.Version}, {RuntimeInformation.ProcessArchitecture}, {RuntimeInformation.OSDescription}");
        InjectionLog.Info = m => Console.WriteLine("      log: " + m);
        InjectionLog.Warn = m => Console.WriteLine("      log WARN: " + m);
        InjectionLog.Error = m => Console.WriteLine("      log ERROR: " + m);

        // Normally done by the first injection. Done here so every group can rely on it
        // (MethodTablePatcher.Protection is set), and so an unsupported runtime stops the run with the reason.
        try { MethodTablePatcher.EnsureSupported(); }
        catch (NotSupportedException e)
        {
            Console.WriteLine($"Not supported here: {e.Message}");
            return 1;
        }

        var groups = typeof(Program).Assembly.GetTypes()
            .Select(type => (Type: type, Attribute: type.GetCustomAttribute<TestGroupAttribute>()))
            .Where(group => group.Attribute != null)
            .Where(group => args.Length == 0 || args.Any(arg => group.Type.Name.StartsWith(arg, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(group => group.Attribute!.Order)
            .ThenBy(group => group.Type.Name, StringComparer.Ordinal)
            .Select(group => group.Type)
            .ToArray();

        if (groups.Length == 0)
        {
            Console.WriteLine($"No test group matches {string.Join(", ", args)}.");
            return 1;
        }

        var failed = 0;
        var passed = 0;
        foreach (var group in groups)
        {
            Console.WriteLine();
            Console.WriteLine(group.Name);

            var tests = group
                .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.GetParameters().Length == 0)
                .OrderBy(m => m.MetadataToken);

            foreach (var test in tests)
            {
                Console.WriteLine($"  - {test.Name}");
                try
                {
                    test.Invoke(null, null);
                    passed++;
                }
                catch (TargetInvocationException e)
                {
                    failed++;
                    Console.WriteLine($"    FAIL: {e.InnerException}");
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine(failed == 0 ? $"All {passed} tests passed." : $"{failed} failed, {passed} passed.");
        return failed == 0 ? 0 : 1;
    }
}

/// Marks a static class as a test group (see <see cref="Program"/>).
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class TestGroupAttribute : Attribute
{
    /// Groups run in ascending order, then by name. Default 0.
    public int Order { get; set; }
}
