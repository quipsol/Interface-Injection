// Interfaces standing in for the game's interfaces, used by several groups.
// Sharing them is safe: an injection changes the target class's interface map, never the interface.
// Target classes are never shared; each group defines its own.

namespace InterfaceInjection.Tests;

public interface IGreeter
{
    string Greet(string name);
    int Count { get; }
}

public interface IHasDefault
{
    int Answer() => 42;
}

public interface IValue<T>
{
    T Value { get; }
}
