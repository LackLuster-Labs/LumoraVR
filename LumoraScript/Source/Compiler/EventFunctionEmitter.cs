// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Wasm;

namespace Lumora.Script;

// tree flow = structured code. any other flow = br_table dispatch loop with a continuation stack in linear memory
// a node reads only its own calls outputs, another events payload is a compile error. what a flow had before a Delay
// comes across as parameters of what runs after it
// a Functions last param is its stack start, one that waits returns nothing and takes its calls word last
// Displays fed by a calls data copy from locals at call end, nothing computed, so the call cant fail there -xlinka
internal sealed class EventFunctionEmitter
{
    private enum StateKind : byte { Pop, Run, SequenceStep, RepeatCheck, ScopeLeave }

    private readonly record struct State(StateKind Kind, ResolvedNode? Node, int Step);

    private readonly record struct Location(int[]? Locals, int[]? Globals, ConstantValue? Constant);

    private readonly WasmFunctionBuilder _f;
    private readonly ResolvedNode? _root;
    private readonly IReadOnlyList<ResolvedNode> _displays;
    private readonly Func<string, int> _stringGlobal;
    private readonly RuntimeImports _imports;
    private readonly Action<string?, string> _error;
    private readonly int[][] _payload;

    // per post-Delay function, the parameters holding each value its flow carried across the wait
    private readonly Dictionary<(ResolvedNode Node, int Output), int[]> _carried = new();

    private readonly int _answer;

    private readonly List<State> _states = new();
    private readonly Dictionary<ResolvedNode, int> _entry = new();
    private readonly Dictionary<ResolvedNode, int> _repeatCheck = new();
    private readonly Dictionary<ResolvedNode, int> _scopeLeave = new();
    private readonly Dictionary<(ResolvedNode, int), int> _sequenceStep = new();
    private readonly Dictionary<(ResolvedNode, int), int[]> _persistent = new();
    private readonly Dictionary<ResolvedNode, (int Counter, int Limit)> _repeatLocals = new();
    private readonly Dictionary<ResolvedNode, (int First, int Stride, int Wide)> _loopLocals = new();
    private readonly Dictionary<ResolvedNode, int> _scratch = new();
    private readonly Dictionary<ResolvedNode, int[][]> _memo = new();

    // held reads, whether this call read each one yet and what it read
    // per loop the state of each held read its turns can make, saved at loop start
    private readonly Dictionary<ResolvedNode, (int Read, int[][] Outputs)> _held = new();
    private readonly Dictionary<ResolvedNode, (int Read, int Saved)[]> _turnHolds = new();
    private readonly HashSet<ResolvedNode> _computing = new();

    // nodes compiled inline as structured code, and loop nodes whose bodies are
    private readonly HashSet<ResolvedNode> _inline = new();
    private readonly HashSet<ResolvedNode> _structuredLoops = new();

    // max structured nesting before the dispatch loop takes over. well inside the validator's block depth
    // and inside the dispatch loop's own blocks for a loop in a state
    private const int MaxTreeDepth = 256;
    private const int MaxLoopBodyDepth = 64;

    // open blocks, loops and ifs in the structured code, for branch depths
    private int _nest;

    private int _state;
    private int _sp;
    private int _pop;
    private int _loopDepth;
    private int _exitDepth;

    // flow runs as a dispatch loop, _sp is the top of this call's continuation stack
    private bool _dispatching;

    // Function body = param holding its continuation stack start. -1 otherwise, stack starts at the bottom
    private readonly int _base = -1;

    // param holding the word of the waiting Function call these flows run in, -1 if none. a waited on event's flow
    // reads it from the host into a local, the word of whoever set it off
    private int _word = -1;

    // what follows an action that waits takes whether the action failed after its outputs
    private readonly int _failedParam = -1;

    private readonly bool _resumes;

    // a waiting loop lowers to two functions of its own besides where it is reached, its turns and what follows it
    public enum Role : byte { Flow, Turn, Done }

    private readonly Role _role;

    // turn and done functions take what the loop carried, then a stack start and a word, the turn's own or the one
    // the loop was reached in. done takes the loop's outputs first like an answer -xlinka
    public EventFunctionEmitter(WasmFunctionBuilder function, ResolvedNode? root, Func<string, int> stringGlobal,
        RuntimeImports imports, Action<string?, string> error, IReadOnlyList<ResolvedNode> displays, int answer = 0, Role role = Role.Flow)
    {
        _f = function;
        _root = root;
        _stringGlobal = stringGlobal;
        _imports = imports;
        _error = error;
        _displays = displays;
        _answer = answer;
        _role = role;

        _resumes = root != null && ((root.IsAwait && answer > 0) || root.IsAsyncCall);
        bool carriesPayload = root != null && (root.Kind is NodeKind.Event or NodeKind.Function || _resumes || role == Role.Done);
        _payload = new int[carriesPayload ? root!.Overload.Outputs.Count : 0][];
        int parameter = 0;
        for (int i = 0; i < _payload.Length; i++)
        {
            var lanes = new int[root!.Overload.Outputs[i].Type.LaneCount];
            for (int l = 0; l < lanes.Length; l++)
                lanes[l] = parameter++;
            _payload[i] = lanes;
        }
        if (role == Role.Done && root!.Kind == NodeKind.Action)
            _failedParam = parameter++;
        if (root != null && (root.IsDelay || _resumes || role != Role.Flow))
        {
            foreach (var (from, output) in root.Carried)
            {
                var lanes = new int[from.Overload.Outputs[output].Type.LaneCount];
                for (int l = 0; l < lanes.Length; l++)
                    lanes[l] = parameter++;
                _carried[(from, output)] = lanes;
            }
        }
        if (root?.Kind == NodeKind.Function)
        {
            _base = parameter++;
            if (root.IsAsync)
                _word = parameter;
        }
        else if (role != Role.Flow)
        {
            _base = parameter++;
            _word = parameter;
        }
        else if (root != null && root.CarriesWord && (root.IsDelay || _resumes))
        {
            _word = parameter;
        }
    }

    public static void EmitDisplays(WasmFunctionBuilder function, IReadOnlyList<ResolvedNode> displays, Func<string, int> stringGlobal,
        RuntimeImports imports, Action<string?, string> error)
    {
        var emitter = new EventFunctionEmitter(function, null, stringGlobal, imports, error, Array.Empty<ResolvedNode>());
        foreach (var display in displays)
        {
            var value = emitter.Materialize(display, display.Kind == NodeKind.Drive ? display.Overload.Shape!.Input : 0);
            function.Mark(display.Tag);
            emitter.Store(value, display.Globals!);
            if (display.Kind == NodeKind.Drive && display.SwitchGlobal >= 0)
                emitter.Store(emitter.Materialize(display, display.Overload.Shape!.Switch), new[] { display.SwitchGlobal });
        }
    }

    public void Emit()
    {
        if (_role == Role.Turn)
        {
            EmitTurn();
            return;
        }
        if (_role == Role.Done && _root!.Kind == NodeKind.Action)
        {
            EmitAfterAction();
            return;
        }
        var root = _root!;
        if (root.Kind == NodeKind.Event && root.Overload.Definition.IsWaitedOn && _imports.Ambient >= 0)
        {
            _word = _f.AddLocal(WasmValueType.I32);
            _f.Call(_imports.Ambient).LocalSet(_word);
        }
        int rootExit = _role == Role.Done ? ScriptCompiler.DoneExit(root)
            : root.IsDelay ? root.Overload.Shape!.Exits[0] : root.IsAwait ? _answer : 0;
        ResolvedNode? first = rootExit < root.Exits.Length ? root.Exits[rootExit] : null;

        if (TreeFrom(first, MaxTreeDepth) is { } tree)
        {
            _inline.UnionWith(tree);
            _f.Mark(root.Tag);
            CheckFires();
            CheckBecomes();
            Trace(root, rootExit);
            KeepArguments();
            _nest = 0;
            int end = OpenBlock();
            Chain(first, end);
            Close();
            StoreDisplays();
            ReturnDefaults();
            return;
        }

        _state = _f.AddLocal(WasmValueType.I32);
        _sp = _f.AddLocal(WasmValueType.I32);
        _dispatching = true;

        _pop = AddState(StateKind.Pop, null, 0);
        PlanFrom(first);

        _f.Mark(root.Tag);
        CheckFires();
        CheckBecomes();
        Trace(root, rootExit);
        KeepArguments();
        if (_base >= 0)
            _f.LocalGet(_base).LocalSet(_sp);
        _f.I32Const(Target(first)).LocalSet(_state);
        Dispatch();
        StoreDisplays();
        ReturnDefaults();
    }

    // the planned states as one br_table loop from _state, falls out the bottom once the stack is back at its start
    private void Dispatch()
    {
        int count = _states.Count;
        _f.Block();
        _f.Loop();
        for (int i = 0; i < count; i++)
            _f.Block();

        var depths = new int[count];
        for (int i = 0; i < count; i++)
            depths[i] = i;
        _f.LocalGet(_state).BrTable(depths, count + 1);

        for (int i = 0; i < count; i++)
        {
            _f.End();
            _loopDepth = count - 1 - i;
            _exitDepth = count - i;
            _memo.Clear();
            EmitState(_states[i]);
        }

        _f.End();
        _f.End();
    }

    // one turn after another while none waits, a turn that leaves waits under way returns and the host runs this again
    // once they're done. each turn's number comes from the host so a run picks up where it stopped. what follows the
    // loop is its done function, called from here when the turns run out -xlinka
    private void EmitTurn()
    {
        var root = _root!;
        var shape = root.Overload.Shape!;
        bool steps = shape.Kind == FlowShapeKind.Sequence;
        bool counted = !steps && shape.Kind != FlowShapeKind.While;
        var entries = new List<ResolvedNode?>(ScriptCompiler.TurnEntries(root));
        _inline.Add(root);
        _f.Mark(root.Tag);
        int number = _f.AddLocal(WasmValueType.I32);
        if (counted)
            TakeSetup(root);
        var holds = SaveHolds(root);

        var tree = new HashSet<ResolvedNode>();
        foreach (var entry in entries)
        {
            if (TreeFrom(entry, MaxTreeDepth) is not { } part || part.Overlaps(tree))
            {
                tree = null;
                break;
            }
            tree.UnionWith(part);
        }

        _nest = 0;
        int done = OpenBlock();
        int turn = OpenLoop();
        if (tree != null)
        {
            _inline.UnionWith(tree);
            TurnStart(root, number, done, holds);
            int end = OpenBlock();
            if (steps)
                Steps(root, number, end);
            else
            {
                Trace(root, shape.Exits[0]);
                Chain(entries[0], end);
            }
            Close();
        }
        else
        {
            _state = _f.AddLocal(WasmValueType.I32);
            _sp = _f.AddLocal(WasmValueType.I32);
            _dispatching = true;
            _pop = AddState(StateKind.Pop, null, 0);
            foreach (var entry in entries)
                PlanFrom(entry);
            TurnStart(root, number, done, holds);
            _f.LocalGet(_base).LocalSet(_sp);
            if (steps)
            {
                _f.I32Const(_pop).LocalSet(_state);
                for (int i = 0; i < entries.Count; i++)
                {
                    _f.LocalGet(number).I32Const(i).Op(WasmOp.I32Eq);
                    _f.If();
                    Trace(root, shape.Exits[i]);
                    _f.I32Const(Target(entries[i])).LocalSet(_state);
                    _f.End();
                }
            }
            else
            {
                Trace(root, shape.Exits[0]);
                _f.I32Const(Target(entries[0])).LocalSet(_state);
            }
            int nest = _nest;
            Dispatch();
            _nest = nest;
        }
        _memo.Clear();
        _f.Mark(root.Tag);
        _f.LocalGet(_word).Call(_imports.LoopPark);
        ReturnIf();
        BranchTo(turn);
        Close();
        Close();
        _memo.Clear();
        TurnsDone(root, counted);
        StoreDisplays();
    }

    // loop's limit and what it walks, kept by the host since the loop was reached
    private void TakeSetup(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var (_, limit) = RepeatLocals(node);
        _f.LocalGet(_word).I32Const(0).Call(_imports.LoopInt).LocalSet(limit);
        if (shape.Kind == FlowShapeKind.Range || Reversing(node))
        {
            var (first, stride, _) = LoopLocals(node);
            _f.LocalGet(_word).I32Const(1).Call(_imports.LoopInt).LocalSet(first);
            _f.LocalGet(_word).I32Const(2).Call(_imports.LoopInt).LocalSet(stride);
        }
        if (shape.Kind is FlowShapeKind.Each or FlowShapeKind.ListEach)
            _f.LocalGet(_word).Call(_imports.LoopOf).LocalSet(Scratch(node, WasmValueType.I32));
    }

