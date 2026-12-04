namespace InterfaceInjection;

/// One call to <see cref="InterfaceInjector.Inject(Type, Type)"/>
public sealed class Injection
{
    /// The target and every subclass patched so far. Grows as assemblies with subclasses load.
    private readonly HashSet<Type> _patched = [];

    internal Injection(Type target, Type implementation, IReadOnlyList<Type> interfaces)
    {
        Target = target;
        Implementation = implementation;
        Interfaces = interfaces;
    }

    public Type Target { get; }
    public Type Implementation { get; }

    /// The interfaces the target did not have before: the implementation interface and what it extends.
    public IReadOnlyList<Type> Interfaces { get; }

    /// <inheritdoc cref="_patched"/>
    public IReadOnlyCollection<Type> PatchedTypes
    {
        get { lock (_patched) return _patched.ToArray(); }
    }

    internal void AddPatched(Type type)
    {
        lock (_patched) _patched.Add(type);
    }
}
