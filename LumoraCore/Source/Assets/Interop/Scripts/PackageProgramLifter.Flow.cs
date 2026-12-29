// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Scripts;

// the VM stack holds heap addresses and call return addresses
// calls push a return address then jump and returns copy that address before an indirect jump - xlinka
public sealed partial class PackageProgramLifter
{
    private const byte OpNop = 0, OpPush = 1, OpPop = 2, OpJumpIfFalse = 4, OpJump = 5, OpExtern = 6, OpAnnotation = 7, OpJumpIndirect = 8, OpCopy = 9;
    private const int MaxBlocks = 1 << 16;

    private readonly struct Instruction
    {
        public readonly int Pc;
        public readonly byte Op;
        public readonly uint Arg;

        public Instruction(int pc, byte op, uint arg)
        {
            Pc = pc;
            Op = op;
            Arg = arg;
        }

        public int Size => Op is OpNop or OpPop or OpCopy ? 4 : 8;
    }

    private enum StepKind : byte { Copy, Extern, Call }

    private sealed class Step
    {
        public StepKind Kind;
        public int Pc;
        public uint Dst, Src;
        public string Signature = string.Empty;
        public uint[] Args = System.Array.Empty<uint>();
        public int Callee;
        public Call? Shape;
    }

    private enum Exit : byte { Goto, Branch, Switch, Return, Fail }

    private sealed class Block
    {
        public int Start;
        public int Id;
        public int Depth;
        public readonly List<Step> Steps = new();
        public Exit Exit;
        public uint Test;
        public int Then, Else;
        public readonly List<(int Target, List<int> Cases)> Cases = new();
        public readonly List<Block> Successors = new();
        public readonly List<Block> Predecessors = new();
        public string? Problem;

        public List<Statement>? Body;
        public string? TestText;
    }

    private sealed class Function
    {
        public int Start;
        public bool Frame;
        public string Name = string.Empty;
        public readonly List<string> Exports = new();
        public readonly Dictionary<int, Block> Blocks = new();
        public readonly List<Block> Order = new();
        public Block? Entry;
        public string? Problem;
        public readonly HashSet<int> Callees = new();
        public readonly HashSet<uint> Touched = new();
        public readonly HashSet<uint> UsedLocals = new();
        public readonly List<(string Type, string Name)> Extra = new();
    }

    // a thing on the stack: a heap address, the marker a method starts with, or a comeback address a call pushed
    private readonly struct Item
    {
        public readonly byte Kind;
        public readonly uint Slot;
        public readonly uint Back;

        public Item(byte kind, uint slot, uint back)
        {
            Kind = kind;
            Slot = slot;
            Back = back;
        }

        public const byte Address = 0, Marker = 1, Comeback = 2;
    }

    private readonly Dictionary<int, Instruction> _instructions = new();
    private readonly HashSet<int> _leaders = new();
    private readonly Dictionary<int, Function> _functions = new();

    private bool Decode()
    {
        var code = _program.Code;
        int pc = 0;
        while (pc + 4 <= code.Length)
        {
            uint op = _program.Word(pc);
            if (op is 3 or > 9)
            {
                _result.Problems.Add($"an unknown instruction {op} at {pc}");
                return false;
            }
            uint arg = op is OpNop or OpPop or OpCopy ? 0u : _program.Word(pc + 4);
            var instruction = new Instruction(pc, (byte)op, arg);
            _instructions[pc] = instruction;
            pc += instruction.Size;
        }
        _result.Instructions = _instructions.Count;
        foreach (var instruction in _instructions.Values)
        {
            switch (instruction.Op)
            {
                case OpJump:
                case OpJumpIfFalse:
                    _leaders.Add((int)instruction.Arg);
                    _leaders.Add(instruction.Pc + 8);
                    break;
                case OpJumpIndirect:
                    _leaders.Add(instruction.Pc + 8);
                    break;
                case OpPush when Comeback(instruction.Arg) is { } back:
                    _leaders.Add((int)back);
                    break;
            }
        }
        // every entry, and the method start just after its stop marker, which calls jump to
        foreach (var (_, address) in _program.Entries)
        {
            _leaders.Add((int)address);
            if (EntryStart(address) is { Frame: true } framed)
                _leaders.Add(framed.Start);
        }
        // the code addresses a switch table jumps to
        foreach (var slot in _program.Heap.Values)
        {
            if (slot.Value.Kind != PackageProgramValueKind.Array || slot.Type != "System.UInt32[]")
                continue;
            foreach (var item in slot.Value.Items)
            {
                if (item.Kind == PackageProgramValueKind.Integer && item.Integer >= 0 && item.Integer < code.Length && item.Integer % 4 == 0)
                    _leaders.Add((int)item.Integer);
            }
        }
        return true;
    }