    // the turn's number from the host, -1 = no turns left, below that = stopped, a Return ended the Function it ran in
    private void TurnStart(ResolvedNode node, int number, int done, (int Read, int Saved)[] holds)
    {
        var shape = node.Overload.Shape!;
        _f.Mark(node.Tag);
        _f.LocalGet(_word).Call(_imports.LoopTurn).LocalTee(number);
        _f.I32Const(-1).Op(WasmOp.I32Eq).BrIf(_nest - 1 - done);
        _f.LocalGet(number).I32Const(0).Op(WasmOp.I32LtS);
        ReturnIf();
        RestoreHolds(holds);
        _memo.Clear();
        if (shape.Kind == FlowShapeKind.While)
        {
            var condition = Materialize(node, shape.Input);
            _f.Mark(node.Tag);
            Load(condition);
            _f.Op(WasmOp.I32Eqz).BrIf(_nest - 1 - done);
            return;
        }
        if (shape.Kind == FlowShapeKind.Sequence)
            return;
        _f.LocalGet(number).LocalSet(RepeatLocals(node).Counter);
        Turn(node);
    }

    // returns when the bool on the stack is set, what a Display shows from this flow kept first
    private void ReturnIf()
    {
        _f.If();
        StoreDisplays();
        _f.Return();
        _f.End();
    }

    // the step whose number this turn has, the last step is the done function's
    private void Steps(ResolvedNode node, int number, int label)
    {
        var exits = node.Overload.Shape!.Exits;
        int count = exits.Length - 1;
        for (int i = 0; i <= count; i++)
            OpenBlock();
        var depths = new int[count];
        for (int i = 0; i < count; i++)
            depths[i] = i;
        _f.LocalGet(number);
        _f.BrTable(depths, count);
        for (int i = 0; i < count; i++)
        {
            Close();
            Trace(node, exits[i]);
            Chain(node.Exits[exits[i]], label);
        }
        Close();
        BranchTo(label);
    }

    // the loop's outputs as its last turn left them go to the done function with everything carried, in the word the
    // loop was reached in, then the loop ends and whatever waited on it hears
    private void TurnsDone(ResolvedNode node, bool counted)
    {
        if (counted && node.Overload.Outputs.Count > 0)
        {
            var (counter, limit) = RepeatLocals(node);
            _f.LocalGet(limit).I32Const(0).Op(WasmOp.I32GtS);
            _f.If();
            _f.LocalGet(limit).I32Const(1).Op(WasmOp.I32Sub).LocalSet(counter);
            Turn(node);
            _f.End();
        }
        _f.Mark(node.Tag);
        for (int o = 0; o < node.Overload.Outputs.Count; o++)
        {
            foreach (int lane in Persistent(node, o))
                _f.LocalGet(lane);
        }
        foreach (var carried in node.Carried)
        {
            foreach (int lane in _carried[carried])
                _f.LocalGet(lane);
        }
        _f.LocalGet(_base);
        _f.LocalGet(_word).Call(_imports.LoopParent);
        _f.Call(node.DoneFunctionIndex);
        _f.LocalGet(_word).Call(_imports.LoopClose);
    }

    // a loop whose turns wait, opened under this flow's word with what its turns and done flow carry kept by the host,
    // then its first turns run right here. the flow it was reached in carries on as if it had waited
    private void ArmLoop(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        bool steps = shape.Kind == FlowShapeKind.Sequence;
        bool counted = !steps && shape.Kind != FlowShapeKind.While;
        if (counted)
            EnterCounted(node);
        var carried = new Location[node.Carried.Count];
        for (int i = 0; i < carried.Length; i++)
        {
            var (from, output) = node.Carried[i];
            if (Supply(from, output) is { } value)
            {
                carried[i] = value;
                continue;
            }
            _error(node.Id, from.Kind == NodeKind.Event
                ? $"carries {from.Id}'s event data into its turns, but {_root?.Id}'s flow reaches it too and has none; give that flow a loop of its own"
                : $"carries {from.Id}'s output into its turns, but {_root?.Id}'s flow reaches it without running {from.Id}");
            carried[i] = new Location(null, null, ConstantValue.Default(from.Overload.Outputs[output].Type));
        }
        int word = _f.AddLocal(WasmValueType.I32);
        _f.Mark(node.Tag);
        _f.I32Const(node.LoopIndex);
        LoadWord();
        if (counted)
            _f.LocalGet(RepeatLocals(node).Limit);
        else
            _f.I32Const(steps ? shape.Exits.Length - 1 : int.MaxValue);
        if (shape.Kind == FlowShapeKind.Range || Reversing(node))
        {
            var (first, stride, _) = LoopLocals(node);
            _f.LocalGet(first);
            if (shape.Kind == FlowShapeKind.Range)
                _f.LocalGet(stride);
            else
                _f.I32Const(0);
        }
        else
        {
            _f.I32Const(0).I32Const(0);
        }
        if (shape.Kind is FlowShapeKind.Each or FlowShapeKind.ListEach)
            _f.LocalGet(Scratch(node, WasmValueType.I32));
        else
            _f.I32Const(0);
        _f.Call(_imports.LoopOpen).LocalSet(word);
        if (node.LoopKeepImport >= 0)
        {
            _f.LocalGet(word);
            foreach (var value in carried)
                Load(value);
            _f.Call(node.LoopKeepImport);
        }
        foreach (var value in carried)
            Load(value);
        LoadStackTop();
        _f.LocalGet(word);
        _f.Call(node.TurnFunctionIndex);
    }

    // an action that waits for what it set off runs under a word of its own, the host hands that word to whatever it
    // sets off. what follows it is its done function, run right here when nothing was left waiting, else by the host
    // once all of it is done. either way the flow it was reached in carries on as if it had waited -xlinka
    private void ArmAction(ResolvedNode node)
    {
        var carried = new Location[node.Carried.Count];
        for (int i = 0; i < carried.Length; i++)
        {
            var (from, output) = node.Carried[i];
            if (Supply(from, output) is { } value)
            {
                carried[i] = value;
                continue;
            }
            _error(node.Id, from.Kind == NodeKind.Event
                ? $"carries {from.Id}'s event data across its wait, but {_root?.Id}'s flow reaches it too and has none; give that flow one of its own"
                : $"carries {from.Id}'s output across its wait, but {_root?.Id}'s flow reaches it without running {from.Id}");
            carried[i] = new Location(null, null, ConstantValue.Default(from.Overload.Outputs[output].Type));
        }
        var inputs = MaterializeAll(node);
        int word = _f.AddLocal(WasmValueType.I32);
        int failed = _f.AddLocal(WasmValueType.I32);
        _f.Mark(node.Tag);
        _f.I32Const(node.LoopIndex);
        LoadWord();
        _f.I32Const(1).I32Const(0).I32Const(0).I32Const(0);
        _f.Call(_imports.LoopOpen).LocalSet(word);
        if (node.LoopKeepImport >= 0)
        {
            _f.LocalGet(word);
            foreach (var value in carried)
                Load(value);
            _f.Call(node.LoopKeepImport);
        }
        _f.LocalGet(word).Call(_imports.Word);
        foreach (var input in inputs)
            Load(input);
        PassUnwired(node.Overload, node);
        _f.Call(node.ImportIndex);
        for (int o = node.Overload.Outputs.Count - 1; o >= 0; o--)
        {
            var locals = Persistent(node, o);
            for (int lane = locals.Length - 1; lane >= 0; lane--)
                _f.LocalSet(locals[lane]);
        }
        _f.GlobalGet(_imports.Failed).LocalSet(failed);
        // an action that failed before it took the word leaves it, the next wait in this flow mustn't count on it
        _f.I32Const(0).Call(_imports.Word);
        _f.LocalGet(word);
        for (int o = 0; o < node.Overload.Outputs.Count; o++)
        {
            foreach (int lane in Persistent(node, o))
                _f.LocalGet(lane);
        }
        _f.LocalGet(failed);
        _f.Call(node.LoopOutImport);
        _f.LocalGet(word).Call(_imports.LoopPark).Op(WasmOp.I32Eqz);
        _f.If();
        for (int o = 0; o < node.Overload.Outputs.Count; o++)
        {
            foreach (int lane in Persistent(node, o))
                _f.LocalGet(lane);
        }
        _f.LocalGet(failed);
        foreach (var value in carried)
            Load(value);
        LoadStackTop();
        LoadWord();
        _f.Call(node.DoneFunctionIndex);
        _f.LocalGet(word).Call(_imports.LoopClose);
        _f.End();
    }

    // what follows an action that waited, by failed when it failed and something is wired there, else next. a failure
    // with nothing on failed ends here like it would right after the action
    private void EmitAfterAction()
    {
        var root = _root!;
        var next = ExitOf(root, 0);
        var failing = root.FailsAway ? root.Exits[root.FailedExit] : null;
        var tree = TreeFrom(next, MaxTreeDepth);
        if (tree != null && failing != null && (TreeFrom(failing, MaxTreeDepth) is not { } other || other.Overlaps(tree) ? null : other) is { } more)
            tree.UnionWith(more);
        else if (failing != null)
            tree = null;
        _f.Mark(root.Tag);
        if (tree != null)
        {
            _inline.UnionWith(tree);
            _nest = 0;
            int end = OpenBlock();
            _f.LocalGet(_failedParam);
            if (failing != null)
            {
                Either(root, root.FailedExit, 0, end);
            }
            else
            {
                EndFailed(root, end);
                Trace(root, 0);
                Chain(next, end);
            }
            Close();
            StoreDisplays();
            return;
        }
        _state = _f.AddLocal(WasmValueType.I32);
        _sp = _f.AddLocal(WasmValueType.I32);
        _dispatching = true;
        _pop = AddState(StateKind.Pop, null, 0);
        PlanFrom(next);
        PlanFrom(failing);
        _f.LocalGet(_base).LocalSet(_sp);
        _f.I32Const(failing != null ? Target(failing) : _pop);
        _f.I32Const(Target(next));
        _f.LocalGet(_failedParam);
        _f.Select().LocalSet(_state);
        TraceEither(root, root.FailedExit, 0, _failedParam);
        Dispatch();
        StoreDisplays();
    }

    // a Function body that ends without a Return gives every outputs default, what an unwired input of that type
    // reads
    // a waiting ones call gets ended by the host once nothing is in flight
    private void ReturnDefaults()
    {
        if (_root?.Kind != NodeKind.Function || _root.IsAsync)
            return;
        foreach (var output in _root.Overload.FunctionSignature!.Outputs)
            Load(new Location(null, null, ConstantValue.Default(output.Type)));
    }

    // a waiting Function's arguments are kept by the host for the flows of its call that run after a wait
    // event node's Fires runs first, not for this machine means the flow ends here
    private void CheckFires()
    {
        if (_root is not { FiresImport: >= 0 } root)
            return;
        foreach (var input in MaterializeAll(root))
            Load(input);
        PassUnwired(root.Overload.Fires!, root);
        _f.Call(root.FiresImport);
        _f.Op(WasmOp.I32Eqz);
        _f.If();
        _f.Return();
        _f.End();
    }

    // Becomes event, first check on this machine only stores the value, after that the flow runs when it changes to
    // the wanted value
    // runs after Fires so a machine it isnt for stores nothing
    private void CheckBecomes()
    {
        if (_root is not { Kind: NodeKind.Event } root || root.Overload.Becomes < 0)
            return;
        if (root.Overload.BecomesAny)
        {
            CheckChanges(root);
            return;
        }
        var value = Materialize(root, root.Overload.Becomes);
        int looked = root.Globals[0], kept = root.Globals[1];
        int now = _f.AddLocal(WasmValueType.I32);
        _f.Mark(root.Tag);
        Load(value);
        _f.Op(WasmOp.I32Eqz).Op(WasmOp.I32Eqz).LocalSet(now);
        _f.GlobalGet(looked).Op(WasmOp.I32Eqz);
        _f.If();
        _f.I32Const(1).GlobalSet(looked);
        _f.LocalGet(now).GlobalSet(kept);
        _f.Return();
        _f.End();
        _f.LocalGet(now).GlobalGet(kept).Op(WasmOp.I32Eq);
        _f.If();
        _f.Return();
        _f.End();
        _f.LocalGet(now).GlobalSet(kept);
        _f.LocalGet(now);
        if (root.Overload.BecomesTrue)
            _f.Op(WasmOp.I32Eqz);
        _f.If();
        _f.Return();
        _f.End();
    }

