// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Wasm;

namespace Lumora.Script;

// Each Build declares exactly one compiler-supported shape; arbitrary control flow or untracked memory cannot be lowered. - xlinka
public sealed class FlowBuilder
{
    internal readonly List<NodePort> Inputs = new();
    internal readonly List<NodePort> Outputs = new();
    internal readonly List<string> Exits = new();
    internal readonly List<string> Entries = new();
    internal FlowShape? Shape { get; private set; }

    // query floats a searching For Each can pass the host, enough for a box centre, size and rotation
    public const int MaxQueryLanes = 10;

    public FlowInput<T> Input<T>(string name)
    {
        Inputs.Add(new NodePort(NodePort.NormalizeName(name), ScriptTypes.Get(typeof(T)), null, hasDefault: false));
        return new FlowInput<T>(Inputs.Count - 1);
    }

    public FlowInput<T> Input<T>(string name, T defaultValue)
    {
        Inputs.Add(new NodePort(NodePort.NormalizeName(name), ScriptTypes.Get(typeof(T)), defaultValue, hasDefault: true));
        return new FlowInput<T>(Inputs.Count - 1);
    }

    public FlowInput<T> Setting<T>(string name)
    {
        Inputs.Add(new NodePort(NodePort.NormalizeName(name), ScriptTypes.Get(typeof(T)), null, hasDefault: false, isSetting: true));
        return new FlowInput<T>(Inputs.Count - 1);
    }

    // a setting a card placed now starts at newCards, a saved card with no value reads the type's default
    public FlowInput<T> Setting<T>(string name, T newCards)
    {
        Inputs.Add(new NodePort(NodePort.NormalizeName(name), ScriptTypes.Get(typeof(T)), null, hasDefault: false, isSetting: true) { NewCard = newCards });
        return new FlowInput<T>(Inputs.Count - 1);
    }

    // after a loop's shape, a "waits" setting: on, a turn that starts a Delay or an await holds the loop till it's done.
    // new cards have it on, a card saved before it existed runs its turns back to back like it always did -xlinka
    public void TurnsWait()
    {
        if (Shape == null || Shape.Kind is not (FlowShapeKind.Repeat or FlowShapeKind.Range or FlowShapeKind.While or FlowShapeKind.Each
                or FlowShapeKind.ListEach))
            throw new InvalidOperationException("only a loop's turns can wait");
        Shape.WaitInput = Setting("waits", true).Index;
    }

    // after a Stopwatch's shape, a "shared" setting: on, every machine reads the one stopwatch and it saves. new cards
    // have it on, a card saved before it existed keeps a stopwatch per machine
    public void Shares()
    {
        if (Shape?.Kind != FlowShapeKind.Stopwatch)
            throw new InvalidOperationException("only a Stopwatch is shared that way");
        Shape.ShareInput = Setting("shared", true).Index;
    }

    public FlowOutput<T> Output<T>(string name)
    {
        Outputs.Add(new NodePort(NodePort.NormalizeName(name), ScriptTypes.Get(typeof(T)), null, hasDefault: false));
        return new FlowOutput<T>(Outputs.Count - 1);
    }

    public FlowExit Out(string name)
    {
        Exits.Add(NodePort.NormalizeName(name));
        return new FlowExit(Exits.Count - 1);
    }

    // extra flow input for shapes that act differently per input. a node declaring none takes flow by "in"
    // keeping "in" as the first input keeps graphs saved before it had more opening
    public FlowEntry In(string name)
    {
        Entries.Add(NodePort.NormalizeName(name));
        return new FlowEntry(Entries.Count - 1);
    }

    // min and max length of a run of exits, whatever count the node declares
    public const int MinExits = 2;
    public const int MaxExits = 32;

    internal int? AskedExits { get; init; }

    // count passed to Outs, 0 until it's called
    internal int DeclaredExits { get; private set; }