    // a slot holding the address a call comes back to: a code address right after a jump
    private readonly Dictionary<uint, uint?> _comebacks = new();

    private uint? Comeback(uint slot)
    {
        if (_comebacks.TryGetValue(slot, out var known))
            return known;
        uint? back = null;
        if (_program.Slot(slot) is { Value.Kind: PackageProgramValueKind.Integer } held && held.Type == "System.UInt32" && (held.Name == null || held.Name.StartsWith("__", StringComparison.Ordinal)))
        {
            long value = held.Value.Integer;
            if (value >= 8 && value < _program.Code.Length && value % 4 == 0 && _instructions.TryGetValue((int)value - 8, out var before) && before.Op == OpJump)
                back = (uint)value;
        }
        _comebacks[slot] = back;
        return back;
    }

    private bool IsStop(uint slot) => _program.Slot(slot) is { Value: { Kind: PackageProgramValueKind.Integer, Integer: 0xFFFFFFFF }, Type: "System.UInt32" } held
        && (held.Name == null || held.Name.StartsWith("__", StringComparison.Ordinal));

    // a method starts at an entry, after the push of the stop marker when the entry has one
    private (int Start, bool Frame) EntryStart(uint address)
    {
        if (_instructions.TryGetValue((int)address, out var first) && first.Op == OpPush && IsStop(first.Arg))
            return ((int)address + 8, true);
        return ((int)address, false);
    }

    private void FindFunctions()
    {
        var pending = new Queue<(int Start, bool Frame)>();
        foreach (var (name, address) in _program.Entries)
        {
            var (start, frame) = EntryStart(address);
            if (!_functions.TryGetValue(start, out var function))
            {
                function = new Function { Start = start, Frame = frame };
                _functions[start] = function;
                pending.Enqueue((start, frame));
            }
            function.Exports.Add(name);
        }
        while (pending.Count > 0)
        {
            var (start, _) = pending.Dequeue();
            var function = _functions[start];
            Explore(function);
            foreach (int callee in function.Callees)
            {
                if (_functions.ContainsKey(callee))
                    continue;
                _functions[callee] = new Function { Start = callee, Frame = true };
                pending.Enqueue((callee, true));
            }
        }
    }

    private void Explore(Function function)
    {
        var work = new Stack<(int Pc, List<Item> Stack)>();
        var start = new List<Item>();
        if (function.Frame)
            start.Add(new Item(Item.Marker, 0, 0));
        work.Push((function.Start, start));
        while (work.Count > 0)
        {
            var (pc, stack) = work.Pop();
            if (function.Blocks.TryGetValue(pc, out var seen))
            {
                if (seen.Depth != stack.Count)
                    seen.Problem ??= $"the stack is {seen.Depth} deep at {pc:X} one way and {stack.Count} another";
                continue;
            }
            if (function.Blocks.Count >= MaxBlocks)
            {
                function.Problem = "the method is larger than any method should be";
                return;
            }
            var block = new Block { Start = pc, Depth = stack.Count };
            function.Blocks[pc] = block;
            Walk(function, block, new List<Item>(stack), work);
        }
        function.Entry = function.Blocks.GetValueOrDefault(function.Start);
    }

