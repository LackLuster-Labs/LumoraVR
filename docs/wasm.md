# How Loom runs on WebAssembly

Loom turns the nodes and wires in a graph into a set of instructions called a
WebAssembly (WASM) module. `LumoraWasm` runs those instructions inside the game.
You can write a node entirely in C#.

## What happens to Square?

Take the [Square node](writing-nodes.md) and wire its result to **Debug → Display**.

- Type `-3` into Square. The compiler can call `Run(-3)` once and put `9` straight
  into the display calculation. This is *constant folding*.
- Connect [Time → Delta Time](../LumoraCore/Source/Scripting/Nodes/Time/FrameDelta.cs)
  to Square instead. The frame duration can change. Each time the display asks for
  a value, the module calls the C# implementation of Square through an *import*.

An import is a function the game supplies to the module. This is also how Loom
gets at the world. For example, [Set Active](../LumoraCore/Source/Scripting/Nodes/World/Slots/SetSlotActive.cs)
uses the script's context to check the slot and request a write.

## Where the code runs

1. [ScriptCompiler](../LumoraScript/Source/Compiler/ScriptCompiler.cs) checks the
   wires and types, folds constants and writes the module. Events become functions
   the game can call. These entry points are called *exports*.
2. [WasmValidator](../LumoraWasm/Source/Compilation/WasmValidator.cs) checks the
   instructions and translates them into operations on numbered slots. A slot
   here holds a temporary value inside a function.
3. [ScriptInstance](../LumoraScript/Source/Runtime/ScriptInstance.cs) connects the
   imports and sets up the graph's state. Two copies of the same graph can share
   compiled code and still have different variables and timers.
4. When an event fires, [ScriptRunner](../LumoraCore/Source/Scripting/Runtime/ScriptRunner.cs)
   calls into the instance. [WasmExecutor](../LumoraWasm/Source/Runtime/WasmExecutor.cs)
   runs native code when the [just-in-time compiler](../LumoraWasm/Source/Compilation/WasmJit.cs)
   (JIT) has it ready. Otherwise the interpreter steps through the operations.
   This lets the same graph run on platforms where .NET can't generate native code.

## When to use `[Wasm]`

Start with a plain `Run` method. If the whole calculation matches one WASM
instruction, Loom can put that instruction directly in the graph.
[Multiply](../LumoraScript/Source/Nodes/Math/Multiply.cs) does this for two floats.

```csharp
[Wasm(WasmOp.F32Mul)]
public static float Run(float a = 1f, float b = 1f) => a * b;
```

`F32Mul` takes two inputs. Square has one, so the registry would reject that
attribute on Square. To emit the multiply directly, add `using Lumora.Wasm;`
at the top of `Square.cs` and replace its `Run` method with these two methods.

```csharp
[WasmBody(nameof(EmitSquare))]
public static float Run(float value) => value * value;

private static void EmitSquare(WasmBodyWriter w)
{
    w.In(0, 0).In(0, 0).Op(WasmOp.F32Mul).Out(0, 0);
}
```

`In(0, 0)` reads the first input's first number. Read it twice, multiply the
two copies and write the result to the first output. Keep `Run` and `EmitSquare`
in agreement. A literal input can exercise the C# version while a live wire
exercises the emitted instructions.

## Check a running graph

Open **Dev Tool → Create New → Wizards → Loom Diagnostic**. Under **Groups**,
select the graph and check **Runs as** to see which execution path this client
uses. **Fuel** counts work done by the graph. Use the time readings to see how
long that work took.