    public FlowExit[] Outs(string name, int count)
    {
        if (DeclaredExits != 0)
            throw new InvalidOperationException("a flow node has one run of exits");
        if (count < MinExits || count > MaxExits)
            throw new ArgumentOutOfRangeException(nameof(count), $"a run of exits is {MinExits} to {MaxExits} long");
        DeclaredExits = count;
        var exits = new FlowExit[AskedExits ?? count];
        for (int i = 0; i < exits.Length; i++)
            exits[i] = Out(name + i.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return exits;
    }

    // index read when the node runs, 0 is the first exit, an index with no exit runs nothing
    public void Switch(FlowInput<int> index, FlowExit[] cases)
    {
        if (cases.Length == 0)
            throw new ArgumentException("a switch needs at least one exit");
        var exits = new int[cases.Length];
        for (int i = 0; i < cases.Length; i++)
            exits[i] = cases[i].Index;
        SetShape(new FlowShape(FlowShapeKind.Switch, index.Index, exits, -1));
    }

    public void Branch(FlowInput<bool> condition, FlowExit whenTrue, FlowExit whenFalse)
        => SetShape(new FlowShape(FlowShapeKind.Branch, condition.Index, new[] { whenTrue.Index, whenFalse.Index }, -1));

    // runs each exit's chain to its end, in order
    public void Sequence(params FlowExit[] steps)
    {
        if (steps.Length == 0)
            throw new ArgumentException("a sequence needs at least one step");
        var exits = new int[steps.Length];
        for (int i = 0; i < steps.Length; i++)
            exits[i] = steps[i].Index;
        SetShape(new FlowShape(FlowShapeKind.Sequence, -1, exits, -1));
    }

    // same but a step starts only once the last one is done, its Delays and awaits too. one that cant wait is a Sequence
    public void WaitingSequence(params FlowExit[] steps)
    {
        if (steps.Length == 0)
            throw new ArgumentException("a sequence needs at least one step");
        var exits = new int[steps.Length];
        for (int i = 0; i < steps.Length; i++)
            exits[i] = steps[i].Index;
        SetShape(new FlowShape(FlowShapeKind.Sequence, -1, exits, -1) { Waits = true });
    }

    // count is read once on entry
    public void Repeat(FlowInput<int> count, FlowExit body, FlowOutput<int> index, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Repeat, count.Index, new[] { body.Index, completed.Index }, index.Index));