    private void Walk(Function function, Block block, List<Item> stack, Stack<(int, List<Item>)> work)
    {
        int pc = block.Start;
        var returns = new HashSet<uint>();
        while (true)
        {
            if (pc != block.Start && _leaders.Contains(pc))
            {
                block.Exit = Exit.Goto;
                block.Then = pc;
                work.Push((pc, stack));
                return;
            }
            if (!_instructions.TryGetValue(pc, out var instruction))
            {
                // running off the end stops the machine, as a jump out of range does
                if (pc >= _program.Code.Length)
                    block.Exit = Exit.Return;
                else
                    Fail(block, $"no instruction at {pc:X}");
                return;
            }
            switch (instruction.Op)
            {
                case OpNop:
                case OpAnnotation:
                    break;
                case OpPush:
                    // the stop marker a method's start pushes, met on the way in from an entry that runs into a method
                    if (IsStop(instruction.Arg))
                        stack.Add(new Item(Item.Marker, instruction.Arg, 0));
                    else
                        stack.Add(Comeback(instruction.Arg) is { } back ? new Item(Item.Comeback, instruction.Arg, back) : new Item(Item.Address, instruction.Arg, 0));
                    function.Touched.Add(instruction.Arg);
                    break;
                case OpPop:
                    if (stack.Count == 0)
                    {
                        Fail(block, $"a pop on an empty stack at {pc:X}");
                        return;
                    }
                    stack.RemoveAt(stack.Count - 1);
                    break;
                case OpCopy:
                    {
                        if (stack.Count < 2)
                        {
                            Fail(block, $"a copy with too little on the stack at {pc:X}");
                            return;
                        }
                        var dst = stack[^1];
                        var src = stack[^2];
                        stack.RemoveRange(stack.Count - 2, 2);
                        if (dst.Kind != Item.Address)
                        {
                            Fail(block, $"a copy into something that is not a slot at {pc:X}");
                            return;
                        }
                        if (src.Kind == Item.Marker)
                            returns.Add(dst.Slot);
                        else
                        {
                            returns.Remove(dst.Slot);
                            block.Steps.Add(new Step { Kind = StepKind.Copy, Pc = pc, Dst = dst.Slot, Src = src.Slot });
                        }
                        break;
                    }
                case OpExtern:
                    {
                        if (_program.Slot(instruction.Arg)?.Value is not { Kind: PackageProgramValueKind.String, Text: { } signature })
                        {
                            Fail(block, $"an engine call with no name at {pc:X}");
                            return;
                        }
                        // the call takes what was pushed for it, back to the start of the method or a pushed comeback
                        int count = 0;
                        while (count < stack.Count && stack[stack.Count - 1 - count].Kind == Item.Address)
                            count++;
                        var shape = Shape(signature);
                        int want = shape.Expected;
                        // a call that takes no object, an operator or one of a class of static members, takes only its arguments
                        if (count == want + 1 && (KnownStack(signature) == want || IsStatic(shape)))
                            count = want;
                        if (count > want + 1)
                        {
                            // something pushed earlier waits under this call's arguments, for a call after it
                            count = KnownStack(signature) is { } stated && stated <= count ? stated
                                : TakesInstance(shape, stack[stack.Count - want - 1].Slot) ? want + 1 : want;
                        }
                        else if (count != want && count != want + 1)
                        {
                            Fail(block, $"{signature} at {pc:X} has {count} on the stack for it, it takes {want} or {want + 1}");
                            return;
                        }
                        var args = new uint[count];
                        for (int i = 0; i < count; i++)
                            args[i] = stack[stack.Count - count + i].Slot;
                        stack.RemoveRange(stack.Count - count, count);
                        block.Steps.Add(new Step { Kind = StepKind.Extern, Pc = pc, Signature = signature, Args = args, Shape = shape.WithInstance(count == want + 1) });
                        foreach (uint arg in args)
                            returns.Remove(arg);
                        break;
                    }
                case OpJumpIfFalse:
                    {
                        if (stack.Count == 0 || stack[^1].Kind != Item.Address)
                        {
                            Fail(block, $"a test with no slot at {pc:X}");
                            return;
                        }
                        block.Test = stack[^1].Slot;
                        stack.RemoveAt(stack.Count - 1);
                        block.Exit = Exit.Branch;
                        block.Then = pc + 8;
                        block.Else = (int)instruction.Arg;
                        if (OutOfRange(block.Else))
                            block.Else = -1;
                        if (block.Else >= 0)
                            work.Push((block.Else, new List<Item>(stack)));
                        work.Push((block.Then, stack));
                        return;
                    }
                case OpJump:
                    {
                        if (stack.Count > 0 && stack[^1].Kind == Item.Comeback && stack[^1].Back == pc + 8)
                        {
                            stack.RemoveAt(stack.Count - 1);
                            block.Steps.Add(new Step { Kind = StepKind.Call, Pc = pc, Callee = (int)instruction.Arg });
                            function.Callees.Add((int)instruction.Arg);
                            break;
                        }
                        if (OutOfRange((int)instruction.Arg))
                        {
                            block.Exit = Exit.Return;
                            return;
                        }
                        block.Exit = Exit.Goto;
                        block.Then = (int)instruction.Arg;
                        work.Push((block.Then, stack));
                        return;
                    }
                case OpJumpIndirect:
                    {
                        if (returns.Contains(instruction.Arg))
                        {
                            block.Exit = Exit.Return;
                            if (stack.Count != 0)
                                Fail(block, $"{stack.Count} left on the stack at the return at {pc:X}");
                            return;
                        }
                        if (SwitchTable(block, instruction.Arg) is { } table)
                        {
                            block.Exit = Exit.Switch;
                            var byTarget = new Dictionary<int, List<int>>();
                            for (int i = 0; i < table.Count; i++)
                            {
                                if (!byTarget.TryGetValue(table[i], out var cases))
                                {
                                    byTarget[table[i]] = cases = new List<int>();
                                    block.Cases.Add((table[i], cases));
                                }
                                cases.Add(i);
                            }
                            foreach (var (target, _) in block.Cases)
                                work.Push((target, new List<Item>(stack)));
                            return;
                        }
                        if (_program.Slot(instruction.Arg)?.Value is { Kind: PackageProgramValueKind.Integer } fixedTarget && OutOfRange((int)fixedTarget.Integer))
                        {
                            block.Exit = Exit.Return;
                            return;
                        }
                        Fail(block, $"a jump through a slot that holds no known address at {pc:X}");
                        return;
                    }
            }
            pc += instruction.Size;
        }
    }

