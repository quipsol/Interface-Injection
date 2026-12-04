using System.Reflection;
using System.Text;
using InterfaceInjection.Internal;

namespace InterfaceInjection;

/// <summary>
/// Makes an existing class implement interfaces it was not compiled with.
/// <para>
/// You write an <i>implementation interface</i>: an interface that extends the interface(s) to add
/// and implements their members as explicit default interface methods. Injecting it into a class
/// appends it (and everything it extends) to the class's runtime interface map.<br/>From then on:
/// </para>
/// <list type="bullet">
/// <item>casts work: <c>obj is IFoo</c>, <c>(IFoo)obj</c>, <c>as</c>, stores into <c>IFoo[]</c>;</item>
/// <item>calls work everywhere: the runtime finds your default implementation exactly like it does for
/// any other default interface method, so interface calls, delegates, reflection <c>Invoke</c> and
/// generic code all reach it. No call sites are patched.</item>
/// </list>
/// </summary>
public static class InterfaceInjector
{
    private static readonly object Lock = new(); // Since we are doing memory manipulation as part of this, locking everything.
    private static readonly List<Injection> InjectionList = [];
    private static bool _watchingAssemblyLoads;

    /// Every injection made so far.
    public static IReadOnlyList<Injection> Injections { get { lock (Lock) return InjectionList.ToArray(); } }

    /// <inheritdoc cref="Inject(Type, Type)"/>
    public static Injection Inject<TTarget, TImplementation>() where TTarget : class where TImplementation : class 
        => Inject(typeof(TTarget), typeof(TImplementation));

    /// <summary>
    /// Adds <paramref name="implementation"/> and every interface it extends to <paramref name="target"/>
    /// and to all of its subclasses (including ones in assemblies loaded later).
    /// <para>
    /// Call this early (a mod initializer is ideal), before any code has cast an instance of
    /// <paramref name="target"/> to one of the interfaces.
    /// </para>
    /// </summary>
    /// <param name="target">The class that should gain the interfaces.</param>
    /// <param name="implementation">
    /// An interface that extends the interfaces to add and implements every abstract member of them.
    /// </param>
    /// <exception cref="InjectionException">
    /// Bad arguments, or a member has no implementation. Nothing was changed.
    /// </exception>
    /// <exception cref="NotSupportedException">The runtime is not one this was written for. Nothing was changed.</exception>
    public static Injection Inject(Type target, Type implementation)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(implementation);
        CheckTarget(target);
        CheckImplementation(implementation);
        MethodTablePatcher.EnsureSupported();

        var interfaces = new[] { implementation }
            .Concat(implementation.GetInterfaces())
            .Where(i => !MethodTablePatcher.MapContains(target, i))
            .ToArray();
        var injection = new Injection(target, implementation, interfaces);

        if (interfaces.Length == 0)
        {
            InjectionLog.LogInfo($"{Format(target)} already implements {Format(implementation)}; nothing to do.");
            return injection;
        }

        // The target first: if this fails, nothing has been written.
        PatchType(injection, target, throwOnError: true);

        lock (Lock)
        {
            InjectionList.Add(injection);
            // Subclasses get their own interface map when they load, so they have to be patched too.
            // Start watching before scanning, so an assembly loading in between is not missed.
            if (!target.IsSealed && !_watchingAssemblyLoads)
            {
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
                _watchingAssemblyLoads = true;
            }
        }

        if (!target.IsSealed)
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                PatchSubclasses(injection, assembly);

