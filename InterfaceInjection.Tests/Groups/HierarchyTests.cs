using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;

namespace InterfaceInjection.Tests.Groups;

/// Injecting into a non-sealed class: subclasses get the interfaces too, including ones loaded later.
[TestGroup]
public static class HierarchyTests
{
    public class BaseTarget
    {
        public virtual string Kind => "base";
    }

    public class SubTarget : BaseTarget
    {
        public override string Kind => "sub";
    }

    /// Implements IGreeter itself; its own implementation must win over the injected one.
    public class GenuineSubTarget : BaseTarget, IGreeter
    {
        public string Greet(string name) => "genuine " + name;
        public int Count => 3;
    }

    public interface IBaseTargetGreeter : IGreeter
    {
        string IGreeter.Greet(string name) => $"{((BaseTarget)this).Kind} {name}";
        int IGreeter.Count => 5;
    }

    public static void SubclassesArePatchedAndGenuineImplementationsWin()
    {
        var injection = InterfaceInjector.Inject<BaseTarget, IBaseTargetGreeter>();

        Assert.Equal("base x", ((IGreeter)Opaque.Of(new BaseTarget())).Greet("x"));
        Assert.Equal("sub x", ((IGreeter)Opaque.Of(new SubTarget())).Greet("x")); // injected default + virtual call
        Assert.Equal("genuine x", ((IGreeter)Opaque.Of(new GenuineSubTarget())).Greet("x"));
        Assert.Equal(3, ((IGreeter)Opaque.Of(new GenuineSubTarget())).Count);
        Assert.True(injection.PatchedTypes.Contains(typeof(SubTarget)));
    }

    /// Needs SubclassesArePatchedAndGenuineImplementationsWin to have injected into BaseTarget first.
    public static void SubclassInAssemblyLoadedLater()
    {
        // Built and loaded only now, after BaseTarget was injected.
        var lateType = LoadLateSubclassAssembly();
        object late = Activator.CreateInstance(lateType)!;

        Assert.True(late is IGreeter);
        Assert.Equal("base y", ((IGreeter)late).Greet("y"));
    }

    /// Emits and loads `public class LateSubTarget : BaseTarget` as a normal (non-dynamic) assembly,
    /// the way a mod is loaded from disk. The injector skips dynamic assemblies.
    private static Type LoadLateSubclassAssembly()
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName("LateSubclasses"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("LateSubclasses");
        var type = module.DefineType("LateSubTarget", TypeAttributes.Public | TypeAttributes.Class, typeof(BaseTarget));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        type.CreateType();

        using var stream = new MemoryStream();
        builder.Save(stream);
        stream.Position = 0;
        return AssemblyLoadContext.Default.LoadFromStream(stream).GetType("LateSubTarget", throwOnError: true)!;
    }
}