    // same, but index counts down from count - 1 to 0 when reverse is true. reverse is read once with count
    public void Repeat(FlowInput<int> count, FlowInput<bool> reverse, FlowExit body, FlowOutput<int> index, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Repeat, count.Index, new[] { body.Index, completed.Index }, index.Index)
        {
            Reverse = reverse.Index,
        });

    // start to end inclusive by step. a step pointing away from end, or 0, runs nothing. all three read once on entry
    public void Range(FlowInput<int> start, FlowInput<int> end, FlowInput<int> step, FlowExit body, FlowOutput<int> index,
        FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Range, -1, new[] { body.Index, completed.Index }, index.Index)
        {
            Start = start.Index,
            End = end.Index,
            Step = step.Index,
        });

    // count taken on entry, an item removed meanwhile reads as the type's default
    public void ListEach<TItem>(FlowInput<ScriptList<TItem>> list, FlowExit body, FlowOutput<TItem> item, FlowOutput<int> index,
        FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.ListEach, list.Index, new[] { body.Index, completed.Index }, index.Index, item.Index));

    // same, last item first when reverse is true, index still the item's place. reverse is read once with the count
    public void ListEach<TItem>(FlowInput<ScriptList<TItem>> list, FlowInput<bool> reverse, FlowExit body, FlowOutput<TItem> item,
        FlowOutput<int> index, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.ListEach, list.Index, new[] { body.Index, completed.Index }, index.Index, item.Index)
        {
            Reverse = reverse.Index,
        });

    // ends this chain here and runs then as its own call seconds later. event data and the outputs of actions and flow
    // nodes made before the wait cross it, each flow its own. reads are made again after it
    public void Delay(FlowInput<float> seconds, FlowExit then)
        => SetShape(new FlowShape(FlowShapeKind.Delay, seconds.Index, new[] { then.Index }, -1));

    // condition reread before every turn. fuel is what stops one that never goes false
    public void While(FlowInput<bool> condition, FlowExit body, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.While, condition.Index, new[] { body.Index, completed.Index }, -1));

    // one turn per item the host lists for source. count taken on entry
    public void Each<TItem>(EachSource source, FlowExit body, FlowOutput<TItem> item, FlowOutput<int> index, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Each, -1, new[] { body.Index, completed.Index }, index.Index, item.Index, source));

    public void Each<TItem, TOf>(EachSource source, FlowInput<TOf> of, FlowExit body, FlowOutput<TItem> item, FlowOutput<int> index,
        FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Each, of.Index, new[] { body.Index, completed.Index }, index.Index, item.Index, source));

    // same, last item first when reverse is true, index still the item's place. reverse is read once with the count
    public void Each<TItem, TOf>(EachSource source, FlowInput<TOf> of, FlowInput<bool> reverse, FlowExit body, FlowOutput<TItem> item,
        FlowOutput<int> index, FlowExit completed)
        => SetShape(new FlowShape(FlowShapeKind.Each, of.Index, new[] { body.Index, completed.Index }, index.Index, item.Index, source)
        {
            Reverse = reverse.Index,
        });

    // host searches once on entry with the query inputs' floats in order, the loop walks the result
    public void Query<TItem, TA, TB>(EachSource source, FlowInput<TA> a, FlowInput<TB> b, FlowExit body, FlowOutput<TItem> item,
        FlowOutput<int> index, FlowExit completed)
        => Query(source, new[] { a.Index, b.Index }, body, item.Index, index, completed);

    public void Query<TItem, TA, TB, TC>(EachSource source, FlowInput<TA> a, FlowInput<TB> b, FlowInput<TC> c, FlowExit body,
        FlowOutput<TItem> item, FlowOutput<int> index, FlowExit completed)
        => Query(source, new[] { a.Index, b.Index, c.Index }, body, item.Index, index, completed);

    private void Query(EachSource source, int[] query, FlowExit body, int item, FlowOutput<int> index, FlowExit completed)
    {
        int lanes = 0;
        foreach (int input in query)
        {
            var port = Inputs[input];
            foreach (var lane in port.Type.Lanes)
            {
                if (lane != WasmValueType.F32)
                    throw new InvalidOperationException($"a search hands its host floats only; '{port.Name}' is {port.Type.Name}");
            }
            lanes += port.Type.LaneCount;
        }
        if (lanes > MaxQueryLanes)
            throw new InvalidOperationException($"a search hands its host at most {MaxQueryLanes} floats");
        SetShape(new FlowShape(FlowShapeKind.Each, -1, new[] { body.Index, completed.Index }, index.Index, item, source, query));
    }

    // enter with this nodes inputs, body to its end, leave, then next
    // a faulting body skips leave, the host closes whatever the call left open when it ends
    public void Scope(string enter, string leave, FlowExit body, FlowExit next)
        => SetShape(new FlowShape(FlowShapeKind.Scope, -1, new[] { body.Index, next.Index }, -1) { Enter = enter, Leave = leave });

    // next runs on the first arrival after the script starts, never again
    public void Once(FlowExit next)
        => SetShape(new FlowShape(FlowShapeKind.Once, -1, new[] { next.Index }, -1));

    // reset lets the next arrival through again and nothing leaves a reset. shared means one bool every machine reads and
    // writes, kept with the object and saved with it
    public void Once(FlowEntry run, FlowEntry reset, FlowExit next, bool shared = false)
        => SetShape(new FlowShape(FlowShapeKind.Once, -1, new[] { next.Index }, -1)
        {
            EntryExits = Entered(run, reset, new[] { next.Index }, Array.Empty<int>()),
            Shared = shared,
        });

    // state is the turn the last run left, readable in any flow, watchers and drives too
    public void Toggle(FlowExit on, FlowExit off, FlowOutput<bool> state, bool shared = false)
        => SetShape(new FlowShape(FlowShapeKind.Toggle, -1, new[] { on.Index, off.Index }, state.Index) { Shared = shared });

    // bool, false until set. set makes it true and runs onSet, reset makes it false and runs onReset, whatever the
    // old value
    // state is readable in any flow and in drives
    public void Latch(FlowEntry set, FlowEntry reset, FlowExit onSet, FlowExit onReset, FlowOutput<bool> state, bool shared = false)
        => SetShape(new FlowShape(FlowShapeKind.Latch, -1, new[] { onSet.Index, onReset.Index }, state.Index)
        {
            EntryExits = Entered(set, reset, new[] { onSet.Index }, new[] { onReset.Index }),
            Shared = shared,
        });

    // a shape's inputs are all its node's inputs, in declared order
    private int[][] Entered(FlowEntry first, FlowEntry second, int[] firstExits, int[] secondExits)
        => Entered(new[] { first, second }, new[] { firstExits, secondExits });

    private int[][] Entered(FlowEntry[] entries, int[][] exits)
    {
        bool inOrder = Entries.Count == entries.Length;
        for (int i = 0; inOrder && i < entries.Length; i++)
            inOrder = entries[i].Index == i;
        if (!inOrder)
            throw new InvalidOperationException("a shape takes every flow input its node declares, in the order it declares them");
        return exits;
    }

    // by the world clock, first arrival in a frame goes to next, any more that frame end there
    public void OncePerFrame(FlowExit next)
        => SetShape(new FlowShape(FlowShapeKind.Cooldown, -1, new[] { next.Index }, -1) { PerFrame = true });

    // then runs that many frames on, the next frame for anything below one
    public void DelayFrames(FlowInput<int> frames, FlowExit then)
        => SetShape(new FlowShape(FlowShapeKind.Delay, frames.Index, new[] { then.Index }, -1) { InFrames = true });

    public void PickRandom(FlowExit[] exits)
    {
        if (exits.Length == 0)
            throw new ArgumentException("a random pick needs at least one exit");
        var picks = new int[exits.Length];
        for (int i = 0; i < exits.Length; i++)
            picks[i] = exits[i].Index;
        SetShape(new FlowShape(FlowShapeKind.Switch, -1, picks, -1) { Random = true });
    }

    // times by the world clock while running. start runs on from where it stopped, stop holds it, reset puts it back to 0
    // and if running carries on from now. each runs its own exit whatever it was doing. time and running read it anywhere,
    // drives included
    public void Stopwatch(FlowEntry start, FlowEntry stop, FlowEntry reset, FlowExit onStart, FlowExit onStop, FlowExit onReset,
        FlowOutput<float> time, FlowOutput<bool> running)
        => SetShape(new FlowShape(FlowShapeKind.Stopwatch, -1, new[] { onStart.Index, onStop.Index, onReset.Index }, time.Index, running.Index)
        {
            EntryExits = Entered(new[] { start, stop, reset }, new[] { new[] { onStart.Index }, new[] { onStop.Index }, new[] { onReset.Index } }),
        });

    // next at most once per seconds by the world clock, sooner arrivals run cooling
    public void Cooldown(FlowInput<float> seconds, FlowExit next, FlowExit cooling)
        => SetShape(new FlowShape(FlowShapeKind.Cooldown, seconds.Index, new[] { next.Index, cooling.Index }, -1));

    public void Change<T>(FlowInput<T> value, FlowOutput<T> change, FlowExit next, string helper, bool previousFirst)
        => SetShape(new FlowShape(FlowShapeKind.Change, value.Index, new[] { next.Index }, change.Index)
        {
            Helper = helper,
            PreviousFirst = previousFirst,
        });

    // changed if value differs from the last pass, else same. previous is the last pass's value
    // first pass only stores and runs same
    public void Watch<T>(FlowInput<T> value, FlowExit changed, FlowExit same, FlowOutput<T> previous)
        => SetShape(new FlowShape(FlowShapeKind.Watch, value.Index, new[] { changed.Index, same.Index }, previous.Index));

    // helper takes position, target, speed * speedScale, seconds since last move and gives the new position
    // two stages = a hidden middle follows value, the result follows the middle. no double move in one frame
    public void Follow<T>(FlowInput<T> value, FlowInput<float> speed, FlowOutput<T> result, string helper, int stages = 1,
        float speedScale = 1f)
    {
        if (stages is < 1 or > 2)
            throw new ArgumentOutOfRangeException(nameof(stages), "a follow eases in one stage or two");
        SetShape(new FlowShape(FlowShapeKind.Follow, value.Index, Array.Empty<int>(), result.Index)
        {
            Speed = speed.Index,
            Helper = helper,
            Stages = stages,
            SpeedScale = speedScale,
        });
    }

    public void FrameDelta<T>(FlowInput<T> value, FlowOutput<T> delta, string helper, bool previousFirst)
        => SetShape(new FlowShape(FlowShapeKind.FrameDelta, value.Index, Array.Empty<int>(), delta.Index)
        {
            Helper = helper,
            PreviousFirst = previousFirst,
        });

    // holds target's field at value on every machine, every frame the script runs
    public void Drive<TField, T>(FlowInput<TField> target, FlowInput<T> value)
        => SetShape(new FlowShape(FlowShapeKind.Drive, value.Index, Array.Empty<int>(), -1) { Target = target.Index });

    // only holds the field while on is true, releases it while false
    public void Drive<TField, T>(FlowInput<TField> target, FlowInput<T> value, FlowInput<bool> on)
        => SetShape(new FlowShape(FlowShapeKind.Drive, value.Index, Array.Empty<int>(), -1) { Target = target.Index, Switch = on.Index });

    public void Drive<TField, T, TCount>(FlowInput<TField> target, FlowInput<T> value, FlowInput<bool> on, FlowInput<TField> heard,
        FlowInput<TCount> heardCount)
        => SetShape(new FlowShape(FlowShapeKind.Drive, value.Index, Array.Empty<int>(), -1)
        {
            Target = target.Index,
            Switch = on.Index,
            Heard = heard.Index,
            HeardCount = heardCount.Index,
        });

    private void SetShape(FlowShape shape)
    {
        if (Shape != null)
            throw new InvalidOperationException("a flow node has exactly one shape");
        Shape = shape;
    }
}
