namespace InterfaceInjection.Tests.Groups;

/// Different kinds of interfaces and targets: inherited interfaces, default-only, generic.
[TestGroup]
public static class InterfaceShapeTests
{
    // ---- interface inheritance ----

    public interface IGreeterEx : IGreeter
    {
        string Farewell();
    }

    public sealed class ExTarget;

    public interface IExTargetGreeter : IGreeterEx
    {
        string IGreeter.Greet(string name) => "ex " + name;
        int IGreeter.Count => 2;
        string IGreeterEx.Farewell() => "bye";
    }

    // ---- interface whose members all have defaults ----

    public sealed class DefaultOnlyTarget;

    // ---- generic interface / generic target ----

    public sealed class ValueTarget
    {
        public int Number = 99;
    }

    public interface IValueTargetValue : IValue<int>
    {
        int IValue<int>.Value => ((ValueTarget)(object)this).Number;
    }

    public class GenericTarget<T>
    {
        public T? Item;
    }

    public interface IGenericTargetValue : IValue<string>
    {
        string IValue<string>.Value => ((GenericTarget<string>)(object)this).Item ?? "null";
    }

    public static void InterfaceInheritance_AllBaseInterfacesAreAdded()
    {
        var injection = InterfaceInjector.Inject<ExTarget, IExTargetGreeter>();
        object target = Opaque.Of(new ExTarget());

        Assert.Equal(3, injection.Interfaces.Count); // IExTargetGreeter, IGreeterEx, IGreeter
        Assert.Equal("ex z", ((IGreeter)target).Greet("z"));
        Assert.Equal("bye", ((IGreeterEx)target).Farewell());
    }

    public static void DefaultOnlyInterface_CanBeInjectedDirectly()
    {
        InterfaceInjector.Inject<DefaultOnlyTarget, IHasDefault>();
        Assert.Equal(42, ((IHasDefault)Opaque.Of(new DefaultOnlyTarget())).Answer());
    }

    public static void GenericInterface()
    {
        InterfaceInjector.Inject<ValueTarget, IValueTargetValue>();
        Assert.Equal(99, ((IValue<int>)Opaque.Of(new ValueTarget())).Value);
        Assert.False(Opaque.Of(new ValueTarget()) is IValue<long>);
    }

    public static void ClosedGenericTarget_OnlyThatInstantiation()
    {
        InterfaceInjector.Inject<GenericTarget<string>, IGenericTargetValue>();
        Assert.Equal("item", ((IValue<string>)Opaque.Of(new GenericTarget<string> { Item = "item" })).Value);
        Assert.False(Opaque.Of(new GenericTarget<object>()) is IValue<string>);

        Assert.Throws<InjectionException>(() => InterfaceInjector.Inject(typeof(GenericTarget<>), typeof(IGenericTargetValue)));
    }
}