        InjectionLog.LogInfo(
            $"Injected {Format(implementation)} into {Format(target)}" +
            (injection.PatchedTypes.Count > 1 ? $" and {injection.PatchedTypes.Count - 1} subclass(es)" : "") +
            $"; added {string.Join(", ", interfaces.Select(Format))}.");
        return injection;
    }

    /// <summary>
    /// Injects every interface in <paramref name="assembly"/> that extends <see cref="IInjectInto{TTarget}"/>
    /// into its <c>TTarget</c>. Failures are logged and skipped. Returns the injections that succeeded.
    /// </summary>
    public static IReadOnlyList<Injection> InjectAll(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        try { MethodTablePatcher.EnsureSupported(); }
        catch (NotSupportedException e)
        {
            InjectionLog.LogError($"Nothing injected from {assembly.GetName().Name}: {e.Message}");
            return [];
        }

        var results = new List<Injection>();

        foreach (var implementation in SafeGetTypes(assembly).Where(t => t is { IsInterface: true, ContainsGenericParameters: false }))
        {
            var targets = implementation.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IInjectInto<>))
                .Select(i => i.GetGenericArguments()[0]);

            foreach (var target in targets)
            {
                try { results.Add(Inject(target, implementation)); }
                catch (Exception e) when (e is InjectionException or NotSupportedException)
                {
                    InjectionLog.LogError($"Skipped {Format(implementation)} -> {Format(target)}: {e.Message}");
                }
                catch (Exception e)
                {
                    InjectionLog.LogError($"Skipped {Format(implementation)} -> {Format(target)}: {e}");
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Like <c>interface.IsAssignableFrom(type)</c>, but also sees injected interfaces.
    /// Use this instead of reflection (<c>GetInterfaces</c>, <c>IsAssignableFrom</c>), which may not.
    /// </summary>
    public static bool Implements(Type type, Type iface)
    {
        if (iface.IsAssignableFrom(type)) return true;
        if (!iface.IsInterface || !type.IsClass || type.ContainsGenericParameters) return false;
        try { return MethodTablePatcher.MapContains(type, iface); }
        catch (NotSupportedException) { return false; }
    }

    #region Patching
    
    /// Patches one type and checks that every added interface member resolves. Reverts on failure.
    private static bool PatchType(Injection injection, Type type, bool throwOnError)
    {
        var patch = MethodTablePatcher.Append(type, injection.Interfaces);
        if (patch == null)
        {
            // It already had all of them (a subclass that implements them itself, or patched already).
            injection.AddPatched(type);
            return true;
        }

        var missing = FindMissingMembers(type, patch.Added);
        if (missing.Count == 0)
        {
            injection.AddPatched(type);
            return true;
        }
        // uh oh something went wrong.
        MethodTablePatcher.Revert(patch);
        var message = $"{Format(injection.Implementation)} cannot be injected into {Format(type)}; " +
                      $"no implementation for: {string.Join(", ", missing)}. " +
                      $"Implement each as an explicit member of {Format(injection.Implementation)}, " +
                      "e.g. `ReturnType IFoo.Method(...) => ...;`.";
        if (throwOnError) throw new InjectionException(message);
        InjectionLog.LogError(message);
        return false;
    }

    /// Asks the runtime which method each interface member resolves to on <paramref name="type"/>.
    /// This is the same lookup interface calls use -> this is the authoritative check.
    private static List<string> FindMissingMembers(Type type, IEnumerable<Type> interfaces)
    {
        var missing = new List<string>();
        foreach (var iface in interfaces)
        {
            InterfaceMapping map;
            try { map = type.GetInterfaceMap(iface); }
            catch (Exception e)
            {
                // E.g. AmbiguousImplementationException when two injected interfaces both implement a member.
                missing.Add($"{Format(iface)} ({e.GetType().Name}: {e.Message})");
                continue;
            }

            for (var i = 0; i < map.InterfaceMethods.Length; i++)
                if (map.TargetMethods[i] == null && !map.InterfaceMethods[i].IsStatic)
                    missing.Add($"{Format(iface)}.{map.InterfaceMethods[i].Name}");
        }
        return missing;
    }

    private static void PatchSubclasses(Injection injection, Assembly assembly)
    {
        if (assembly.IsDynamic || (IsFrameworkAssembly(assembly) && assembly != injection.Target.Assembly)) return;

        foreach (var type in SafeGetTypes(assembly))
        {
            if (!type.IsSubclassOf(injection.Target)) continue;

            if (type.ContainsGenericParameters)
            {
                InjectionLog.LogWarn(
                    $"{Format(type)} derives from {Format(injection.Target)} but is generic; its instantiations " +
                    $"do not get {Format(injection.Implementation)}. Inject into each closed type you need.");
                continue;
            }

            try { PatchType(injection, type, throwOnError: false); }
            catch (Exception e)
            {
                InjectionLog.LogError($"Could not patch subclass {Format(type)}: {e.Message}");
            }
        }
    }

    private static void OnAssemblyLoad(object? sender, AssemblyLoadEventArgs args)
    {
        Injection[] injections;
        lock (Lock) injections = InjectionList.Where(i => !i.Target.IsSealed).ToArray();

        foreach (var injection in injections)
        {
            try { PatchSubclasses(injection, args.LoadedAssembly); }
            catch (Exception e)
            {
                InjectionLog.LogError($"Patching subclasses in {args.LoadedAssembly.GetName().Name} failed: {e}");
            }
        }
    }

    #endregion Patching
    
    
    #region Argument Checks

    private static void CheckTarget(Type target)
    {
        if (!target.IsClass || target.IsArray || target.IsPointer || target.IsByRef)
            throw new InjectionException($"Target {Format(target)} must be a class.");
        if (target.ContainsGenericParameters)
            throw new InjectionException($"Target {Format(target)} is an open generic type; inject into a closed type such as Foo<int>.");
        if (target.IsCOMObject)
            throw new InjectionException($"Target {Format(target)} is a COM type.");
    }

    private static void CheckImplementation(Type implementation)
    {
        if (!implementation.IsInterface)
            throw new InjectionException($"Implementation {Format(implementation)} must be an interface.");
        if (implementation.ContainsGenericParameters)
            throw new InjectionException($"Implementation {Format(implementation)} is an open generic interface.");

        foreach (var iface in implementation.GetInterfaces().Append(implementation))
        {
            var staticAbstract = iface
                .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(m => m.IsAbstract);
            if (staticAbstract != null)
                throw new InjectionException($"{Format(iface)} has a static abstract member ({staticAbstract.Name}); those cannot be injected.");
        }
    }
    
    #endregion Argument Checks
    
    
    #region Helpers

    private static bool IsFrameworkAssembly(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? "";
        return assembly == typeof(object).Assembly
               || name.StartsWith("System.", StringComparison.Ordinal)
               || name.StartsWith("Microsoft.", StringComparison.Ordinal)
               || name is "System" or "mscorlib" or "netstandard";
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null)!; }
        catch (Exception) { return Array.Empty<Type>(); }
    }

    // wish there was a better escape character for <> instead of doing the &lt; &gt;
    /// C#-style type name: KnowledgeDemon.IChoosable, IInjectInto&lt;Inflame&gt;.
    internal static string Format(Type type)
    {
        var sb = new StringBuilder();
        if (type is { IsNested: true, IsGenericParameter: false }) sb.Append(Format(type.DeclaringType!)).Append('.');
        var name = type.Name;
        var tick = name.IndexOf('`');
        sb.Append(tick < 0 ? name : name[..tick]);
        if (!type.IsGenericType) return sb.ToString();
        // Nested types repeat their declaring type's arguments. show only their own.
        var args = type.GetGenericArguments();
        var inherited = type.IsNested ? type.DeclaringType!.GetGenericArguments().Length : 0;
        if (args.Length > inherited)
            sb.Append('<').Append(string.Join(", ", args.Skip(inherited).Select(Format))).Append('>');
        return sb.ToString();
    }
    
    
    #endregion Helpers
}
