# Writing a component

Add a click counter to a button. Each press adds one to `Count`, which you can
read and reset in the Inspector.

Create `LumoraCore/Source/Components/Utility/Buttons/ClickCounter.cs`.

```csharp
namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Buttons")]
public sealed class ClickCounter : ButtonAction
{
    public readonly Sync<int> Count;

    public ClickCounter()
    {
        Count = new Sync<int>(this, 0);
    }

    protected override void Pressed(User? actor)
    {
        if (Count.CanWrite)
            Count.Value++;
    }
}
```

[ButtonAction](../LumoraCore/Source/Components/Utility/Buttons/ButtonAction.cs)
is a component that calls `Pressed` when a button on the same slot receives a press.
The constructor gives the counter a starting value of zero. `Sync<int>` makes
the count editable in the Inspector and shares it with other clients.

## Try it

1. [Build the client](building.md#build-and-run) and restart it.
2. Inspect a button you made. Select the slot that holds the
   [Button](../LumoraCore/Source/UI/Helio/Controls/Button.cs) component.
3. Choose **Add Component → Utility → Buttons → ClickCounter**.
4. Press the button twice. `Count` should read `2`. Set it to `0` in the
   Inspector and press again. It should read `1`.

If the count stays at zero, check that you attached the counter to the button
itself. The text label often lives on a child slot.
