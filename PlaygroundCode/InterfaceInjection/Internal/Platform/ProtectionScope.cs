namespace InterfaceInjection.Internal.Platform;

/// What <see cref="IPageProtection.MakeWritable"/> returns: disposing it puts the old protection back, if anything was changed.
internal sealed class ProtectionScope(Action? restore) : IDisposable
{
    /// For memory that was already writable: there is nothing to put back.
    public static readonly ProtectionScope Unchanged = new(null);

    private Action? _restore = restore;

    public void Dispose()
    {
        var restore = _restore;
        _restore = null; // restore only once, even if disposed twice
        restore?.Invoke();
    }
}