    // the members a whole class of calls has with no object to call them on
    private static readonly HashSet<string> StaticModules = new(StringComparer.Ordinal)
    {
        "SystemConvert", "SystemMath", "UnityEngineMathf", "UnityEngineTime", "UnityEnginePhysics", "UnityEnginePhysics2D", "UnityEngineInput",
        "UnityEngineDebug", "UnityEngineRandom", "VRCSDKBaseNetworking", "VRCSDKBaseUtilities", "UnityEngineGraphics", "UnityEngineScreen",
        "UnityEngineApplication", "VRCInstantiate", "VRCSDKBaseVRCInstantiate", "VRCSDK3PersistencePlayerData", "VRCSDKBaseVRCShader",
        "UnityEngineRenderSettings", "VRCSDK3StringLoadingVRCStringDownloader", "VRCSDK3DataVRCJson", "UnityEngineJsonUtility",
        "UnityEngineGeometryUtility", "UnityEngineGUIUtility", "UnityEngineRectTransformUtility", "VRCSDKBaseVRCPlayerApi",
    };

    // the stack slot below arguments is the receiver only when its type matches the call
    // operators constructors and static classes have no receiver - xlinka
    private static bool IsStatic(Call shape)
        => shape.Name == "ctor" || shape.Name.StartsWith("op_", StringComparison.Ordinal)
            || StaticModules.Contains(shape.Module) && (shape.Module != "VRCSDKBaseVRCPlayerApi" || shape.Name is "GetPlayerById" or "GetPlayerCount" or "GetPlayers");

