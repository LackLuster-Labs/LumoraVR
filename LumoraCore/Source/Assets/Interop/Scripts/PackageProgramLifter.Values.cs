// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

// inline a scratch value only when its sole read immediately follows its sole write - xlinka
public sealed partial class PackageProgramLifter
{
    // ---------------------------------------------------------------- call shapes

    private sealed class Call
    {
        public string Module = string.Empty;
        public string Name = string.Empty;
        public string Return = "SystemVoid";
        public List<string> Parameters = new();
        public bool Generic;
        public bool IsInstance;

        public bool HasReturn => Return != "SystemVoid";
        public int Expected => Parameters.Count + (HasReturn ? 1 : 0) + (Generic ? 1 : 0);

        public Call WithInstance(bool instance) => new()
        {
            Module = Module,
            Name = Name,
            Return = Return,
            Parameters = Parameters,
            Generic = Generic,
            IsInstance = instance,
        };
    }

    private readonly Dictionary<string, Call> _shapes = new(StringComparer.Ordinal);

    private Call Shape(string signature)
    {
        if (_shapes.TryGetValue(signature, out var known))
            return known;
        var call = new Call();
        int dot = signature.IndexOf(".__", StringComparison.Ordinal);
        if (dot > 0)
        {
            call.Module = signature[..dot];
            var pieces = signature[(dot + 3)..].Split("__");
            call.Name = pieces[0];
            if (pieces.Length == 3)
            {
                call.Parameters = pieces[1].Length > 0 ? SplitTypes(pieces[1]) : new List<string>();
                call.Return = pieces[2];
            }
            else if (pieces.Length == 2)
            {
                if (call.Name.StartsWith("set_", StringComparison.Ordinal))
                    call.Parameters = new List<string> { pieces[1] };
                else
                    call.Return = pieces[1];
            }
            call.Generic = call.Return is "T" or "TArray" || call.Parameters.Any(p => p is "T" or "TArray");
        }
        _shapes[signature] = call;
        return call;
    }

    // the stack count the table states for a call, the one place the stack walk can be told what a call takes
    private int? KnownStack(string signature)
    {
        var shape = Shape(signature);
        if (_api.ByExtern(shape.Module) is not { } type || !type.Members.TryGetValue(shape.Name, out var members))
            return null;
        foreach (var member in members)
        {
            if (member.Signature == signature)
                return member.Parameters.Count + (member.Return == "SystemVoid" ? 0 : 1) + (member.IsStatic ? 0 : 1) + (shape.Generic ? 1 : 0);
        }
        return null;
    }

    // type names can contain underscores so consume the longest known name in a signature - xlinka
    private List<string> SplitTypes(string joined)
    {
        var bits = joined.Split('_');
        var result = new List<string>();
        for (int i = 0; i < bits.Length;)
        {
            int take = 1;
            for (int length = System.Math.Min(4, bits.Length - i); length > 1; length--)
            {
                if (KnownExtern(string.Join("_", bits, i, length)))
                {
                    take = length;
                    break;
                }
            }
            result.Add(string.Join("_", bits, i, take));
            i += take;
        }
        return result;
    }

    private bool KnownExtern(string name)
    {
        if (name.EndsWith("Ref", StringComparison.Ordinal) && name.Length > 3 && !_externNames.ContainsKey(name) && _api.ByExtern(name) == null)
            name = name[..^3];
        while (name.EndsWith("Array", StringComparison.Ordinal) && name.Length > 5 && !_externNames.ContainsKey(name) && _api.ByExtern(name) == null)
            name = name[..^5];
        return PackageScriptApi.Primitive(name) != null || _api.ByExtern(name) != null || _externNames.ContainsKey(name);
    }

    // ---------------------------------------------------------------- what a call does

    private static readonly HashSet<string> PureModules = new(StringComparer.Ordinal)
    {
        "SystemInt32", "SystemUInt32", "SystemInt16", "SystemUInt16", "SystemInt64", "SystemUInt64", "SystemByte", "SystemSByte", "SystemSingle",
        "SystemDouble", "SystemBoolean", "SystemString", "SystemChar", "SystemConvert", "SystemMath", "UnityEngineMathf", "UnityEngineVector2",
        "UnityEngineVector3", "UnityEngineVector4", "UnityEngineVector2Int", "UnityEngineVector3Int", "UnityEngineQuaternion", "UnityEngineColor",
        "UnityEngineColor32", "UnityEngineMatrix4x4", "UnityEngineRect", "UnityEngineBounds", "UnityEngineRay", "SystemType", "SystemObject",
    };

    // the structs a call changes in place when it is called on one
    private static readonly HashSet<string> ValueModules = new(StringComparer.Ordinal)
    {
        "UnityEngineVector2", "UnityEngineVector3", "UnityEngineVector4", "UnityEngineVector2Int", "UnityEngineVector3Int", "UnityEngineQuaternion",
        "UnityEngineColor", "UnityEngineColor32", "UnityEngineMatrix4x4", "UnityEngineRect", "UnityEngineBounds", "UnityEngineRay", "UnityEngineRaycastHit",
        "UnityEnginePlane", "UnityEngineKeyframe", "UnityEngineLayerMask", "VRCSDK3DataDataToken", "VRCSDKBaseVRCPlayerApiTrackingData",
        "UnityEngineParticleSystemEmitParams",
    };

