namespace InterfaceInjection;

/// <summary>
/// Base for an <i>implementation interface</i>: an interface that extends the interface(s) you want
/// to add to <typeparamref name="TTarget"/> and implements their members as default interface methods.
/// <code>
/// public interface IInflameChoosable : IInjectInto&lt;Inflame&gt;, KnowledgeDemon.IChoosable
/// {
///     Task KnowledgeDemon.IChoosable.OnChosen() => DoSomething(Self);
/// }
/// </code>
/// <see cref="InterfaceInjector.InjectAll"/> finds every such interface and injects it into
/// <typeparamref name="TTarget"/>. Extending this interface is optional: <see cref="InterfaceInjector.Inject"/>
/// accepts any implementation interface, this one just adds discovery and <see cref="Self"/>.
/// </summary>
/// <typeparam name="TTarget">The class that should gain the interfaces.</typeparam>
public interface IInjectInto<TTarget> where TTarget : class
{
    /// The instance the interface was called on, typed as the target class.
    protected TTarget Self => (TTarget)(object)this;
}
