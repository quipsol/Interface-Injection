using InterfaceInjection.Internal.Platform;

namespace InterfaceInjection.Tests;

/// <summary>
/// Stands in for the OS backend: records every <see cref="MakeWritable"/> call, refuses the ones listed
/// (the way a backend that finds read-only memory would), and passes the rest on to the real backend.
/// </summary>
/// <param name="real">The backend to pass allowed calls on to.</param>
/// <param name="refuseCalls">Which calls to refuse, counting from 1.</param>
internal sealed class FakePageProtection(IPageProtection real, params int[] refuseCalls) : IPageProtection
{
    public List<(IntPtr Address, int Size)> Calls { get; } = [];

    /// How many of the allowed calls' scopes were disposed (each one should be, right after its write).
    public int Disposed { get; private set; }

    public IDisposable MakeWritable(IntPtr address, int size)
    {
        Calls.Add((address, size));
        if (refuseCalls.Contains(Calls.Count))
            throw new InjectionException($"Fake: refused write #{Calls.Count} at 0x{address:X}.");

        var scope = real.MakeWritable(address, size);
        return new ProtectionScope(() =>
        {
            scope.Dispose();
            Disposed++;
        });
    }
}
