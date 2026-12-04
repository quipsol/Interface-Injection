using System.Runtime.InteropServices;

namespace InterfaceInjection.Internal.Platform;

/// <summary>
/// The operating-system-specific part of writing into the runtime's memory: making sure the bytes
/// <see cref="MethodTablePatcher"/> is about to write are writable.
/// <para>
/// The backend only checks (and where it can, changes) the protection of the memory.
/// </para>
/// <para>
/// Rule for every backend: refuse rather than guess. If it can't tell for sure that the write is safe,
/// it throws <see cref="InjectionException"/> before anything is written. Writing to read-only memory
/// would crash the whole game, with no exception and nothing in the log.
/// </para>
/// </summary>
internal interface IPageProtection
{
    /// <summary>
    /// Makes the memory from <paramref name="address"/> to (<paramref name="address"/> + <paramref name="size"/>)
    /// writable until the returned scope is disposed.
    /// </summary>
    /// <returns>Dispose it right after the write: that puts the old protection back, if anything was changed.</returns>
    /// <exception cref="InjectionException">
    /// The memory is not writable and this backend can't (or won't) change that, or it can't tell. Nothing was written.
    /// </exception>
    IDisposable MakeWritable(IntPtr address, int size);

    /// <summary>
    /// The backend for the operating system this process runs on.<br/>
    /// Throws <see cref="PlatformNotSupportedException"/> for any unsupported OS, or if the backend can't be set up.
    /// </summary>
    static IPageProtection ForCurrentPlatform()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return new WindowsPageProtection();
            if (OperatingSystem.IsLinux()) return new LinuxPageProtection();
            if (OperatingSystem.IsMacOS()) return new MacPageProtection();
        }
        catch (Exception e) 
        { throw new PlatformNotSupportedException($"Could not set up the memory checks for {RuntimeInformation.OSDescription}: {e.Message}", e); }
        throw new PlatformNotSupportedException($"Unknown operating system ({RuntimeInformation.OSDescription}). Only Windows, Linux and macOS are supported.");
    }
}

public interface ITest<in T>{}