    // any change of any type by Watch's compare rules, the first look only stores it
    private void CheckChanges(ResolvedNode root)
    {
        var type = root.Overload.Inputs[root.Overload.Becomes].Type;
        var value = Materialize(root, root.Overload.Becomes);
        if (type.IsHandle)
        {
            int live = _f.AddLocal(WasmValueType.I32);
            LoadLane(value, 0);
            _f.Call(_imports.Live).LocalSet(live);
            value = new Location(new[] { live }, null, null);
        }
        else if (value.Locals == null)
        {
            var copied = AllocateLanes(type);
            Load(value);
            for (int lane = copied.Length - 1; lane >= 0; lane--)
                _f.LocalSet(copied[lane]);
            value = new Location(copied, null, null);
        }
        int looked = root.Globals[0];
        var kept = root.Globals[1..];
        _f.Mark(root.Tag);
        _f.GlobalGet(looked).Op(WasmOp.I32Eqz);
        _f.If();
        _f.I32Const(1).GlobalSet(looked);
        Store(value, kept);
        _f.Return();
        _f.End();
        Differs(value, kept, type.Lanes);
        _f.Op(WasmOp.I32Eqz);
        _f.If();
        _f.Return();
        _f.End();
        Store(value, kept);
    }

    // 1 on the stack when any lane differs from what kept holds. bloody NaN differs from itself but a value held at
    // NaN hasnt changed so one side has to be a number
    private void Differs(Location value, int[] kept, IReadOnlyList<WasmValueType> lanes)
    {
        _f.I32Const(0);
        for (int lane = 0; lane < kept.Length; lane++)
        {
            LoadLane(value, lane);
            _f.GlobalGet(kept[lane]);
            _f.Op(lanes[lane] switch
            {
                WasmValueType.I64 => WasmOp.I64Ne,
                WasmValueType.F32 => WasmOp.F32Ne,
                WasmValueType.F64 => WasmOp.F64Ne,
                _ => WasmOp.I32Ne,
            });
            if (lanes[lane] is WasmValueType.F32 or WasmValueType.F64)
            {
                byte isNumber = lanes[lane] == WasmValueType.F32 ? WasmOp.F32Eq : WasmOp.F64Eq;
                LoadLane(value, lane);
                LoadLane(value, lane);
                _f.Op(isNumber);
                _f.GlobalGet(kept[lane]).GlobalGet(kept[lane]).Op(isNumber);
                _f.Op(WasmOp.I32Or).Op(WasmOp.I32And);
            }
            _f.Op(WasmOp.I32Or);
        }
    }

    private void KeepArguments()
    {
        if (_root is not { Kind: NodeKind.Function, KeepImport: >= 0 } root)
            return;
        _f.LocalGet(_word);
        foreach (var lanes in _payload)
        {
            foreach (int lane in lanes)
                _f.LocalGet(lane);
        }
        _f.Call(root.KeepImport);
    }

    // pushes the word of the waiting Function call these flows run in, 0 if none
    private void LoadWord()
    {
        if (_word >= 0)
            _f.LocalGet(_word);
        else
            _f.I32Const(0);
    }

    private void PassWord()
    {
        if (_word >= 0)
            _f.LocalGet(_word).Call(_imports.Word);
    }

    // continuation stack start for a call made from here, just above this call's own
    private void LoadStackTop()
    {
        if (_dispatching)
            _f.LocalGet(_sp);
        else if (_base >= 0)
            _f.LocalGet(_base);
        else
            _f.I32Const(0);
    }

    private void StoreDisplays()
    {
        foreach (var display in _displays)
        {
            if (FlowValue(display) is { } value)
            {
                _f.Mark(display.Tag);
                Store(value, display.Globals!);
            }
        }
    }