    private bool TakesInstance(Call shape, uint slot)
    {
        if (IsStatic(shape))
            return false;
        var type = _program.Slot(slot)?.Type ?? string.Empty;
        if (type.Length == 0)
            return false;
        if (Externize(type) == shape.Module || shape.Module == "SystemObject")
            return true;
        if (type.EndsWith("[]", StringComparison.Ordinal) && (shape.Module == "SystemArray" || shape.Module.EndsWith("Array", StringComparison.Ordinal)))
            return true;
        var wanted = _api.ByExtern(shape.Module);
        var held = ApiType(type);
        return wanted != null && held != null && held.IsA(wanted);
    }

    private bool OutOfRange(int target) => target < 0 || target >= _program.Code.Length || target % 4 != 0;

    private static void Fail(Block block, string why)
    {
        block.Exit = Exit.Fail;
        block.Problem ??= why;
    }

    // the jump table a switch reads: the engine call just before, reading an element of a constant table of addresses
    // into the slot jumped through. it is the switch's own step, so it leaves the block
    private List<int>? SwitchTable(Block block, uint through)
    {
        if (block.Steps.Count == 0 || block.Steps[^1] is not { Kind: StepKind.Extern } read || read.Args.Length != 3 || read.Args[2] != through
            || read.Signature != "SystemUInt32Array.__Get__SystemInt32__SystemUInt32")
            return null;
        if (_program.Slot(read.Args[0])?.Value is not { Kind: PackageProgramValueKind.Array } table || table.Items.Count == 0)
            return null;
        var targets = new List<int>();
        foreach (var item in table.Items)
        {
            if (item.Kind != PackageProgramValueKind.Integer || OutOfRange((int)item.Integer))
                return null;
            targets.Add((int)item.Integer);
        }
        block.Steps.RemoveAt(block.Steps.Count - 1);
        block.Test = read.Args[1];
        return targets;
    }

    // the blocks of each method linked up, in the order they come from its start
    private void Link(Function function)
    {
        foreach (var block in function.Blocks.Values)
        {
            void Edge(int target)
            {
                if (function.Blocks.TryGetValue(target, out var next))
                {
                    if (!block.Successors.Contains(next))
                        block.Successors.Add(next);
                    if (!next.Predecessors.Contains(block))
                        next.Predecessors.Add(block);
                }
            }
            switch (block.Exit)
            {
                case Exit.Goto:
                    Edge(block.Then);
                    break;
                case Exit.Branch:
                    Edge(block.Then);
                    if (block.Else >= 0)
                        Edge(block.Else);
                    break;
                case Exit.Switch:
                    foreach (var (target, _) in block.Cases)
                        Edge(target);
                    break;
            }
        }
        // reverse post order from the start
        var seen = new HashSet<Block>();
        var post = new List<Block>();
        var stack = new Stack<(Block Block, int Next)>();
        if (function.Entry != null)
        {
            stack.Push((function.Entry, 0));
            seen.Add(function.Entry);
        }
        while (stack.Count > 0)
        {
            var (block, next) = stack.Pop();
            if (next < block.Successors.Count)
            {
                stack.Push((block, next + 1));
                var successor = block.Successors[next];
                if (seen.Add(successor))
                    stack.Push((successor, 0));
                continue;
            }
            post.Add(block);
        }
        post.Reverse();
        for (int i = 0; i < post.Count; i++)
            post[i].Id = i;
        function.Order.AddRange(post);
        if (function.Problem == null && function.Blocks.Values.FirstOrDefault(b => b.Problem != null && b.Exit == Exit.Fail) is { } failed)
            function.Problem = failed.Problem;
    }
}
