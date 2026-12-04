using System.Runtime.CompilerServices;

namespace InterfaceInjection.Tests;

internal static class Assert
{
    public static void True(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new Exception($"Expected true: {expression}");
    }

    public static void False(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (condition) throw new Exception($"Expected false: {expression}");
    }

    public static void Equal<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string? expression = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{expression}: expected {expected}, got {actual}");
    }

    public static TException Throws<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException e) { return e; }
        catch (Exception e) { throw new Exception($"Expected {typeof(TException).Name}, got {e.GetType().Name}: {e.Message}"); }
        throw new Exception($"Expected {typeof(TException).Name}, nothing was thrown.");
    }
}