    // what follows a Delay or an awaits answer is its own function, left out
    // null when a node is entered twice, cant stand in flow or sits too deep
    private static HashSet<ResolvedNode>? TreeFrom(ResolvedNode? entry, int maxDepth)
    {
        var tree = new HashSet<ResolvedNode>();
        if (entry == null)
            return tree;
        var pending = new Stack<(ResolvedNode Node, int Depth)>();
        pending.Push((entry, 0));
        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();
            if (depth > maxDepth || !tree.Add(node)
                || node.Kind is not (NodeKind.Action or NodeKind.WriteVariable or NodeKind.Pulse or NodeKind.Flow or NodeKind.Await
                    or NodeKind.CallFunction or NodeKind.Return))
                return null;
            if (node.IsDelay || node.IsAsyncCall || node.IsWaitingLoop)
                continue;
            if (node.IsAwait)
            {
                if (node.Exits[0] is { } next)
                    pending.Push((next, depth));
                continue;
            }
            int deeper = node.Kind == NodeKind.Flow || node.FailsAway ? depth + 2 : depth;
            foreach (var next in node.Exits)
            {
                if (next != null)
                    pending.Push((next, deeper));
            }
        }
        return tree;
    }

    private int OpenBlock()
    {
        _f.Block();
        return _nest++;
    }

    private int OpenLoop()
    {
        _f.Loop();
        return _nest++;
    }

    private void OpenIf()
    {
        _f.If();
        _nest++;
    }

    private void Close()
    {
        _f.End();
        _nest--;
    }

    private void BranchTo(int label) => _f.Br(_nest - 1 - label);

    private static ResolvedNode? ExitOf(ResolvedNode node, int exit) => exit < node.Exits.Length ? node.Exits[exit] : null;

    // emits node and everything after it inline, branching to label wherever a chain runs out
    // trees only, so each node's code appears once. plain steps go in a loop, only branches nest
    private void Chain(ResolvedNode? node, int label)
    {
        while (true)
        {
            if (node == null)
            {
                BranchTo(label);
                return;
            }
            _memo.Clear();
            switch (node.Kind)
            {
                case NodeKind.Action when node.IsWaitingLoop:
                    ArmAction(node);
                    BranchTo(label);
                    return;
                case NodeKind.Action when node.FailsAway:
                    RunAction(node);
                    _f.GlobalGet(_imports.Failed);
                    Either(node, node.FailedExit, 0, label);
                    return;
                case NodeKind.Action:
                    // a failure with nothing on failed ends the chain, no nesting so a long run of actions stays flat
                    RunAction(node);
                    _f.GlobalGet(_imports.Failed);
                    EndFailed(node, label);
                    Trace(node, 0);
                    node = ExitOf(node, 0);
                    continue;
                case NodeKind.WriteVariable:
                    RunWrite(node);
                    Trace(node, 0);
                    node = ExitOf(node, 0);
                    continue;
                case NodeKind.Pulse:
                    RunPulse(node);
                    Trace(node, 0);
                    node = ExitOf(node, 0);
                    continue;
                case NodeKind.Await:
                    ArmAwait(node);
                    Trace(node, 0);
                    node = ExitOf(node, 0);
                    continue;
                case NodeKind.CallFunction when node.IsAsyncCall:
                    ArmCall(node);
                    BranchTo(label);
                    return;
                case NodeKind.CallFunction:
                    RunCall(node);
                    Trace(node, 0);
                    node = ExitOf(node, 0);
                    continue;
                case NodeKind.Return:
                    RunReturn(node);
                    return;
                case NodeKind.Flow when node.IsWaitingLoop:
                    ArmLoop(node);
                    BranchTo(label);
                    return;
            }

            var shape = node.Overload.Shape!;
            switch (shape.Kind)
            {
                case FlowShapeKind.Delay:
                    ArmDelay(node);
                    BranchTo(label);
                    return;
                case FlowShapeKind.Branch:
                    {
                        var condition = Materialize(node, shape.Input);
                        _f.Mark(node.Tag);
                        Load(condition);
                        Either(node, shape.Exits[0], shape.Exits[1], label);
                        return;
                    }
                case FlowShapeKind.Toggle:
                    {
                        var state = Persistent(node, shape.Output);
                        _f.Mark(node.Tag);
                        FlagGet(node);
                        _f.Op(WasmOp.I32Eqz).LocalSet(state[0]);
                        FlagSet(node, state[0]);
                        _f.LocalGet(state[0]);
                        Either(node, shape.Exits[0], shape.Exits[1], label);
                        return;
                    }
                case FlowShapeKind.Once when node.Entry > 0:
                    _f.Mark(node.Tag);
                    FlagSet(node, 0, constant: true);
                    BranchTo(label);
                    return;
                case FlowShapeKind.Latch:
                    {
                        int exit = shape.Exits[node.Entry];
                        _f.Mark(node.Tag);
                        FlagSet(node, node.Entry == 0 ? 1 : 0, constant: true);
                        Trace(node, exit);
                        node = node.Exits[exit];
                        continue;
                    }
                case FlowShapeKind.Once:
                    {
                        _f.Mark(node.Tag);
                        FlagGet(node);
                        _f.Op(WasmOp.I32Eqz);
                        OpenIf();
                        FlagSet(node, 1, constant: true);
                        Trace(node, shape.Exits[0]);
                        Chain(node.Exits[shape.Exits[0]], label);
                        Close();
                        BranchTo(label);
                        return;
                    }
                case FlowShapeKind.Cooldown:
                    {
                        CooldownCheck(node);
                        OpenIf();
                        _f.LocalGet(Scratch(node, WasmValueType.F64)).GlobalSet(node.Globals[0]);
                        Trace(node, shape.Exits[0]);
                        Chain(node.Exits[shape.Exits[0]], label);
                        _f.Else();
                        if (shape.Exits.Length > 1)
                        {
                            Trace(node, shape.Exits[1]);
                            Chain(node.Exits[shape.Exits[1]], label);
                        }
                        else
                        {
                            BranchTo(label);
                        }
                        Close();
                        return;
                    }
                case FlowShapeKind.Stopwatch:
                    {
                        int exit = shape.Exits[node.Entry];
                        RunStopwatch(node);
                        Trace(node, exit);
                        node = node.Exits[exit];
                        continue;
                    }
                case FlowShapeKind.Scope:
                    {
                        Enter(node);
                        int after = OpenBlock();
                        Trace(node, shape.Exits[0]);
                        Chain(node.Exits[shape.Exits[0]], after);
                        Close();
                        Leave(node);
                        Trace(node, shape.Exits[1]);
                        node = node.Exits[shape.Exits[1]];
                        continue;
                    }
                case FlowShapeKind.Change:
                    RunChange(node);
                    Trace(node, shape.Exits[0]);
                    node = node.Exits[shape.Exits[0]];
                    continue;
                case FlowShapeKind.Watch:
                    _f.LocalGet(RunWatch(node));
                    Either(node, shape.Exits[0], shape.Exits[1], label);
                    return;
                case FlowShapeKind.Switch:
                    {
                        // an index past the exits falls out of the outer block and ends the chain
                        var exits = shape.Exits;
                        PickIndex(node);
                        int picked = Scratch(node, WasmValueType.I32);
                        for (int i = 0; i <= exits.Length; i++)
                            OpenBlock();
                        var depths = new int[exits.Length];
                        for (int i = 0; i < depths.Length; i++)
                            depths[i] = i;
                        _f.LocalGet(picked);
                        _f.BrTable(depths, exits.Length);
                        for (int i = 0; i < exits.Length; i++)
                        {
                            Close();
                            Trace(node, exits[i]);
                            Chain(node.Exits[exits[i]], label);
                        }
                        Close();
                        BranchTo(label);
                        return;
                    }
                case FlowShapeKind.Sequence:
                    {
                        _f.Mark(node.Tag);
                        var exits = shape.Exits;
                        for (int step = 0; step < exits.Length - 1; step++)
                        {
                            int next = OpenBlock();
                            Trace(node, exits[step]);
                            Chain(node.Exits[exits[step]], next);
                            Close();
                        }
                        Trace(node, exits[^1]);
                        node = node.Exits[exits[^1]];
                        continue;
                    }
                default:
                    Loop(node);
                    Trace(node, shape.Exits[1]);
                    node = node.Exits[shape.Exits[1]];
                    continue;
            }
        }
    }

    // expects the failed flag on the stack. with nothing wired to failed the chain ends there, still counted like any other exit
    private void EndFailed(ResolvedNode node, int label)
    {
        if (!Traced(node, node.FailedExit))
        {
            _f.BrIf(_nest - 1 - label);
            return;
        }
        OpenIf();
        Trace(node, node.FailedExit);
        BranchTo(label);
        Close();
    }

    // pushes the Once, Toggle or Latch bool, its global, or for a shared one read from where the host keeps it on the object
    private void FlagGet(ResolvedNode node)
    {
        if (node.FlagKey >= 0)
            _f.I32Const(node.FlagKey).Call(_imports.FlagGet);
        else
            _f.GlobalGet(node.Globals[0]);
    }

    private void FlagSet(ResolvedNode node, int value, bool constant = false)
    {
        if (node.FlagKey >= 0)
            _f.I32Const(node.FlagKey);
        if (constant)
            _f.I32Const(value);
        else
            _f.LocalGet(value);
        if (node.FlagKey >= 0)
            _f.Call(_imports.FlagSet);
        else
            _f.GlobalSet(node.Globals[0]);
    }

    // pushes whether a Cooldown lets this arrival through, clock in its scratch local. not sooner than seconds since
    // the last one let through so NaN seconds reads as none like a Delay, once a frame = any clock reading other than
    // that last one
    private void CooldownCheck(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        Location? seconds = shape.PerFrame ? null : Materialize(node, shape.Input);
        int last = node.Globals[0];
        int now = Scratch(node, WasmValueType.F64);
        _f.Mark(node.Tag);
        _f.Call(_imports.Now).LocalSet(now);
        if (seconds is not { } wait)
        {
            _f.LocalGet(now).GlobalGet(last).Op(WasmOp.F64Ne);
            return;
        }
        _f.LocalGet(now).GlobalGet(last).Op(WasmOp.F64Sub);
        Load(wait);
        _f.Op(WasmOp.F64PromoteF32).Op(WasmOp.F64Lt).Op(WasmOp.I32Eqz);
    }

    private void PickIndex(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        Location? index = shape.Random ? null : Materialize(node, shape.Input);
        _f.Mark(node.Tag);
        if (index is { } wired)
            Load(wired);
        else
            _f.I32Const(shape.Exits.Length).Call(_imports.RandomBelow);
        _f.LocalSet(Scratch(node, WasmValueType.I32));
    }

    // start, stop or reset by the input it came in on. a shared one the host keeps, else this machine's globals
    private void RunStopwatch(ResolvedNode node)
    {
        if (node.WatchKey < 0)
        {
            RunLocalStopwatch(node);
            return;
        }
        _f.Mark(node.Tag);
        _f.I32Const(node.WatchKey).I32Const(node.Entry).Call(_imports.WatchDo);
    }

    private void RunLocalStopwatch(ResolvedNode node)
    {
        int running = node.Globals[0], since = node.Globals[1], held = node.Globals[2];
        int now = Scratch(node, WasmValueType.F64);
        _f.Mark(node.Tag);
        _f.Call(_imports.Now).LocalSet(now);
        switch (node.Entry)
        {
            case 0:
                _f.GlobalGet(running).Op(WasmOp.I32Eqz);
                _f.If();
                _f.LocalGet(now).GlobalSet(since);
                _f.I32Const(1).GlobalSet(running);
                _f.End();
                break;
            case 1:
                _f.GlobalGet(running);
                _f.If();
                _f.GlobalGet(held).LocalGet(now).GlobalGet(since).Op(WasmOp.F64Sub).Op(WasmOp.F64Add).GlobalSet(held);
                _f.I32Const(0).GlobalSet(running);
                _f.End();
                break;
            default:
                _f.F64Const(0).GlobalSet(held);
                _f.LocalGet(now).GlobalSet(since);
                break;
        }
    }

    private Location StopwatchRead(ResolvedNode node, int output)
    {
        var shape = node.Overload.Shape!;
        if (node.WatchKey < 0)
        {
            int running = node.Globals[0], since = node.Globals[1], held = node.Globals[2];
            if (output != shape.Output)
                return new Location(null, new[] { running }, null);
            int local = _f.AddLocal(WasmValueType.F32);
            _f.Mark(node.Tag);
            _f.GlobalGet(held);
            _f.Call(_imports.Now).GlobalGet(since).Op(WasmOp.F64Sub).F64Const(0).GlobalGet(running).Select();
            _f.Op(WasmOp.F64Add).Op(WasmOp.F32DemoteF64).LocalSet(local);
            return new Location(new[] { local }, null, null);
        }
        _f.Mark(node.Tag);
        if (output != shape.Output)
        {
            int running = _f.AddLocal(WasmValueType.I32);
            _f.I32Const(node.WatchKey).Call(_imports.WatchRunning).LocalSet(running);
            return new Location(new[] { running }, null, null);
        }
        int time = _f.AddLocal(WasmValueType.F32);
        _f.I32Const(node.WatchKey).Call(_imports.WatchTime).Op(WasmOp.F32DemoteF64).LocalSet(time);
        return new Location(new[] { time }, null, null);
    }

    // condition on the stack, first exit if set else the second, each run to its end
    private void Either(ResolvedNode node, int first, int second, int label)
    {
        OpenIf();
        Trace(node, first);
        Chain(node.Exits[first], label);
        _f.Else();
        Trace(node, second);
        Chain(node.Exits[second], label);
        Close();
    }

    // For, While or For Each as a real wasm loop with a tree body, each turn runs the body to its end
    // falls out the bottom when done, the caller emits what comes after
    private void Loop(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        int body = shape.Exits[0];
        if (shape.Kind == FlowShapeKind.While)
        {
            _f.Mark(node.Tag);
            var whileHolds = SaveHolds(node);
            int whileDone = OpenBlock();
            int whileTurn = OpenLoop();
            RestoreHolds(whileHolds);
            _memo.Clear();
            var condition = Materialize(node, shape.Input);
            _f.Mark(node.Tag);
            Load(condition);
            _f.Op(WasmOp.I32Eqz).BrIf(_nest - 1 - whileDone);
            Trace(node, body);
            Chain(node.Exits[body], whileTurn);
            Close();
            Close();
            _memo.Clear();
            return;
        }

        var (counter, limit) = RepeatLocals(node);
        EnterCounted(node);
        var holds = SaveHolds(node);
        int done = OpenBlock();
        int turn = OpenLoop();
        _f.LocalGet(counter).LocalGet(limit).Op(WasmOp.I32GeS).BrIf(_nest - 1 - done);
        RestoreHolds(holds);
        Turn(node);
        Trace(node, body);
        Chain(node.Exits[body], turn);
        Close();
        Close();
        _memo.Clear();
    }

    // counted loop entry, the limit and whatever each turn gets its index or item from
    // counter starts at 0, Turn advances it
    private void EnterCounted(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var (counter, limit) = RepeatLocals(node);
        switch (shape.Kind)
        {
            case FlowShapeKind.Each:
                {
                    int of = Scratch(node, WasmValueType.I32);
                    EachSourceOf(node, shape);
                    _f.LocalSet(of);
                    _f.I32Const((int)shape.Source).LocalGet(of).Call(_imports.EachCount).LocalSet(limit);
                    break;
                }
            case FlowShapeKind.ListEach:
                {
                    int of = Scratch(node, WasmValueType.I32);
                    var list = Materialize(node, shape.Input);
                    _f.Mark(node.Tag);
                    Load(list);
                    _f.LocalSet(of);
                    _f.LocalGet(of);
                    PassUnwired(node.Helpers[0], null);
                    _f.Call(node.HelperImports[0]).LocalSet(limit);
                    break;
                }
            case FlowShapeKind.Range:
                {
                    var start = Materialize(node, shape.Start);
                    var end = Materialize(node, shape.End);
                    var step = Materialize(node, shape.Step);
                    var (first, stride, wide) = LoopLocals(node);
                    _f.Mark(node.Tag);
                    Load(start);
                    _f.LocalSet(first);
                    Load(step);
                    _f.LocalSet(stride);
                    // turns = (end - start) / step + 1 if not negative, in 64 bits so the int difference cant overflow.
                    // step 0 gives none
                    _f.I32Const(0).LocalSet(limit);
                    _f.LocalGet(stride);
                    _f.If();
                    Load(end);
                    _f.Op(WasmOp.I64ExtendI32S).LocalGet(first).Op(WasmOp.I64ExtendI32S).Op(WasmOp.I64Sub);
                    _f.LocalGet(stride).Op(WasmOp.I64ExtendI32S).Op(WasmOp.I64DivS).LocalSet(wide);
                    _f.LocalGet(wide).I64Const(0).Op(WasmOp.I64GeS);
                    _f.If();
                    _f.LocalGet(wide).I64Const(int.MaxValue - 1).Op(WasmOp.I64GtS);
                    _f.If().I64Const(int.MaxValue - 1).LocalSet(wide).End();
                    _f.LocalGet(wide).Op(WasmOp.I32WrapI64).I32Const(1).Op(WasmOp.I32Add).LocalSet(limit);
                    _f.End();
                    _f.End();
                    break;
                }
            default:
                {
                    var count = Materialize(node, shape.Input);
                    Location? reverse = Reversing(node) ? Materialize(node, shape.Reverse) : null;
                    _f.Mark(node.Tag);
                    Load(count);
                    _f.LocalSet(limit);
                    if (reverse is { } flag)
                    {
                        Load(flag);
                        _f.LocalSet(LoopLocals(node).First);
                    }
                    break;
                }
        }
        _f.I32Const(0).LocalSet(counter);
    }

    // one counted loop turn, counter already under the limit, index and item from the counter then advance it
    private void Turn(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var (counter, limit) = RepeatLocals(node);
        var index = Persistent(node, shape.Output);
        switch (shape.Kind)
        {
            case FlowShapeKind.Range:
                {
                    var (first, stride, _) = LoopLocals(node);
                    _f.LocalGet(first).LocalGet(counter).LocalGet(stride).Op(WasmOp.I32Mul).Op(WasmOp.I32Add).LocalSet(index[0]);
                    break;
                }
            case FlowShapeKind.Repeat when Reversing(node):
                _f.LocalGet(limit).I32Const(1).Op(WasmOp.I32Sub).LocalGet(counter).Op(WasmOp.I32Sub);
                _f.LocalGet(counter).LocalGet(LoopLocals(node).First).Select().LocalSet(index[0]);
                break;
            default:
                _f.LocalGet(counter).LocalSet(index[0]);
                break;
        }
        if (shape.Kind == FlowShapeKind.Each)
        {
            var item = Persistent(node, shape.Item);
            _f.I32Const((int)shape.Source).LocalGet(Scratch(node, WasmValueType.I32)).LocalGet(counter).Call(_imports.EachItem)
                .LocalSet(item[0]);
        }
        else if (shape.Kind == FlowShapeKind.ListEach)
        {
            var item = Persistent(node, shape.Item);
            _f.LocalGet(Scratch(node, WasmValueType.I32)).LocalGet(counter);
            PassUnwired(node.Helpers[1], null);
            _f.Call(node.HelperImports[1]);
            for (int lane = item.Length - 1; lane >= 0; lane--)
                _f.LocalSet(item[lane]);
        }
        _f.LocalGet(counter).I32Const(1).Op(WasmOp.I32Add).LocalSet(counter);
    }

    // a For only counts down when reverse can be on, wired or set true
    private static bool Reversing(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        if (shape.Kind != FlowShapeKind.Repeat || shape.Reverse < 0)
            return false;
        var source = node.Inputs[shape.Reverse];
        return source != null && (source.Constant == null || source.Constant.Value is true);
    }

    // range loop start, step and 64-bit turn count. a reversible For keeps its flag in First
    private (int First, int Stride, int Wide) LoopLocals(ResolvedNode node)
    {
        if (!_loopLocals.TryGetValue(node, out var locals))
        {
            locals = (_f.AddLocal(WasmValueType.I32), _f.AddLocal(WasmValueType.I32), _f.AddLocal(WasmValueType.I64));
            _loopLocals[node] = locals;
        }
        return locals;
    }

    private void EachSourceOf(ResolvedNode node, FlowShape shape)
    {
        if (shape.Query.Length > 0)
        {
            var query = new Location[shape.Query.Length];
            for (int i = 0; i < query.Length; i++)
                query[i] = Materialize(node, shape.Query[i]);
            _f.Mark(node.Tag);
            _f.I32Const((int)shape.Source);
            int lanes = 0;
            for (int i = 0; i < query.Length; i++)
            {
                Load(query[i]);
                lanes += node.Overload.Inputs[shape.Query[i]].Type.LaneCount;
            }
            for (; lanes < FlowBuilder.MaxQueryLanes; lanes++)
                _f.F32Const(0f);
            _f.Call(_imports.EachQuery);
        }
        else if (shape.Input >= 0)
        {
            var owner = Materialize(node, shape.Input);
            _f.Mark(node.Tag);
            Load(owner);
        }
        else
        {
            _f.Mark(node.Tag);
            _f.I32Const(0);
        }
    }

    private void RunAction(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        _f.Mark(node.Tag);
        foreach (var input in inputs)
            Load(input);
        PassUnwired(node.Overload, node);
        _f.Call(node.ImportIndex);
        for (int o = node.Overload.Outputs.Count - 1; o >= 0; o--)
        {
            var locals = Persistent(node, o);
            for (int lane = locals.Length - 1; lane >= 0; lane--)
                _f.LocalSet(locals[lane]);
        }
    }

    // a node import that tells unwired value inputs takes one more lane, bit n for input n this call site left with
    // no wire. a helper call made on a nodes behalf leaves none -xlinka
    private void PassUnwired(NodeOverload callee, ResolvedNode? site)
    {
        if (!callee.PassesUnwired)
            return;
        int bits = 0;
        if (site != null)
        {
            for (int i = 0; i < site.Inputs.Length && i < callee.Inputs.Count && i < ScriptContextBase.MaxUnwiredInputs; i++)
            {
                if (site.Inputs[i]?.Constant is { IsUnwired: true } && !callee.Inputs[i].Type.IsHandle)
                    bits |= 1 << i;
            }
        }
        _f.I32Const(bits);
    }

    // Call Function = arguments plus stack start, results kept for the whole call like an actions outputs
    private void RunCall(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        _f.Mark(node.Tag);
        foreach (var input in inputs)
            Load(input);
        LoadStackTop();
        _f.Call(node.Function!.FunctionIndex);
        for (int o = node.Overload.Outputs.Count - 1; o >= 0; o--)
        {
            var locals = Persistent(node, o);
            for (int lane = locals.Length - 1; lane >= 0; lane--)
                _f.LocalSet(locals[lane]);
        }
    }

    // a waiting Function's Return hands its value to the host for the call's ticket
    private void RunReturn(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        StoreDisplays();
        _f.Mark(node.Tag);
        if (node.Function is { IsAsync: true } function)
        {
            if (_word < 0)
            {
                _error(node.Id, $"returns from {function.FunctionName} in a flow that is not its call's");
                return;
            }
            _f.LocalGet(_word);
            foreach (var input in inputs)
                Load(input);
            _f.Call(function.DoneImport);
            // the Return stopped every loop it ran inside, this turn's loop ends here
            if (_role == Role.Turn)
                _f.LocalGet(_word).Call(_imports.LoopPark).Op(WasmOp.Drop);
        }
        else
        {
            foreach (var input in inputs)
                Load(input);
        }
        _f.Return();
    }

    private void ArmCall(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        int word = Scratch(node, WasmValueType.I32);
        _f.Mark(node.Tag);
        HandCarried(node);
        _f.I32Const(node.AwaitIndex);
        LoadWord();
        _f.Call(_imports.CallOpen).LocalSet(word);
        foreach (var input in inputs)
            Load(input);
        LoadStackTop();
        _f.LocalGet(word);
        _f.Call(node.Function!.FunctionIndex);
        _f.LocalGet(word).Call(_imports.CallEnd);
    }

    // Change = this value vs the last kept one through the helper into the output, then keep this value
    // first run has nothing kept so it keeps first and the change is none
    private void RunChange(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var value = Materialize(node, shape.Input);
        var change = Persistent(node, shape.Output);
        int ran = node.Globals[0];
        var kept = node.Globals[1..];
        var before = new Location(null, kept, null);
        var helper = node.Helpers[0];
        var (first, second) = shape.PreviousFirst ? (before, value) : (value, before);

        _f.Mark(node.Tag);
        _f.GlobalGet(ran).Op(WasmOp.I32Eqz);
        _f.If();
        Store(value, kept);
        _f.I32Const(1).GlobalSet(ran);
        _f.End();

        if (helper.InlineOpcode is byte opcode)
        {
            for (int lane = 0; lane < change.Length; lane++)
            {
                LoadLane(first, lane);
                LoadLane(second, lane);
                _f.Op(opcode).LocalSet(change[lane]);
            }
        }
        else
        {
            Load(first);
            Load(second);
            PassUnwired(node.Helpers[0], null);
            _f.Call(node.HelperImports[0]);
            for (int lane = change.Length - 1; lane >= 0; lane--)
                _f.LocalSet(change[lane]);
        }
        Store(value, kept);
    }

    private int RunWatch(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var value = Materialize(node, shape.Input);
        if (node.Overload.Inputs[shape.Input].Type.IsHandle)
        {
            // an object that left the world is watched as null
            int live = _f.AddLocal(WasmValueType.I32);
            LoadLane(value, 0);
            _f.Call(_imports.Live).LocalSet(live);
            value = new Location(new[] { live }, null, null);
        }
        var previous = Persistent(node, shape.Output);
        int ran = node.Globals[0];
        var kept = node.Globals[1..];
        var lanes = node.Overload.Inputs[shape.Input].Type.Lanes;
        int changed = Scratch(node, WasmValueType.I32);

        _f.Mark(node.Tag);
        _f.GlobalGet(ran).Op(WasmOp.I32Eqz);
        _f.If();
        Store(value, kept);
        _f.I32Const(1).GlobalSet(ran);
        _f.End();

        for (int lane = 0; lane < kept.Length; lane++)
            _f.GlobalGet(kept[lane]).LocalSet(previous[lane]);
        Differs(value, kept, lanes);
        _f.LocalSet(changed);
        Store(value, kept);
        return changed;
    }

    // Follow = position moves toward the value through the helper by seconds since it last moved, once a frame
    // however often its evaluated
    // two stage = a middle follows the value and the position follows the middle. first run starts at the value
    private void EmitFollow(ResolvedNode node, Location[] inputs, int[][] outputs)
    {
        var shape = node.Overload.Shape!;
        var value = inputs[shape.Input];
        var speed = inputs[shape.Speed];
        int lanes = node.Overload.Inputs[shape.Input].Type.LaneCount;
        int ran = node.Globals[0];
        var at = node.Globals[1..(1 + lanes)];
        int moved = node.Globals[1 + lanes];
        var middle = shape.Stages == 2 ? node.Globals[(2 + lanes)..] : null;
        var helper = node.Helpers[0];
        int now = _f.AddLocal(WasmValueType.F64);

        _f.Mark(node.Tag);
        _f.Call(_imports.Now).LocalSet(now);
        _f.GlobalGet(ran).Op(WasmOp.I32Eqz);
        _f.If();
        Store(value, at);
        if (middle != null)
            Store(value, middle);
        _f.LocalGet(now).GlobalSet(moved);
        _f.I32Const(1).GlobalSet(ran);
        _f.End();

        _f.LocalGet(now).GlobalGet(moved).Op(WasmOp.F64Ne);
        _f.If();
        if (middle != null)
        {
            Step(new Location(null, middle, null), value, middle);
            Step(new Location(null, at, null), new Location(null, middle, null), at);
        }
        else
        {
            Step(new Location(null, at, null), value, at);
        }
        _f.LocalGet(now).GlobalSet(moved);
        _f.End();

        void Step(Location from, Location toward, int[] into)
        {
            Load(from);
            Load(toward);
            Load(speed);
            if (shape.SpeedScale != 1f)
                _f.F32Const(shape.SpeedScale).Op(WasmOp.F32Mul);
            _f.LocalGet(now).GlobalGet(moved).Op(WasmOp.F64Sub).Op(WasmOp.F32DemoteF64);
            PassUnwired(node.Helpers[0], null);
            _f.Call(node.HelperImports[0]);
            PopInto(helper, into);
        }

        var result = outputs[shape.Output];
        for (int lane = 0; lane < lanes; lane++)
            _f.GlobalGet(at[lane]).LocalSet(result[lane]);
    }

    // Frame Delta = change since last frame through the helper like a Change, computed once a frame and reused for
    // the rest of it
    // first run keeps the value first so the change is none
    private void EmitFrameDelta(ResolvedNode node, Location[] inputs, int[][] outputs)
    {
        var shape = node.Overload.Shape!;
        var value = inputs[shape.Input];
        int lanes = node.Overload.Inputs[shape.Input].Type.LaneCount;
        int ran = node.Globals[0];
        var last = node.Globals[1..(1 + lanes)];
        int seen = node.Globals[1 + lanes];
        var change = node.Globals[(2 + lanes)..];
        var helper = node.Helpers[0];
        var before = new Location(null, last, null);
        var (first, second) = shape.PreviousFirst ? (before, value) : (value, before);
        int now = _f.AddLocal(WasmValueType.F64);

        _f.Mark(node.Tag);
        _f.Call(_imports.Now).LocalSet(now);
        _f.GlobalGet(ran).Op(WasmOp.I32Eqz);
        _f.If();
        Store(value, last);
        _f.I32Const(1).GlobalSet(ran);
        _f.End();

        _f.LocalGet(now).GlobalGet(seen).Op(WasmOp.F64Ne);
        _f.If();
        if (helper.InlineOpcode is byte opcode)
        {
            for (int lane = 0; lane < lanes; lane++)
            {
                LoadLane(first, lane);
                LoadLane(second, lane);
                _f.Op(opcode).GlobalSet(change[lane]);
            }
        }
        else
        {
            Load(first);
            Load(second);
            PassUnwired(node.Helpers[0], null);
            _f.Call(node.HelperImports[0]);
            PopInto(helper, change);
        }
        Store(value, last);
        _f.LocalGet(now).GlobalSet(seen);
        _f.End();

        var result = outputs[shape.Output];
        for (int lane = 0; lane < lanes; lane++)
            _f.GlobalGet(change[lane]).LocalSet(result[lane]);
    }

    // pops a helpers results, first output into globals, rest dropped
    private void PopInto(NodeOverload helper, int[] globals)
    {
        for (int o = helper.Outputs.Count - 1; o >= 0; o--)
        {
            var type = helper.Outputs[o].Type;
            for (int lane = type.LaneCount - 1; lane >= 0; lane--)
            {
                if (o == 0)
                    _f.GlobalSet(globals[lane]);
                else
                    _f.Op(WasmOp.Drop);
            }
        }
    }

    // scope open, enter node called with the scopes own inputs, and close
    private void Enter(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        _f.Mark(node.Tag);
        foreach (var input in inputs)
            Load(input);
        PassUnwired(node.Helpers[0], node);
        _f.Call(node.HelperImports[0]);
    }

    private void Leave(ResolvedNode node)
    {
        _f.Mark(node.Tag);
        PassUnwired(node.Helpers[1], null);
        _f.Call(node.HelperImports[1]);
    }

    private void RunWrite(ResolvedNode node)
    {
        var value = Materialize(node, 0);
        _f.Mark(node.Tag);
        Load(value);
        if (node.Variable!.IsLocal)
        {
            _f.Call(node.Variable.LocalSetImport);
            return;
        }
        var globals = node.Variable!.Globals;
        for (int lane = globals.Length - 1; lane >= 0; lane--)
            _f.GlobalSet(globals[lane]);
    }

    private void RunPulse(ResolvedNode node)
    {
        int counter = node.Globals![0];
        _f.Mark(node.Tag);
        _f.GlobalGet(counter).I32Const(1).Op(WasmOp.I32Add).GlobalSet(counter);
    }

    // starts an await, its number then its inputs into Start. a call to another scripts Function passes the flows
    // word between the two
    private void ArmAwait(ResolvedNode node)
    {
        var inputs = MaterializeAll(node);
        _f.Mark(node.Tag);
        HandCarried(node);
        bool wordFirst = node.Overload.Definition.IsScriptCall || node.Overload.Definition.IsMethodCall;
        if (!wordFirst)
            PassWord();
        _f.I32Const(node.AwaitIndex);
        if (wordFirst)
            LoadWord();
        foreach (var input in inputs)
            Load(input);
        PassUnwired(node.Overload, node);
        _f.Call(node.ImportIndex);
    }

    private void ArmDelay(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        var seconds = Materialize(node, shape.Input);
        _f.Mark(node.Tag);
        HandCarried(node);
        PassWord();
        _f.I32Const(node.TimerIndex);
        Load(seconds);
        _f.Call(shape.InFrames ? _imports.TimerFrames : _imports.Timer);
    }

    // a Delay, await or async call hands what its later calls read to its own carry import just before it starts
    private void HandCarried(ResolvedNode node)
    {
        if (node.Carried.Count == 0 || node.CarryImport < 0)
            return;
        foreach (var (from, output) in node.Carried)
        {
            if (Supply(from, output) is { } value)
            {
                Load(value);
                continue;
            }
            _error(node.Id, from.Kind == NodeKind.Event
                ? $"carries {from.Id}'s event data across its wait, but {_root?.Id}'s flow reaches it too and has none; give that flow a {TitleOfNode(node)} of its own"
                : $"carries {from.Id}'s output across its wait, but {_root?.Id}'s flow reaches it without running {from.Id}");
            Load(new Location(null, null, ConstantValue.Default(from.Overload.Outputs[output].Type)));
        }
        _f.Call(node.CarryImport);
    }

    private static string TitleOfNode(ResolvedNode node)
    {
        var path = node.Overload.Definition.Path;
        int slash = path.LastIndexOf('/');
        return slash >= 0 ? path[(slash + 1)..] : path;
    }

    // a Displays value as this calls flow left it, the event payload or an action or flow node output this call
    // plans, through any Constants
    // null when it comes from anywhere else
    private Location? FlowValue(ResolvedNode display)
    {
        var source = display.Inputs[0];
        while (source?.Node is { Kind: NodeKind.Constant } pass)
            source = pass.Inputs[0];
        if (source?.Node is not { } from)
            return null;
        if (LoopPayload(from, source.Output) is { } finished)
            return finished;
        // a Local Value as the flow left it, read now not from an earlier read this call made
        if (from.IsLocal)
        {
            var now = Lanes(from);
            _f.Mark(from.Tag);
            _f.Call(from.ImportIndex);
            for (int lane = now[0].Length - 1; lane >= 0; lane--)
                _f.LocalSet(now[0][lane]);
            return new Location(now[0], null, null);
        }
        if (from.Kind == NodeKind.Event)
            return from == _root ? new Location(_payload[source.Output], null, null) : null;
        if (from.Kind == NodeKind.Await)
            return from == _root && _answer > 0 ? new Location(_payload[source.Output], null, null) : null;
        if (from.Kind == NodeKind.Function || from.IsAsyncCall)
            return from == _root ? new Location(_payload[source.Output], null, null) : null;
        if (from.Kind is NodeKind.Action or NodeKind.Flow or NodeKind.CallFunction && (_entry.ContainsKey(from) || _inline.Contains(from)))
            return new Location(Persistent(from, source.Output), null, null);
        return null;
    }

    private void Store(Location value, int[] globals)
    {
        Load(value);
        for (int lane = globals.Length - 1; lane >= 0; lane--)
            _f.GlobalSet(globals[lane]);
    }

    private int AddState(StateKind kind, ResolvedNode? node, int step)
    {
        _states.Add(new State(kind, node, step));
        return _states.Count - 1;
    }

    private void PlanFrom(ResolvedNode? first)
    {
        var queue = new Queue<ResolvedNode>();
        if (first != null)
            queue.Enqueue(first);

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (_entry.ContainsKey(node))
                continue;

            switch (node.Kind)
            {
                case NodeKind.CallFunction when node.IsAsyncCall:
                case NodeKind.Action when node.IsWaitingLoop:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    continue;
                case NodeKind.Action:
                case NodeKind.WriteVariable:
                case NodeKind.Pulse:
                case NodeKind.CallFunction:
                case NodeKind.Return:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    break;
                case NodeKind.Flow when node.IsWaitingLoop:
                    // its turns and what follows it are functions apart
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    continue;
                case NodeKind.Flow when node.Overload.Shape!.Kind == FlowShapeKind.Sequence:
                    for (int i = 0; i < node.Overload.Shape.Exits.Length; i++)
                        _sequenceStep[(node, i)] = AddState(StateKind.SequenceStep, node, i);
                    _entry[node] = _sequenceStep[(node, 0)];
                    break;
                case NodeKind.Flow when node.IsLoop:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    if (TreeFrom(node.Exits[node.Overload.Shape!.Exits[0]], MaxLoopBodyDepth) is { } body)
                    {
                        _structuredLoops.Add(node);
                        _inline.UnionWith(body);
                        if (node.Exits[node.Overload.Shape.Exits[1]] is { } completed)
                            queue.Enqueue(completed);
                        continue;
                    }
                    _repeatCheck[node] = AddState(StateKind.RepeatCheck, node, 0);
                    break;
                case NodeKind.Flow when node.Overload.Shape!.Kind == FlowShapeKind.Scope:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    _scopeLeave[node] = AddState(StateKind.ScopeLeave, node, 0);
                    break;
                case NodeKind.Flow when node.IsDelay:
                    // what follows a Delay is compiled in its own function
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    continue;
                case NodeKind.Await:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    if (node.Exits[0] is { } next)
                        queue.Enqueue(next);
                    continue;
                case NodeKind.Flow:
                    _entry[node] = AddState(StateKind.Run, node, 0);
                    break;
                default:
                    _error(node.Id, "only action, flow and variable-write nodes can be wired into flow");
                    _entry[node] = _pop;
                    continue;
            }

            foreach (var exit in node.Exits)
            {
                if (exit != null)
                    queue.Enqueue(exit);
            }
        }
    }

    private int Target(ResolvedNode? node) => node != null && _entry.TryGetValue(node, out int state) ? state : _pop;

    private void EmitState(State state)
    {
        switch (state.Kind)
        {
            case StateKind.Pop:
                // stack back at this call's start, the call is done
                if (_base >= 0)
                    _f.LocalGet(_sp).LocalGet(_base).Op(WasmOp.I32Eq).BrIf(_exitDepth);
                else
                    _f.LocalGet(_sp).Op(WasmOp.I32Eqz).BrIf(_exitDepth);
                _f.LocalGet(_sp).I32Const(4).Op(WasmOp.I32Sub).LocalTee(_sp);
                _f.Memory(WasmOp.I32Load, 2, 0).LocalSet(_state);
                _f.Br(_loopDepth);
                break;

            case StateKind.SequenceStep:
                {
                    var node = state.Node!;
                    _f.Mark(node.Tag);
                    var exits = node.Overload.Shape!.Exits;
                    if (state.Step + 1 < exits.Length)
                        Push(_sequenceStep[(node, state.Step + 1)]);
                    Trace(node, exits[state.Step]);
                    Goto(node.Exits[exits[state.Step]], 0);
                    break;
                }

            case StateKind.RepeatCheck:
                EmitRepeatCheck(state.Node!);
                break;

            case StateKind.ScopeLeave:
                {
                    var node = state.Node!;
                    var exits = node.Overload.Shape!.Exits;
                    Leave(node);
                    Trace(node, exits[1]);
                    Goto(node.Exits[exits[1]], 0);
                    break;
                }

            default:
                EmitRun(state.Node!);
                break;
        }
    }

    private void EmitRun(ResolvedNode node)
    {
        switch (node.Kind)
        {
            case NodeKind.Action when node.IsWaitingLoop:
                ArmAction(node);
                Goto(null, 0);
                break;

            case NodeKind.Action when node.FailedExit >= 0:
                {
                    RunAction(node);
                    int failed = Scratch(node, WasmValueType.I32);
                    _f.GlobalGet(_imports.Failed).LocalSet(failed);
                    _f.I32Const(Target(node.Exits[node.FailedExit]));
                    _f.I32Const(Target(ExitOf(node, 0)));
                    _f.LocalGet(failed);
                    _f.Select().LocalSet(_state);
                    TraceEither(node, node.FailedExit, 0, failed);
                    _f.Br(_loopDepth);
                    break;
                }

            case NodeKind.Action:
                RunAction(node);
                Trace(node, 0);
                Goto(ExitOf(node, 0), 0);
                break;

            case NodeKind.WriteVariable:
                RunWrite(node);
                Trace(node, 0);
                Goto(ExitOf(node, 0), 0);
                break;

            case NodeKind.Pulse:
                RunPulse(node);
                Trace(node, 0);
                Goto(ExitOf(node, 0), 0);
                break;

            case NodeKind.Await:
                ArmAwait(node);
                Trace(node, 0);
                Goto(ExitOf(node, 0), 0);
                break;

            case NodeKind.CallFunction when node.IsAsyncCall:
                ArmCall(node);
                Goto(null, 0);
                break;

            case NodeKind.CallFunction:
                RunCall(node);
                Trace(node, 0);
                Goto(ExitOf(node, 0), 0);
                break;

            case NodeKind.Return:
                RunReturn(node);
                break;

            case NodeKind.Flow when node.IsWaitingLoop:
                ArmLoop(node);
                Goto(null, 0);
                break;

            default:
                {
                    var shape = node.Overload.Shape!;
                    if (_structuredLoops.Contains(node))
                    {
                        _nest = 0;
                        Loop(node);
                        Trace(node, shape.Exits[1]);
                        Goto(node.Exits[shape.Exits[1]], 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Delay)
                    {
                        ArmDelay(node);
                        Goto(null, 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Scope)
                    {
                        Enter(node);
                        Push(_scopeLeave[node]);
                        Trace(node, shape.Exits[0]);
                        Goto(node.Exits[shape.Exits[0]], 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Switch)
                    {
                        PickIndex(node);
                        int picked = Scratch(node, WasmValueType.I32);
                        _f.I32Const(_pop).LocalSet(_state);
                        for (int i = 0; i < shape.Exits.Length; i++)
                        {
                            _f.LocalGet(picked).I32Const(i).Op(WasmOp.I32Eq);
                            _f.If();
                            Trace(node, shape.Exits[i]);
                            _f.I32Const(Target(node.Exits[shape.Exits[i]])).LocalSet(_state);
                            _f.End();
                        }
                        _f.Br(_loopDepth);
                    }
                    else if (shape.Kind == FlowShapeKind.Branch)
                    {
                        var condition = Materialize(node, shape.Input);
                        int taken = Scratch(node, WasmValueType.I32);
                        _f.Mark(node.Tag);
                        Load(condition);
                        _f.LocalSet(taken);
                        _f.I32Const(Target(node.Exits[shape.Exits[0]]));
                        _f.I32Const(Target(node.Exits[shape.Exits[1]]));
                        _f.LocalGet(taken);
                        _f.Select().LocalSet(_state);
                        TraceEither(node, shape.Exits[0], shape.Exits[1], taken);
                        _f.Br(_loopDepth);
                    }
                    else if (shape.Kind == FlowShapeKind.While)
                    {
                        _f.Mark(node.Tag);
                        SaveHolds(node);
                        _f.I32Const(_repeatCheck[node]).LocalSet(_state);
                        _f.Br(_loopDepth);
                    }
                    else if (shape.Kind is FlowShapeKind.Each or FlowShapeKind.ListEach or FlowShapeKind.Range)
                    {
                        EnterCounted(node);
                        SaveHolds(node);
                        _f.I32Const(_repeatCheck[node]).LocalSet(_state);
                        _f.Br(_loopDepth);
                    }
                    else if (shape.Kind == FlowShapeKind.Once && node.Entry > 0)
                    {
                        _f.Mark(node.Tag);
                        FlagSet(node, 0, constant: true);
                        Goto(null, 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Latch)
                    {
                        int exit = shape.Exits[node.Entry];
                        _f.Mark(node.Tag);
                        FlagSet(node, node.Entry == 0 ? 1 : 0, constant: true);
                        Trace(node, exit);
                        Goto(node.Exits[exit], 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Once)
                    {
                        _f.Mark(node.Tag);
                        FlagGet(node);
                        _f.Op(WasmOp.I32Eqz);
                        _f.If();
                        FlagSet(node, 1, constant: true);
                        Trace(node, shape.Exits[0]);
                        Goto(node.Exits[shape.Exits[0]], 1);
                        _f.End();
                        Goto(null, 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Toggle)
                    {
                        var state = Persistent(node, shape.Output);
                        _f.Mark(node.Tag);
                        FlagGet(node);
                        _f.Op(WasmOp.I32Eqz).LocalSet(state[0]);
                        FlagSet(node, state[0]);
                        _f.I32Const(Target(node.Exits[shape.Exits[0]]));
                        _f.I32Const(Target(node.Exits[shape.Exits[1]]));
                        _f.LocalGet(state[0]);
                        _f.Select().LocalSet(_state);
                        TraceEither(node, shape.Exits[0], shape.Exits[1], state[0]);
                        _f.Br(_loopDepth);
                    }
                    else if (shape.Kind == FlowShapeKind.Cooldown)
                    {
                        CooldownCheck(node);
                        _f.If();
                        _f.LocalGet(Scratch(node, WasmValueType.F64)).GlobalSet(node.Globals[0]);
                        Trace(node, shape.Exits[0]);
                        Goto(node.Exits[shape.Exits[0]], 1);
                        _f.End();
                        if (shape.Exits.Length > 1)
                        {
                            Trace(node, shape.Exits[1]);
                            Goto(node.Exits[shape.Exits[1]], 0);
                        }
                        else
                        {
                            Goto(null, 0);
                        }
                    }
                    else if (shape.Kind == FlowShapeKind.Stopwatch)
                    {
                        int exit = shape.Exits[node.Entry];
                        RunStopwatch(node);
                        Trace(node, exit);
                        Goto(node.Exits[exit], 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Change)
                    {
                        RunChange(node);
                        Trace(node, shape.Exits[0]);
                        Goto(node.Exits[shape.Exits[0]], 0);
                    }
                    else if (shape.Kind == FlowShapeKind.Watch)
                    {
                        int changed = RunWatch(node);
                        _f.I32Const(Target(node.Exits[shape.Exits[0]]));
                        _f.I32Const(Target(node.Exits[shape.Exits[1]]));
                        _f.LocalGet(changed);
                        _f.Select().LocalSet(_state);
                        TraceEither(node, shape.Exits[0], shape.Exits[1], changed);
                        _f.Br(_loopDepth);
                    }
                    else
                    {
                        EnterCounted(node);
                        SaveHolds(node);
                        _f.I32Const(_repeatCheck[node]).LocalSet(_state);
                        _f.Br(_loopDepth);
                    }
                    break;
                }
        }
    }

    private void EmitRepeatCheck(ResolvedNode node)
    {
        var shape = node.Overload.Shape!;
        if (shape.Kind == FlowShapeKind.While)
        {
            RestoreHolds(TurnHolds(node));
            var condition = Materialize(node, shape.Input);
            _f.Mark(node.Tag);
            Load(condition);
            _f.If();
            Push(_repeatCheck[node]);
            Trace(node, shape.Exits[0]);
            Goto(node.Exits[shape.Exits[0]], 1);
            _f.End();
            Trace(node, shape.Exits[1]);
            Goto(node.Exits[shape.Exits[1]], 0);
            return;
        }

        var (counter, limit) = RepeatLocals(node);
        _f.Mark(node.Tag);
        _f.LocalGet(counter).LocalGet(limit).Op(WasmOp.I32LtS);
        _f.If();
        RestoreHolds(TurnHolds(node));
        Turn(node);
        Push(_repeatCheck[node]);
        Trace(node, shape.Exits[0]);
        Goto(node.Exits[shape.Exits[0]], 1);
        _f.End();
        Trace(node, shape.Exits[1]);
        Goto(node.Exits[shape.Exits[1]], 0);
    }

    private static bool Traced(ResolvedNode node, int exit)
        => (uint)exit < (uint)node.TraceGlobals.Length && node.TraceGlobals[exit] >= 0;

    private void Trace(ResolvedNode node, int exit)
    {
        if (!Traced(node, exit))
            return;
        int counter = node.TraceGlobals[exit];
        _f.GlobalGet(counter).I32Const(1).Op(WasmOp.I32Add).GlobalSet(counter);
    }

    // first exit if the condition local is set, else the second
    private void TraceEither(ResolvedNode node, int first, int second, int condition)
    {
        bool one = Traced(node, first);
        bool other = Traced(node, second);
        if (!one && !other)
            return;
        _f.LocalGet(condition);
        _f.If();
        Trace(node, first);
        if (other)
        {
            _f.Else();
            Trace(node, second);
        }
        _f.End();
    }

    private void Goto(ResolvedNode? target, int extraDepth)
    {
        _f.I32Const(Target(target)).LocalSet(_state);
        _f.Br(_loopDepth + extraDepth);
    }

    private void Push(int state)
    {
        _f.LocalGet(_sp).I32Const(ScriptCompiler.StackBytes).Op(WasmOp.I32GeU);
        _f.If().Op(WasmOp.Unreachable).End();
        _f.LocalGet(_sp).I32Const(state).Memory(WasmOp.I32Store, 2, 0);
        _f.LocalGet(_sp).I32Const(4).Op(WasmOp.I32Add).LocalSet(_sp);
    }

    private (int Counter, int Limit) RepeatLocals(ResolvedNode node)
    {
        if (!_repeatLocals.TryGetValue(node, out var locals))
        {
            locals = (_f.AddLocal(WasmValueType.I32), _f.AddLocal(WasmValueType.I32));
            _repeatLocals[node] = locals;
        }
        return locals;
    }

    // extra per-call local for a node, like what a For Each walks or a Cooldowns clock reading
    private int Scratch(ResolvedNode node, WasmValueType type)
    {
        if (!_scratch.TryGetValue(node, out int local))
        {
            local = _f.AddLocal(type);
            _scratch[node] = local;
        }
        return local;
    }

    private int[] Persistent(ResolvedNode node, int output)
    {
        if (!_persistent.TryGetValue((node, output), out var locals))
        {
            locals = AllocateLanes(node.Overload.Outputs[output].Type);
            _persistent[(node, output)] = locals;
        }
        return locals;
    }

    private int[] AllocateLanes(ScriptType type)
    {
        var locals = new int[type.LaneCount];
        for (int i = 0; i < locals.Length; i++)
            locals[i] = _f.AddLocal(type.Lanes[i]);
        return locals;
    }

    private Location[] MaterializeAll(ResolvedNode node)
    {
        var inputs = new Location[node.Inputs.Length];
        for (int i = 0; i < inputs.Length; i++)
            inputs[i] = Materialize(node, i);
        return inputs;
    }

    private Location Materialize(ResolvedNode consumer, int input)
    {
        var source = consumer.Inputs[input];
        if (source == null)
            return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
        if (source.Constant != null)
            return new Location(null, null, source.Constant);

        var from = source.Node!;
        if (_carried.Count > 0 && _carried.TryGetValue((from, source.Output), out var carried) && !_entry.ContainsKey(from) && !_inline.Contains(from))
            return new Location(carried, null, null);
        if (LoopPayload(from, source.Output) is { } finished)
            return finished;
        switch (from.Kind)
        {
            case NodeKind.StoredVariable when from.IsLocal:
                return new Location(Compute(from)[0], null, null);
            case NodeKind.StoredVariable:
                return new Location(null, from.Globals, null);
            case NodeKind.Constant:
                return Materialize(from, 0);
            case NodeKind.Event:
                if (from != _root)
                {
                    _error(consumer.Id, Later() is { } later
                        ? $"reads {from.Id}'s event data {later}; keep it in a Stored Value to carry it across"
                        : $"reads {from.Id}'s event data outside {from.Id}'s own flow");
                    return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
                }
                return new Location(_payload[source.Output], null, null);
            case NodeKind.Await:
                if (from != _root || _answer == 0)
                {
                    _error(consumer.Id, $"reads {from.Id}'s answer outside the flows its answer runs; keep it in a Stored Value to carry it on");
                    return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
                }
                return new Location(_payload[source.Output], null, null);
            case NodeKind.Function:
                if (from == _root)
                    return new Location(_payload[source.Output], null, null);
                // after a wait in the Function's own call, read from what the host kept for that call
                if (_word >= 0 && from.KeepImport >= 0 && _root?.Owners is { Count: 1 } owners && owners.Contains(from))
                    return Argument(from, source.Output);
                _error(consumer.Id, _word >= 0 && from.IsAsync
                    ? $"reads {from.FunctionName}'s arguments after a wait that other flows reach too; keep them in a Stored Value"
                    : $"reads {from.FunctionName}'s arguments outside its body; only the flow its next runs has them");
                return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
            case NodeKind.CallFunction when from.IsAsyncCall:
                if (from != _root)
                {
                    _error(consumer.Id, $"reads what {from.Id}'s call gives back outside what runs after it returns");
                    return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
                }
                return new Location(_payload[source.Output], null, null);
            case NodeKind.Flow when from.Overload.Shape?.Kind == FlowShapeKind.Stopwatch:
                return StopwatchRead(from, source.Output);
            case NodeKind.Flow when from.Overload.Shape?.Kind == FlowShapeKind.Latch:
            case NodeKind.Flow when ToggleElsewhere(from):
                return HeldFlag(from);
            case NodeKind.Action:
            case NodeKind.Flow:
            case NodeKind.CallFunction:
                if (!_entry.ContainsKey(from) && !_inline.Contains(from))
                {
                    _error(consumer.Id, Later() is { } later
                        ? $"reads {from.Id}'s output {later}; keep it in a Stored Value to carry it across"
                        : $"reads {from.Id}'s output, which never runs in {_root?.Id}'s flow");
                    return new Location(null, null, ConstantValue.Default(consumer.Overload.Inputs[input].Type));
                }
                return new Location(Persistent(from, source.Output), null, null);
            default:
                return new Location(Compute(from)[source.Output], null, null);
        }
    }

    // a value this call has for a Delay it arms, made in this call, this calls own event data or answer, or carried
    // in from the wait this call follows. null when it has none
    private Location? Supply(ResolvedNode from, int output)
    {
        if (LoopPayload(from, output) is { } finished)
            return finished;
        switch (from.Kind)
        {
            case NodeKind.Event:
            case NodeKind.Await when _answer > 0:
            case NodeKind.CallFunction when from.IsAsyncCall:
                if (from == _root)
                    return new Location(_payload[output], null, null);
                break;
            case NodeKind.Action:
            case NodeKind.Flow:
            case NodeKind.CallFunction:
                if (_entry.ContainsKey(from) || _inline.Contains(from))
                    return new Location(Persistent(from, output), null, null);
                break;
        }
        if (_carried.TryGetValue((from, output), out var carried))
            return new Location(carried, null, null);
        return ToggleElsewhere(from) ? HeldFlag(from) : null;
    }

    // a Toggle this flow doesnt run reads its turn as it stands, like a Latch's state. watchers on it, drives and other
    // flows all see the one bool; in its own flow it stays what that run set -xlinka
    private bool ToggleElsewhere(ResolvedNode node)
        => node.Overload.Shape?.Kind == FlowShapeKind.Toggle && !_entry.ContainsKey(node) && !_inline.Contains(node);

    // a Latch or Toggle bool, its own global or for a shared one where the host keeps it on the object
    private Location HeldFlag(ResolvedNode node)
    {
        if (node.FlagKey < 0)
            return new Location(null, node.Globals, null);
        int held = _f.AddLocal(WasmValueType.I32);
        FlagGet(node);
        _f.LocalSet(held);
        return new Location(new[] { held }, null, null);
    }

    private string? Later()
    {
        if (_role == Role.Turn)
            return $"in a turn of {_root!.Id}, which waits";
        if (_role == Role.Done)
            return $"after {_root!.Id} finished waiting";
        if (_root?.IsDelay == true)
            return $"after the Delay {_root.Id}";
        if (_root?.IsAwait == true && _answer > 0)
            return $"in {_root.Id}'s answer";
        if (_root?.IsAsyncCall == true)
            return $"after the call {_root.Id} returned";
        return null;
    }

    // what follows a waiting loop reads the loop's own outputs as its last turn left them
    private Location? LoopPayload(ResolvedNode from, int output)
        => _role == Role.Done && from == _root && output < _payload.Length ? new Location(_payload[output], null, null) : null;

    // one waiting Function argument, lane by lane from what the host kept for the call
    private Location Argument(ResolvedNode function, int port)
    {
        var type = function.Overload.Outputs[port].Type;
        var locals = AllocateLanes(type);
        for (int lane = 0; lane < locals.Length; lane++)
        {
            _f.LocalGet(_word).I32Const(port).I32Const(lane).Call(_imports.Argument);
            switch (type.Lanes[lane])
            {
                case WasmValueType.I32:
                    _f.Op(WasmOp.I32WrapI64);
                    break;
                case WasmValueType.F32:
                    _f.Op(WasmOp.I32WrapI64).Op(WasmOp.F32ReinterpretI32);
                    break;
                case WasmValueType.F64:
                    _f.Op(WasmOp.F64ReinterpretI64);
                    break;
            }
            _f.LocalSet(locals[lane]);
        }
        return new Location(locals, null, null);
    }

    private int[][] Compute(ResolvedNode node)
    {
        if (_memo.TryGetValue(node, out var done))
            return done;
        if (_root != null && node.Kind == NodeKind.Read && node.Overload.Definition.Evaluation == Evaluation.Held)
            return ComputeHeld(node);

        var outputs = Lanes(node);
        if (Work(node, outputs))
            _memo[node] = outputs;
        return outputs;
    }

    private int[][] Lanes(ResolvedNode node)
    {
        var outputs = new int[node.Overload.Outputs.Count][];
        for (int o = 0; o < outputs.Length; o++)
            outputs[o] = AllocateLanes(node.Overload.Outputs[o].Type);
        return outputs;
    }

    // first read in the call fills the held value, later reads reuse it
    // whatever the first read computed on the way only exists on that path, forget it and recompute. easy to fuck up -xlinka
    private int[][] ComputeHeld(ResolvedNode node)
    {
        var held = HeldOf(node);
        var known = new List<KeyValuePair<ResolvedNode, int[][]>>(_memo);
        _f.LocalGet(held.Read).Op(WasmOp.I32Eqz);
        _f.If();
        bool worked = Work(node, held.Outputs);
        if (worked)
            _f.I32Const(1).LocalSet(held.Read);
        _f.End();
        _memo.Clear();
        foreach (var (key, value) in known)
            _memo[key] = value;
        if (worked)
            _memo[node] = held.Outputs;
        return held.Outputs;
    }

    private (int Read, int[][] Outputs) HeldOf(ResolvedNode node)
    {
        if (!_held.TryGetValue(node, out var held))
        {
            held = (_f.AddLocal(WasmValueType.I32), Lanes(node));
            _held[node] = held;
        }
        return held;
    }

    // loop's held reads, saved at loop start and restored every turn
    // so each turn rereads what it reads first and keeps what was read before the loop
    private (int Read, int Saved)[] SaveHolds(ResolvedNode loop)
    {
        var holds = TurnHolds(loop);
        foreach (var (read, saved) in holds)
            _f.LocalGet(read).LocalSet(saved);
        return holds;
    }

    private void RestoreHolds((int Read, int Saved)[] holds)
    {
        foreach (var (read, saved) in holds)
            _f.LocalGet(saved).LocalSet(read);
    }

    private (int Read, int Saved)[] TurnHolds(ResolvedNode loop)
    {
        if (_turnHolds.TryGetValue(loop, out var holds))
            return holds;
        var found = _root != null ? HeldIn(loop) : new List<ResolvedNode>();
        holds = new (int Read, int Saved)[found.Count];
        for (int i = 0; i < found.Count; i++)
            holds[i] = (HeldOf(found[i]).Read, _f.AddLocal(WasmValueType.I32));
        _turnHolds[loop] = holds;
        return holds;
    }

    // held reads a loop's condition and body could make, body followed to every end
    // over-counting only costs a copy per turn
    private static List<ResolvedNode> HeldIn(ResolvedNode loop)
    {
        var found = new List<ResolvedNode>();
        var seen = new HashSet<ResolvedNode>();
        var walked = new HashSet<ResolvedNode> { loop };
        var flows = new Stack<ResolvedNode>();
        var reads = new Stack<ResolvedNode>();

        void ReadsOf(ResolvedNode node)
        {
            reads.Push(node);
            while (reads.Count > 0)
            {
                var at = reads.Pop();
                foreach (var input in at.Inputs)
                {
                    if (input?.Node is not { } from || !seen.Add(from)
                        || from.Kind is not (NodeKind.Read or NodeKind.Value or NodeKind.Constant or NodeKind.Memory or NodeKind.EvaluateFunction))
                        continue;
                    if (from.Kind == NodeKind.Read && from.Overload.Definition.Evaluation == Evaluation.Held)
                        found.Add(from);
                    reads.Push(from);
                }
            }
        }

        ReadsOf(loop);
        if (loop.Exits[loop.Overload.Shape!.Exits[0]] is { } body)
            flows.Push(body);
        while (flows.Count > 0)
        {
            var node = flows.Pop();
            if (!walked.Add(node))
                continue;
            ReadsOf(node);
            foreach (var next in node.Exits)
            {
                if (next != null)
                    flows.Push(next);
            }
        }
        return found;
    }

    // false for a node in a data cycle, nothing computed and the error already reported
    private bool Work(ResolvedNode node, int[][] outputs)
    {
        if (!_computing.Add(node))
        {
            _error(node.Id, "is part of a data cycle");
            return false;
        }

        if (node.Overload.Pick != PickKind.None)
        {
            EmitPick(node, outputs);
            _computing.Remove(node);
            return true;
        }

        var inputs = MaterializeAll(node);
        if (node.Kind == NodeKind.Memory)
        {
            if (node.Overload.Shape!.Kind == FlowShapeKind.Follow)
                EmitFollow(node, inputs, outputs);
            else
                EmitFrameDelta(node, inputs, outputs);
            _computing.Remove(node);
            return true;
        }
        _f.Mark(node.Tag);
        bool folds = node.Overload.Folds != null;
        if (node.Kind == NodeKind.EvaluateFunction)
        {
            foreach (var input in inputs)
                Load(input);
            LoadStackTop();
            _f.Call(node.Function!.FunctionIndex);
            for (int o = outputs.Length - 1; o >= 0; o--)
            {
                for (int lane = outputs[o].Length - 1; lane >= 0; lane--)
                    _f.LocalSet(outputs[o][lane]);
            }
        }
        else if (node.Overload.InlineOpcode is byte opcode)
        {
            int lanes = node.Overload.Inputs[0].Type.LaneCount;
            for (int lane = 0; lane < lanes; lane++)
            {
                if (folds)
                {
                    LoadLane(inputs[0], lane);
                    for (int i = 1; i < inputs.Length; i++)
                    {
                        LoadLane(inputs[i], lane);
                        _f.Op(opcode);
                    }
                    _f.LocalSet(outputs[0][lane]);
                    continue;
                }
                foreach (var input in inputs)
                    LoadLane(input, lane);
                _f.Op(opcode).LocalSet(outputs[0][lane]);
            }
        }
        else if (node.Overload.InlineBody is { } body)
        {
            body(new WasmBodyWriter(_f, (input, lane) => LoadLane(inputs[input], lane), outputs));
        }
        else if (folds)
        {
            // pair's result stays on the stack as the next call's first input
            Load(inputs[0]);
            for (int i = 1; i < inputs.Length; i++)
            {
                Load(inputs[i]);
                PassUnwired(node.Overload.Folds ?? node.Overload, null);
                _f.Call(node.ImportIndex);
            }
            for (int lane = outputs[0].Length - 1; lane >= 0; lane--)
                _f.LocalSet(outputs[0][lane]);
        }
        else
        {
            foreach (var input in inputs)
                Load(input);
            PassUnwired(node.Overload, node);
            _f.Call(node.ImportIndex);
            for (int o = outputs.Length - 1; o >= 0; o--)
            {
                for (int lane = outputs[o].Length - 1; lane >= 0; lane--)
                    _f.LocalSet(outputs[o][lane]);
            }
        }

        _computing.Remove(node);
        return true;
    }

    // pick = only the picked input gets worked out, in its own branch straight into the output. whatever a branch
    // works out is forgotten after it so nothing outside reads a value that branch might not have made. a pick past
    // the end gives the default -xlinka
    private void EmitPick(ResolvedNode node, int[][] outputs)
    {
        var result = outputs[0];
        int choices = node.Inputs.Length - 1;
        var selector = Materialize(node, 0);
        _f.Mark(node.Tag);
        if (selector.Constant is { } fixedPick)
        {
            int chosen = node.Overload.Pick == PickKind.ByCondition
                ? (fixedPick.Value is true ? 0 : 1)
                : fixedPick.Value is int index ? index : -1;
            if ((uint)chosen < (uint)choices)
                Choose(chosen);
            else
                Clear();
            return;
        }
        if (node.Overload.Pick == PickKind.ByCondition)
        {
            Load(selector);
            _f.If();
            Choose(0);
            _f.Else();
            Choose(1);
            _f.End();
            return;
        }
        int picked = _f.AddLocal(WasmValueType.I32);
        Load(selector);
        _f.LocalSet(picked);
        Clear();
        _f.Block();
        for (int i = 0; i < choices; i++)
            _f.Block();
        var depths = new int[choices];
        for (int i = 0; i < choices; i++)
            depths[i] = i;
        _f.LocalGet(picked).BrTable(depths, choices);
        for (int i = 0; i < choices; i++)
        {
            _f.End();
            Choose(i);
            _f.Br(choices - 1 - i);
        }
        _f.End();

        void Choose(int choice)
        {
            var known = new List<KeyValuePair<ResolvedNode, int[][]>>(_memo);
            var value = Materialize(node, choice + 1);
            _f.Mark(node.Tag);
            Load(value);
            for (int lane = result.Length - 1; lane >= 0; lane--)
                _f.LocalSet(result[lane]);
            _memo.Clear();
            foreach (var (key, kept) in known)
                _memo[key] = kept;
        }

        void Clear()
        {
            Load(new Location(null, null, ConstantValue.Default(node.Overload.Outputs[0].Type)));
            for (int lane = result.Length - 1; lane >= 0; lane--)
                _f.LocalSet(result[lane]);
        }
    }

    private void Load(Location location)
    {
        int lanes = location.Locals?.Length ?? location.Globals?.Length ?? location.Constant!.Type.LaneCount;
        for (int lane = 0; lane < lanes; lane++)
            LoadLane(location, lane);
    }

    private void LoadLane(Location location, int lane)
    {
        if (location.Locals != null)
        {
            _f.LocalGet(location.Locals[lane]);
            return;
        }
        if (location.Globals != null)
        {
            _f.GlobalGet(location.Globals[lane]);
            return;
        }

        var constant = location.Constant!;
        var type = constant.Type;
        switch (type.Kind)
        {
            case ScriptTypeKind.Bool:
                _f.I32Const(constant.Value is true ? 1 : 0);
                break;
            case ScriptTypeKind.Int:
                _f.I32Const(constant.Value is int integer ? integer : 0);
                break;
            case ScriptTypeKind.Long:
                _f.I64Const(constant.Value is long wide ? wide : 0);
                break;
            case ScriptTypeKind.Float:
                _f.F32Const(constant.Value is float single ? single : 0f);
                break;
            case ScriptTypeKind.Double:
                _f.F64Const(constant.Value is double precise ? precise : 0d);
                break;
            case ScriptTypeKind.Vector:
            case ScriptTypeKind.Coded:
                {
                    ulong raw = constant.RawLanes[lane];
                    switch (type.Lanes[lane])
                    {
                        case WasmValueType.I32: _f.I32Const(LaneCodec.ToInt(raw)); break;
                        case WasmValueType.I64: _f.I64Const(LaneCodec.ToLong(raw)); break;
                        case WasmValueType.F32: _f.F32Const(LaneCodec.ToFloat(raw)); break;
                        default: _f.F64Const(LaneCodec.ToDouble(raw)); break;
                    }
                    break;
                }
            default:
                if (constant.Binding >= 0)
                    _f.I32Const(constant.Binding + 1);
                else if (constant.IsUnwired)
                    _f.I32Const(ScriptContextBase.UnwiredHandle);
                else if (constant.Value is string text)
                    _f.GlobalGet(_stringGlobal(text));
                else if (constant.Value is Uri or ScriptBigInt)
                    _f.GlobalGet(constant.Global);
                else
                    _f.I32Const(0);
                break;
        }
    }
}
