namespace InterfaceInjection;

/// <summary>
/// I'm doing a mix of testing with IDE and the running game so here we are. <br/>
/// When the mod is loaded these are replaced with calls to the game's logger.
/// </summary>
public static class InjectionLog
{
    public const string PREFIX = "[InterfaceInjection] ";

    public static Action<string> Info { get; set; } = Console.WriteLine;
    public static Action<string> Warn { get; set; } = m => Console.WriteLine("WARN " + m);
    public static Action<string> Error { get; set; } = m => Console.Error.WriteLine("ERROR " + m);

    internal static void LogInfo(string message) => Info(PREFIX + message);
    internal static void LogWarn(string message) => Warn(PREFIX + message);
    internal static void LogError(string message) => Error(PREFIX + message);
}