    private enum Effect : byte { None, Reads, Changes }

    private static Effect EffectOf(Call call)
    {
        if (call.Name.StartsWith("set_", StringComparison.Ordinal))
            return Effect.Changes;
        if (PureModules.Contains(call.Module) && !(call.IsInstance && !call.HasReturn))
            return Effect.None;
        if (call.Name.StartsWith("get_", StringComparison.Ordinal) || call.Name is "Get" or "GetProgramVariable" or "GetProgramVariableType" or "Equals"
            or "GetComponent" or "GetComponentInChildren" or "GetComponentInParent" or "GetComponents" or "GetComponentsInChildren" or "GetComponentsInParent"
            or "ToString" or "IsValid" or "IsOwner" or "GetOwner" or "GetType" or "GetChild" or "Find" or "op_Equality" or "op_Inequality" or "op_Implicit"
            // a person's pose and state, read and never moved by the reading, so a value read before one may wait
            // for where it is used -xlinka
            or "GetTrackingData" or "GetBonePosition" or "GetBoneRotation" or "GetPosition" or "GetRotation" or "GetVelocity" or "IsUserInVR"
            or "IsPlayerGrounded" or "GetPlayerById" or "GetPlayerId" or "GetPlayerCount" or "GetValue" or "GetLength" or "CompareTag"
            or "GetWalkSpeed" or "GetRunSpeed" or "GetStrafeSpeed" or "GetJumpImpulse" or "GetGravityStrength")
            return Effect.Reads;
        return Effect.Changes;
    }

    // the argument positions a step reads and the slots it writes
    private (List<int> Reads, List<uint> Writes) Access(Step step)
    {
        var reads = new List<int>();
        var writes = new List<uint>();
        switch (step.Kind)
        {
            case StepKind.Copy:
                reads.Add(0);
                writes.Add(step.Dst);
                break;
            case StepKind.Extern:
                {
                    var call = step.Shape!;
                    int count = step.Args.Length;
                    int last = call.HasReturn ? count - 1 : count;
                    for (int i = 0; i < last; i++)
                        reads.Add(i);
                    if (call.HasReturn)
                        writes.Add(step.Args[count - 1]);
                    int first = call.IsInstance ? 1 : 0;
                    for (int i = 0; i < call.Parameters.Count; i++)
                    {
                        if (call.Parameters[i].EndsWith("Ref", StringComparison.Ordinal) && !KnownExtern(call.Parameters[i]) && first + i < count)
                            writes.Add(step.Args[first + i]);
                    }
                    if (call.IsInstance && count > 0 && ValueModules.Contains(call.Module) && (!call.HasReturn || call.Name.StartsWith("set_", StringComparison.Ordinal)))
                        writes.Add(step.Args[0]);
                    break;
                }
        }
        return (reads, writes);
    }

    private uint ReadSlot(Step step, int position) => step.Kind == StepKind.Copy ? step.Src : step.Args[position];

    // ---------------------------------------------------------------- liveness of a method's own values

    private sealed class Bits
    {
        public readonly ulong[] Words;

        public Bits(int size) => Words = new ulong[(size + 63) / 64];

        public bool this[int i]
        {
            get => (Words[i >> 6] & (1UL << (i & 63))) != 0;
            set
            {
                if (value)
                    Words[i >> 6] |= 1UL << (i & 63);
                else
                    Words[i >> 6] &= ~(1UL << (i & 63));
            }
        }

        public Bits Copy()
        {
            var copy = new Bits(Words.Length * 64);
            Array.Copy(Words, copy.Words, Words.Length);
            return copy;
        }

        public bool Or(Bits other)
        {
            bool changed = false;
            for (int i = 0; i < Words.Length; i++)
            {
                ulong before = Words[i];
                Words[i] |= other.Words[i];
                changed |= Words[i] != before;
            }
            return changed;
        }
    }

    private sealed class Liveness
    {
        public readonly Dictionary<uint, int> Index = new();
        public readonly Dictionary<Block, Bits> In = new(), Out = new();
        public readonly Dictionary<Block, List<Bits>> After = new();
    }

