# Writing a Loom node

Make a **Square** node with one input. Give it `4` and it returns `16`.

Create `LumoraScript/Source/Nodes/Math/Square.cs`. Keep one node per file.

```csharp
namespace Lumora.Script;

[Node("Math/Square", Description = "Multiplies a number by itself.")]
public sealed class Square : ValueNode
{
    public static float Run(float value) => value * value;
}
```

`Math/Square` puts the card in the **Math** category. Loom reads the ports from
`Run`. The argument gives you an input called `value` and the return value gives
you an output called `result`. Loom finds the class at startup.

## Try it

[Build the client](building.md#build-and-run) and restart it. Add **Math → Square**
in Loom and connect `result` to [Debug → Display](../LumoraScript/Source/Nodes/Debug/Display.cs).
Set `value` to `-3`. The display should read `9`.

For a node that takes several number types, see how [Abs](../LumoraScript/Source/Nodes/Math/Abs.cs)
defines a `Run` overload for each one.

[How Loom runs on WebAssembly](wasm.md) follows Square through the compiler
and explains why a breakpoint in `Run` might only fire once.
