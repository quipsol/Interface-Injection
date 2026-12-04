namespace InterfaceInjection;

/// An injection was refused. Nothing was changed.
public sealed class InjectionException(string message) : Exception(message);