    private Liveness Live(Function function)
    {
        var live = new Liveness();
        foreach (var block in function.Order)
        {
            foreach (var step in block.Steps)
            {
                foreach (uint slot in StepSlots(step))
                {
                    if (_locals.Contains(slot) && !live.Index.ContainsKey(slot))
                        live.Index[slot] = live.Index.Count;
                }
            }
            if (block.Exit is Exit.Branch or Exit.Switch && _locals.Contains(block.Test) && !live.Index.ContainsKey(block.Test))
                live.Index[block.Test] = live.Index.Count;
        }
        int size = System.Math.Max(1, live.Index.Count);
        var gen = new Dictionary<Block, Bits>();
        var kill = new Dictionary<Block, Bits>();
        foreach (var block in function.Order)
        {
            var g = new Bits(size);
            var k = new Bits(size);
            if (block.Exit is Exit.Branch or Exit.Switch && live.Index.TryGetValue(block.Test, out int test))
                g[test] = true;
            for (int i = block.Steps.Count - 1; i >= 0; i--)
            {
                var step = block.Steps[i];
                var (reads, writes) = Access(step);
                foreach (uint w in writes)
                {
                    if (live.Index.TryGetValue(w, out int at) && !reads.Any(r => ReadSlot(step, r) == w))
                    {
                        k[at] = true;
                        g[at] = false;
                    }
                }
                foreach (int r in reads)
                {
                    if (live.Index.TryGetValue(ReadSlot(step, r), out int at))
                        g[at] = true;
                }
            }
            gen[block] = g;
            kill[block] = k;
            live.In[block] = new Bits(size);
            live.Out[block] = new Bits(size);
        }
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int b = function.Order.Count - 1; b >= 0; b--)
            {
                var block = function.Order[b];
                var output = live.Out[block];
                foreach (var next in block.Successors)
                    changed |= output.Or(live.In[next]);
                var input = output.Copy();
                for (int w = 0; w < input.Words.Length; w++)
                    input.Words[w] = (input.Words[w] & ~kill[block].Words[w]) | gen[block].Words[w];
                changed |= live.In[block].Or(input);
            }
        }
        foreach (var block in function.Order)
        {
            var after = new List<Bits>(new Bits[block.Steps.Count]);
            var now = live.Out[block].Copy();
            if (block.Exit is Exit.Branch or Exit.Switch && live.Index.TryGetValue(block.Test, out int test))
                now[test] = true;
            for (int i = block.Steps.Count - 1; i >= 0; i--)
            {
                after[i] = now.Copy();
                var step = block.Steps[i];
                var (reads, writes) = Access(step);
                foreach (uint w in writes)
                {
                    if (live.Index.TryGetValue(w, out int at))
                        now[at] = false;
                }
                foreach (int r in reads)
                {
                    if (live.Index.TryGetValue(ReadSlot(step, r), out int at))
                        now[at] = true;
                }
            }
            live.After[block] = after;
        }
        return live;
    }

    private static IEnumerable<uint> StepSlots(Step step)
    {
        if (step.Kind == StepKind.Copy)
        {
            yield return step.Src;
            yield return step.Dst;
        }
        foreach (uint arg in step.Args)
            yield return arg;
    }

    // ---------------------------------------------------------------- expressions

    private sealed class Value
    {
        public string Text = string.Empty;
        public Effect Effect;
        public readonly HashSet<uint> Reads = new();
        public bool Simple;
        public int Depth;

        // how tightly the text binds, the way the script's operators do: a name, call or bracketed whole binds most
        public int Precedence = Primary;
    }

    private const int Primary = 100, UnaryPrecedence = 13;

    // how deep a folded expression may grow before its value is kept in a variable instead, so a long chain of joins
    // stays readable and inside what the text reader takes
    private const int MaxFoldDepth = 10;

    private sealed class Pending
    {
        public string Text = string.Empty;
        public Value? Folded;
        public uint Target;
        public bool Foldable;
        public bool Removed;
        public Effect Effect;
        public readonly HashSet<uint> Reads = new();
        public readonly HashSet<uint> Writes = new();
    }

    private void Build(Function function)
    {
        var live = Live(function);
        foreach (var block in function.Order)
            BuildBlock(function, block, live);
    }

    private void BuildBlock(Function function, Block block, Liveness live)
    {
        var list = new List<Pending>();
        var lastDef = new Dictionary<uint, Pending>();
        var after = live.After[block];
        bool Dead(uint slot, Bits bits) => _locals.Contains(slot) && live.Index.TryGetValue(slot, out int at) && !bits[at];

        Value Take(uint slot, Bits liveAfter, int timesRead, bool first)
        {
            if (timesRead == 1 && lastDef.TryGetValue(slot, out var def) && def.Foldable && !def.Removed && def.Folded != null && Dead(slot, liveAfter)
                && (def.Folded.Effect != Effect.Changes || first) && def.Folded.Depth <= MaxFoldDepth)
            {
                def.Removed = true;
                lastDef.Remove(slot);
                return def.Folded;
            }
            if (lastDef.TryGetValue(slot, out var used))
                used.Foldable = false;
            return Read(slot);
        }

        void Append(Pending pending)
        {
            // a statement put after an unread value that it could change keeps that value where it is
            foreach (var (slot, def) in lastDef.ToList())
            {
                if (!def.Foldable || def.Removed || ReferenceEquals(def, pending))
                    continue;
                var folded = def.Folded!;
                // a call that changes things can change this behaviour's own fields too, by name or by what it runs
                bool conflict = folded.Effect == Effect.Changes
                    || pending.Effect == Effect.Changes && (folded.Effect == Effect.Reads || folded.Reads.Any(r => !_locals.Contains(r)))
                    || folded.Reads.Overlaps(pending.Writes);
                if (conflict)
                    def.Foldable = false;
            }
            list.Add(pending);
        }

        // the items put into a format's argument array, so the format can take them as its own arguments
        var formatItems = new Dictionary<uint, Dictionary<long, (Pending Set, Value Item)>>();
        for (int i = 0; i < block.Steps.Count; i++)
        {
            var step = block.Steps[i];
            var liveAfter = after[i];
            var (reads, writes) = Access(step);
            bool formatSet = step.Kind == StepKind.Extern && step.Signature == FormatSet && step.Args.Length == 3 && IsFormatArray(step.Args[0])
                && _program.Slot(step.Args[1]) is { Value.Kind: PackageProgramValueKind.Integer } && IsConstant(step.Args[1]);
            bool format = step.Kind == StepKind.Extern && step.Signature == FormatCall && step.Args.Length == 3 && IsFormatArray(step.Args[1]);
            foreach (uint slot in StepSlots(step))
            {
                if (formatItems.ContainsKey(slot) && !(formatSet && slot == step.Args[0]) && !(format && slot == step.Args[1]))
                    formatItems.Remove(slot);
            }
            var counts = new Dictionary<uint, int>();
            foreach (int r in reads)
                counts[ReadSlot(step, r)] = counts.GetValueOrDefault(ReadSlot(step, r)) + 1;
            // the values read are folded in from the last, so what was worked out first is still worked out first
            var args = new Value?[step.Kind == StepKind.Copy ? 1 : step.Args.Length];
            var writtenHere = new HashSet<uint>(writes);
            for (int r = reads.Count - 1; r >= 0; r--)
            {
                int position = reads[r];
                uint slot = ReadSlot(step, position);
                // a slot the call writes back through cannot be anything but the variable itself
                // a value that changes things folds in only where nothing read before it could see the change
                bool first = true;
                for (int earlier = 0; earlier < r; earlier++)
                {
                    uint before = ReadSlot(step, reads[earlier]);
                    if (!IsConstant(before) && !IsSelf(before))
                        first = false;
                }
                args[position] = writtenHere.Contains(slot) ? Read(slot) : Take(slot, liveAfter, counts[slot], first);
                if (writtenHere.Contains(slot) && lastDef.TryGetValue(slot, out var used))
                    used.Foldable = false;
            }
            var pending = format && FormatCallText(step, args, formatItems, liveAfter, Dead) is { } formatted ? formatted
                : StepStatement(function, step, args, liveAfter, Dead);
            if (pending == null)
                continue;
            if (formatSet)
            {
                if (!formatItems.TryGetValue(step.Args[0], out var items))
                    formatItems[step.Args[0]] = items = new Dictionary<long, (Pending, Value)>();
                items[_program.Slot(step.Args[1])!.Value.Integer] = (pending, args[2]!);
            }
            foreach (uint w in writes)
                pending.Writes.Add(w);
            Append(pending);
            // a call that changes things between the puts and the format could change what a put item reads
            if (pending.Effect == Effect.Changes && !formatSet)
            {
                foreach (var (array, items) in formatItems.ToList())
                {
                    if (items.Values.Any(item => item.Item.Effect != Effect.None))
                        formatItems.Remove(array);
                }
            }
            if (pending.Folded != null)
            {
                if (lastDef.TryGetValue(pending.Target, out var older))
                    older.Foldable = false;
                lastDef[pending.Target] = pending;
            }
            else
            {
                foreach (uint w in writes)
                    lastDef.Remove(w);
            }
        }
        if (block.Exit is Exit.Branch or Exit.Switch)
        {
            var outBits = live.Out[block];
            var test = Take(block.Test, outBits, 1, true);
            block.TestText = test.Text;
            foreach (uint slot in test.Reads)
            {
                if (_locals.Contains(slot))
                    function.UsedLocals.Add(slot);
            }
        }
        var body = new List<Statement>();
        foreach (var pending in list)
        {
            if (pending.Removed)
                continue;
            body.Add(new Line(pending.Text));
            foreach (uint slot in pending.Reads.Concat(pending.Writes))
            {
                if (_locals.Contains(slot))
                    function.UsedLocals.Add(slot);
            }
        }
        block.Body = body;
    }

    private const string FormatSet = "SystemObjectArray.__Set__SystemInt32_SystemObject__SystemVoid";
    private const string FormatCall = "SystemString.__Format__SystemString_SystemObjectArray__SystemString";

    // the array the compiler builds a format's arguments in: one of its own, made once, never put anywhere else
    private bool IsFormatArray(uint slot) => _program.Slot(slot) is { Name: { } name, Value: { Kind: PackageProgramValueKind.Array } held }
        && name.StartsWith("__gintnl_SystemObjectArray", StringComparison.Ordinal) && !_written.Contains(slot) && held.Items.Count is > 0 and <= 32;

    // a format whose every argument was put into its array in this block, as a format taking those arguments, the
    // puts into the array gone
    private Pending? FormatCallText(Step step, Value?[] args, Dictionary<uint, Dictionary<long, (Pending Set, Value Item)>> formatItems, Bits liveAfter,
        Func<uint, Bits, bool> dead)
    {
        uint array = step.Args[1];
        int count = _program.Slot(array)!.Value.Items.Count;
        if (!formatItems.TryGetValue(array, out var items) || items.Count != count)
            return null;
        var parts = new List<string> { args[0]?.Text ?? Read(step.Args[0]).Text };
        var value = new Value { Effect = Effect.None };
        for (long k = 0; k < count; k++)
        {
            if (!items.TryGetValue(k, out var item) || item.Set.Removed || item.Item.Effect == Effect.Changes)
                return null;
            parts.Add(item.Item.Text);
            value.Reads.UnionWith(item.Item.Reads);
            if (item.Item.Effect > value.Effect)
                value.Effect = item.Item.Effect;
            value.Depth = System.Math.Max(value.Depth, item.Item.Depth + 1);
        }
        foreach (var (set, _) in items.Values)
            set.Removed = true;
        formatItems.Remove(array);
        value.Text = "string.Format(" + string.Join(", ", parts) + ")";
        uint target = step.Args[2];
        if (dead(target, liveAfter))
            return null;
        return Assignment(target, value);
    }

    // one step as a statement, or a value held back to fold into the step that reads it
    private Pending? StepStatement(Function function, Step step, Value?[] args, Bits liveAfter, Func<uint, Bits, bool> dead)
    {
        switch (step.Kind)
        {
            case StepKind.Copy:
                {
                    var value = Converted(args[0]!, SlotType(step.Src), SlotType(step.Dst));
                    if (dead(step.Dst, liveAfter))
                        return null;
                    return Assignment(step.Dst, value);
                }
            case StepKind.Call:
                {
                    var callee = _functions.GetValueOrDefault(step.Callee);
                    var pending = new Pending { Text = (callee?.Name ?? "Lifted" + step.Callee.ToString("X4", CultureInfo.InvariantCulture)) + "();", Effect = Effect.Changes };
                    return pending;
                }
        }
        var call = step.Shape!;
        var made = CallText(step, call, args);
        if (made == null)
        {
            _result.Problems.Add($"{function.Name}: {step.Signature} has no script form");
            return new Pending { Text = "// " + step.Signature, Effect = Effect.Changes };
        }
        var (text, isStatement, precedence) = made.Value;
        var effect = EffectOf(call);
        var result = new Value { Text = text, Effect = effect, Precedence = precedence };
        foreach (var a in args)
        {
            if (a == null)
                continue;
            result.Depth = System.Math.Max(result.Depth, a.Depth + 1);
            result.Reads.UnionWith(a.Reads);
            if (a.Effect > result.Effect)
                result.Effect = a.Effect;
        }
        if (!call.HasReturn || isStatement)
            return Plain(text, result);
        uint target = step.Args[^1];
        if (dead(target, liveAfter))
            return result.Effect == Effect.Changes ? Plain(text, result) : null;
        var typed = Converted(result, ReturnType(call, step), SlotType(target));
        return Assignment(target, typed);
    }

    private static Pending Plain(string text, Value value)
    {
        var pending = new Pending { Text = text + ";", Effect = value.Effect == Effect.None ? Effect.Reads : value.Effect };
        pending.Reads.UnionWith(value.Reads);
        return pending;
    }

    private Pending Assignment(uint target, Value value)
    {
        var pending = new Pending { Text = Name(target) + " = " + value.Text + ";", Target = target, Effect = value.Effect };
        pending.Reads.UnionWith(value.Reads);
        if (_locals.Contains(target))
        {
            pending.Folded = value;
            pending.Foldable = true;
        }
        return pending;
    }

    // a slot read as script text: a constant's value, this behaviour's own object, or the variable's name
    private Value Read(uint slot)
    {
        var value = new Value { Simple = true };
        if (IsSelf(slot))
        {
            value.Text = SelfText(_program.Slot(slot)!.Value.Text);
            return value;
        }
        if (IsConstant(slot))
        {
            value.Text = Literal(_program.Slot(slot)!, out _);
            if (value.Text.StartsWith('-'))
                value.Precedence = UnaryPrecedence;
            return value;
        }
        value.Text = Name(slot);
        value.Reads.Add(slot);
        return value;
    }

    private static string SelfText(string? type) => type switch
    {
        "UnityEngine.GameObject" => "gameObject",
        "UnityEngine.Transform" => "transform",
        _ => "this",
    };

    // a value carried into a slot of another type: a cast where the script needs one
    private Value Converted(Value value, string from, string to)
    {
        if (from == to || to.Length == 0 || from.Length == 0 || to is "System.Object" or "System.Enum" or "System.ValueType" || value.Text == "null")
            return value;
        // a value already of the type, or of one made from it, needs no cast, and every engine object is an object
        if (ApiType(from) is { } held && ApiType(to) is { } wanted && held.IsA(wanted) || to == "UnityEngine.Object" && !IsNumber(from) && from != "System.Boolean")
            return value;
        if (IsNumber(from) && IsNumber(to) && value.Simple && IsNumberLiteral(value.Text))
            return value;
        var cast = new Value { Text = "((" + TypeText(to) + ")" + Wrap(value.Text) + ")", Effect = value.Effect, Depth = value.Depth + 1 };
        cast.Reads.UnionWith(value.Reads);
        return cast;
    }

    private static bool IsNumber(string type) => type is "System.Int32" or "System.UInt32" or "System.Int16" or "System.UInt16" or "System.Byte" or "System.SByte"
        or "System.Int64" or "System.UInt64" or "System.Single" or "System.Double";

    private static bool IsNumberLiteral(string text) => text.Length > 0 && (char.IsDigit(text[0]) || text[0] == '-' && text.Length > 1 && char.IsDigit(text[1]));

    private static string Wrap(string text)
    {
        if (text.Length == 0)
            return text;
        bool plain = true;
        foreach (char c in text)
        {
            if (!(char.IsLetterOrDigit(c) || c is '_' or '.'))
            {
                plain = false;
                break;
            }
        }
        return plain || text[0] == '(' && Closes(text) ? text : "(" + text + ")";
    }

    // the text is one bracketed whole
    private static bool Closes(string text)
    {
        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '\\')
                    i++;
                else if (c == '"')
                    quoted = false;
                continue;
            }
            if (c == '"')
                quoted = true;
            else if (c == '(')
                depth++;
            else if (c == ')' && --depth == 0 && i != text.Length - 1)
                return false;
        }
        return depth == 0;
    }

    // ---------------------------------------------------------------- engine calls as script text

    private (string Text, bool Statement, int Precedence)? CallText(Step step, Call call, Value?[] args)
    {
        if (CallBody(step, call, args) is not { } made)
            return null;
        return (made.Text, made.Statement, made.Precedence ?? Primary);
    }

    private (string Text, bool Statement, int? Precedence)? CallBody(Step step, Call call, Value?[] args)
    {
        int count = step.Args.Length;
        int first = call.IsInstance ? 1 : 0;
        int paramEnd = first + call.Parameters.Count;
        string? receiver = call.IsInstance ? Receiver(step, call, args[0]!) : null;
        var parameters = new List<string>();
        for (int i = 0; i < call.Parameters.Count && first + i < count; i++)
        {
            var type = call.Parameters[i];
            var text = args[first + i]?.Text ?? Name(step.Args[first + i]);
            if (type.EndsWith("Ref", StringComparison.Ordinal) && !KnownExtern(type))
                text = (call.Name.StartsWith("Try", StringComparison.Ordinal) || call.Name.Contains("Out", StringComparison.Ordinal) ? "out " : "ref ") + Name(step.Args[first + i]);
            parameters.Add(text);
        }
        string? typeArgument = null;
        if (call.Generic)
        {
            int at = call.HasReturn ? count - 2 : count - 1;
            if (at >= 0 && _program.Slot(step.Args[at])?.Value is { Kind: PackageProgramValueKind.Type, Text: { } typeName })
                typeArgument = TypeText(typeName);
            else
                return null;
            // a generic call's own parameters are the ones before the type
            parameters = parameters.Take(System.Math.Max(0, at - first)).ToList();
        }
        var owner = TypeOfModule(call.Module);
        var name = call.Name;
        // a token is the value it holds, either way round
        if (name is "op_Implicit" or "op_Explicit" && (call.Return == "VRCSDK3DataDataToken" || call.Module == "VRCSDK3DataDataToken" && call.Parameters.FirstOrDefault() == "VRCSDK3DataDataToken")
            && (receiver ?? parameters.FirstOrDefault()) is { } token)
            return (token, false, null);
        // a value told equal to another of its own kind, an enum, a number, text or an engine object, is ==
        if (name == "Equals" && call.IsInstance && parameters.Count == 1 && call.Return == "SystemBoolean" && receiver != null && PlainEquality(SlotType(step.Args[0])))
            return ("(" + receiver + " == " + parameters[0] + ")", false, null);
        // an object read as a test is whether it is there
        if (name == "op_Implicit" && call.Return == "SystemBoolean" && call.Module == "UnityEngineObject" && (receiver ?? parameters.FirstOrDefault()) is { } tested)
            return ("(" + Wrap(tested) + " != null)", false, null);
        if (name is "op_Implicit" or "op_Explicit")
        {
            var operand = receiver ?? parameters.FirstOrDefault();
            var to = DotnetOfExtern(call.Return);
            return operand != null && to != null ? ("((" + TypeText(to) + ")" + Wrap(operand) + ")", false, null) : null;
        }
        if (name.StartsWith("op_", StringComparison.Ordinal))
        {
            var operands = new List<Value>();
            for (int i = 0; i < call.Parameters.Count + first && i < count; i++)
                operands.Add(args[i] ?? Read(step.Args[i]));
            return Operator(name, operands, call) is { } op ? (op.Text, false, op.Precedence) : null;
        }
        if (name == "ctor")
        {
            if (call.Module.EndsWith("Array", StringComparison.Ordinal) && parameters.Count == 1 && _api.ByExtern(call.Module) == null)
                return ("new " + ArrayElementText(call.Module) + "[" + parameters[0] + "]", false, null);
            return ("new " + owner + "(" + string.Join(", ", parameters) + ")", false, null);
        }
        if (call.Module == "SystemConvert" && !call.IsInstance && parameters.Count == 1 && Conversion(name, call.Parameters[0], parameters[0]) is { } converted)
            return (converted, false, null);
        // a text, or a web address held as one, is its own text
        if (name == "ToString" && receiver != null && parameters.Count == 0 && SlotType(step.Args[0]) is "System.String" or "VRC.SDKBase.VRCUrl")
            return (receiver, false, null);
        var on = receiver ?? owner;
        if (name == "Get" && call.Module.EndsWith("Array", StringComparison.Ordinal) && parameters.Count == 1 && receiver != null)
            return (receiver + "[" + parameters[0] + "]", false, null);
        if (name == "Set" && call.Module.EndsWith("Array", StringComparison.Ordinal) && parameters.Count == 2 && receiver != null)
            return (receiver + "[" + parameters[0] + "] = " + parameters[1], true, null);
        if (name.StartsWith("get_", StringComparison.Ordinal))
        {
            if (parameters.Count == 0)
                return (on + "." + name[4..], false, null);
            if (name == "get_Item")
                return (on + "[" + string.Join(", ", parameters) + "]", false, null);
        }
        if (name.StartsWith("set_", StringComparison.Ordinal))
        {
            if (parameters.Count == 1)
                return (on + "." + name[4..] + " = " + parameters[0], true, null);
            if (name == "set_Item" && parameters.Count == 2)
                return (on + "[" + parameters[0] + "] = " + parameters[1], true, null);
        }
        var generic = typeArgument != null ? "<" + typeArgument + ">" : string.Empty;
        // a by-name read of a field other programs hold an object in reads as that object, so a test of whether it
        // is there has something to test
        if (name == "GetProgramVariable" && receiver != null && parameters.Count == 1 && call.Return == "SystemObject" && count >= 2
            && _program.Slot(step.Args[1])?.Value is { Kind: PackageProgramValueKind.String, Text: { } variable } && _fieldTypes?.GetValueOrDefault(variable) is { } held)
            return ("((" + TypeText(held) + ")(" + on + ".GetProgramVariable(" + parameters[0] + ")))", false, null);
        return (on + "." + name + generic + "(" + string.Join(", ", parameters) + ")", false, null);
    }

    private static readonly Dictionary<string, string> ConvertTargets = new(StringComparer.Ordinal)
    {
        ["ToInt32"] = "int",
        ["ToInt16"] = "short",
        ["ToUInt16"] = "ushort",
        ["ToByte"] = "byte",
        ["ToSByte"] = "sbyte",
        ["ToUInt32"] = "uint",
        ["ToInt64"] = "long",
        ["ToUInt64"] = "ulong",
        ["ToSingle"] = "float",
        ["ToDouble"] = "double",
    };

    // a conversion call as the cast it stands for. a whole number from a number with a fraction is cut toward zero
    // first when the compiler wrote a cast, so that pair is the cast itself; a bare one rounds -xlinka
    private static string? Conversion(string name, string from, string argument)
    {
        bool fraction = from is "SystemSingle" or "SystemDouble";
        bool whole = from is "SystemInt32" or "SystemInt16" or "SystemUInt16" or "SystemByte" or "SystemSByte" or "SystemUInt32" or "SystemInt64" or "SystemUInt64";
        if (name == "ToBoolean")
            return fraction || whole ? "(" + Wrap(argument) + " != 0)" : from == "SystemBoolean" ? argument : null;
        if (name == "ToString" && from != "SystemObject")
            return Wrap(argument) + ".ToString()";
        if (!ConvertTargets.TryGetValue(name, out var target))
            return null;
        bool integer = target is not ("float" or "double");
        if (from == "SystemBoolean")
            return "(" + Wrap(argument) + " ? 1 : 0)";
        if (fraction && integer)
        {
            if (Inside(argument, "System.Math.Truncate(") is { } cut)
                return "((" + target + ")" + Wrap(cut) + ")";
            return "((" + target + ")System.Math.Round(" + argument + "))";
        }
        if (fraction || whole || from == "SystemObject")
            return "((" + target + ")" + Wrap(argument) + ")";
        return null;
    }

    // the argument of a call text that is that call and nothing else
    private static string? Inside(string text, string prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(')'))
            return null;
        var rest = "(" + text[prefix.Length..];
        return Closes(rest) ? rest[1..^1] : null;
    }

    private bool PlainEquality(string type)
    {
        if (type.Length == 0 || type.EndsWith("[]", StringComparison.Ordinal))
            return false;
        if (Keywords.ContainsKey(type) && type != "System.Object")
            return true;
        var api = ApiType(type);
        if (api?.EnumValues != null)
            return true;
        if (api != null && api.Loom is "slot" or "material" or "texture" or "mesh" or "audioclip" or "user")
            return true;
        // a type the table does not know, made with whole numbers in the program, is an enum
        return api == null && _program.Heap.Values.Any(s => s.Type == type && s.Value.Kind == PackageProgramValueKind.Integer);
    }

    // the thing an instance call is made on, cast to the call's own type when the slot is of another the script would
    // not find the member on
    private string Receiver(Step step, Call call, Value value)
    {
        var text = Wrap(value.Text);
        if (call.Module.EndsWith("Array", StringComparison.Ordinal) && call.Name is "Get" or "Set" or "get_Length")
            return text;
        var slotType = IsSelf(step.Args[0]) ? SelfType(step.Args[0]) : SlotType(step.Args[0]);
        var wanted = _api.ByExtern(call.Module);
        if (wanted == null)
            return text;
        var held = ApiType(slotType);
        if (held != null && held.IsA(wanted))
            return text;
        if (IsSelf(step.Args[0]) && text == "this" && wanted.Loom == "slot" && wanted.IsA(_api.Find("UnityEngine.Behaviour")!))
            return text;
        return "((" + wanted.Name + ")" + text + ")";
    }

    private string SelfType(uint slot) => _program.Slot(slot)?.Value.Text switch
    {
        "UnityEngine.GameObject" => "UnityEngine.GameObject",
        "UnityEngine.Transform" => "UnityEngine.Transform",
        _ => "VRC.Udon.UdonBehaviour",
    };

    private string ReturnType(Call call, Step step)
    {
        if (call.Generic)
        {
            int at = call.HasReturn ? step.Args.Length - 2 : step.Args.Length - 1;
            if (at >= 0 && _program.Slot(step.Args[at])?.Value is { Kind: PackageProgramValueKind.Type, Text: { } typeName })
                return call.Return == "TArray" ? typeName + "[]" : typeName;
        }
        // an element read off an array is of the array's own element type, whatever table the read went through
        if (call.Name == "Get" && call.IsInstance && call.Module.EndsWith("Array", StringComparison.Ordinal) && SlotType(step.Args[0]) is { } array
            && array.EndsWith("[]", StringComparison.Ordinal))
            return array[..^2];
        return DotnetOfExtern(call.Return) ?? string.Empty;
    }

    // an operand in brackets only where it binds looser than the operator it sits under
    private static string Operand(Value value, int need) => value.Precedence >= need ? value.Text : "(" + value.Text + ")";

    private static (string Text, int Precedence)? Operator(string name, List<Value> operands, Call call)
    {
        (string, int)? Binary(string op, int level) => operands.Count == 2 ? (Operand(operands[0], level) + " " + op + " " + Operand(operands[1], level + 1), level) : null;
        (string, int)? Unary(string op) => operands.Count == 1 ? (op + Operand(operands[0], UnaryPrecedence), UnaryPrecedence) : null;
        return name switch
        {
            "op_Addition" => Binary("+", 11),
            "op_Subtraction" => Binary("-", 11),
            "op_Multiply" or "op_Multiplication" => Binary("*", 12),
            "op_Division" => Binary("/", 12),
            "op_Modulus" or "op_Remainder" => Binary("%", 12),
            "op_Equality" => Binary("==", 8),
            "op_Inequality" => Binary("!=", 8),
            "op_GreaterThan" => Binary(">", 9),
            "op_GreaterThanOrEqual" => Binary(">=", 9),
            "op_LessThan" => Binary("<", 9),
            "op_LessThanOrEqual" => Binary("<=", 9),
            "op_ConditionalAnd" => Binary("&&", 4),
            "op_ConditionalOr" => Binary("||", 3),
            "op_LogicalAnd" or "op_BitwiseAnd" => Binary("&", 7),
            "op_LogicalOr" or "op_BitwiseOr" => Binary("|", 5),
            "op_LogicalXor" or "op_ExclusiveOr" or "op_ConditionalXor" => Binary("^", 6),
            "op_LeftShift" => Binary("<<", 10),
            "op_RightShift" => Binary(">>", 10),
            "op_UnaryNegation" when call.Return == "SystemBoolean" => Unary("!"),
            "op_UnaryNegation" or "op_UnaryMinus" => Unary("-"),
            "op_UnaryPlus" => operands.Count == 1 ? (operands[0].Text, operands[0].Precedence) : null,
            "op_LogicalNot" => Unary("!"),
            "op_OnesComplement" => Unary("~"),
            _ => null,
        };
    }
}
