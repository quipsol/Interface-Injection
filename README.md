# Interface-Injector

Allows you to add interfaces to any class at runtime.

Created for modding the game Slay the Spire 2, but works with any program.

## Example injection

The mod IntoTheSpireverse has an interface they use for calling hooks to draw cards.

This is only used in the mod for their custom Card pile, so we first create a singleton to invoke it to draw from the normal Draw pile:

```csharp
public class DrawManager() : CustomSingletonModel(HookType.Combat)
{
    const int BASE_DRAW_COUNT = 0;
    public override async Task BeforeHandDraw(Player player, PlayerChoiceContext choiceContext, ICombatState combatState)
    {
        var drawAmount = Hook.ModifyStartOfTurnDrawFromPile(combatState, player, PileType.Draw, BASE_DRAW_COUNT, out var modifiers);
        await Hook.AfterModifyingStartOfTurnDrawFromPile(combatState, modifiers);
        await CardPileCmd.Draw(choiceContext, drawAmount, player);
    }
}
```

Next we want to do the following:<br/>
Inject their interface into every single `RelicModel` in the game.
To properly do this we also need to define what will happen if a method from the interface is called on them.

`IDrawFromPileModifier` is the interface defined by the `IntoTheSpireverse` mod.</br>
`IInjectInto<T>` is the injection interface used by this project. Through it we define our target class.
The `IInjectInto<T>` interface also provides us with the `Self` property which is the instance of the class we inject. Here, `Self` is the `RelicModel` the method got called on.


```csharp
public interface IRelicCardDraw : IInjectInto<RelicModel>, IDrawFromPileModifier
{
    decimal IDrawFromPileModifier.ModifyStartOfTurnDrawFromPile(PileType pileType, Player player, decimal originalCardCount)
    {
        if (player == Self.Owner && pileType == PileType.Draw)
            return originalCardCount + 1;
        return originalCardCount;
    }

    Task IDrawFromPileModifier.AfterModifyingStartOfTurnDrawFromPile(PileType pileType) => Task.CompletedTask;
}
```

To finish the injection we need to actually call the logic. To do so add this to your `Initialize` method:

```csharp
using InterfaceInjection;
//...
var assembly = Assembly.GetExecutingAssembly();
InterfaceInjector.InjectAll(assembly);
```

Now when you play the game, at the beginning of every turn you will draw 1 card for each Relic you have.