// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// behaviour graphs sit beneath their objects and class tags identify them
// derive cross-script function names from the class so independently converted callers agree - xlinka
public sealed partial class PackageScriptLowerer
{
    private const string ScriptRun = "RunScriptFunction";
    private const string NamedEventName = "NamedEvent";
    private const string NamedEventPort = "eventName";

    private FunctionSlot? _named;
    private int _later;

    // ---------------------------------------------------------------- names

    // a Function's name: a plain identifier, never a node's class, which a call would read as that node
    private string PlainFunctionName(string wanted)
    {
        var plain = wanted.TrimStart('_');
        if (plain.Length == 0 || !char.IsAsciiLetter(plain[0]))
            plain = "m" + plain;
        if (_registry.TryGetDefinition(plain, out _))
            plain = "Do" + plain;
        return plain;
    }

    private string FunctionName(string wanted)
    {
        var plain = PlainFunctionName(wanted);
        var name = plain;
        for (int n = 2; !_functionNames.Add(name) || !_symbols.Add(name); n++)
            name = plain + "_" + n.ToString(CultureInfo.InvariantCulture);
        return name;
    }

    // ports as Run Script Function and the Function itself spell them
    private string SignatureOf(FunctionSlot fn)
    {
        var inputs = fn.Parameters.Where(p => p.Modifier != "out").SelectMany(p => PartsParameter(p.Type, p.Modifier)
            ? PartPorts(p.Port, p.Type).Select(part => part.Port + ":" + part.Loom)
            : new[] { p.Port + ":" + p.Type.Loom });
        var outputs = fn.Results.Select(r => r.Port + ":" + r.Type.Loom);
        return string.Join(",", inputs) + Lumora.Script.FunctionSignature.Bar + string.Join(",", outputs);
    }

    // ---------------------------------------------------------------- what other scripts see of a class

    // another class's Functions as its own conversion will name them, worked out from its declarations alone and kept
    // with the program for every script that calls it
    private PackageScriptLowerer FaceOf(PackageScriptClass other)
    {
        if (ReferenceEquals(other, _class))
            return this;
        lock (_program.Faces)
        {
            if (_program.Faces.TryGetValue(other, out var known))
                return (PackageScriptLowerer)known;
            var face = new PackageScriptLowerer(_program, _api, _registry, other, new PackageScriptInstance { ObjectName = other.Name });
            face.DeclareFunctions();
            _program.Faces[other] = face;
            return face;
        }
    }

    private IEnumerable<FunctionSlot> Slots(string kind, string name) => _functions.Values.Where(f => f.Kind == kind && f.Member.Name == name);

    private void DeclareAccessors(PackageScriptMember field)
    {
        if (field.Kind != PackageScriptMemberKind.Field || field.Is("static") || field.Is("const"))
            return;
        bool read = _program.Reach.Read.Contains(field.Name);
        bool written = _program.Reach.Written.Contains(field.Name);
        if (!read && !written)
            return;
        var type = ResolveType(field.Type, field.Owner);
        if (type.Loom == null || type.IsComposite)
            return;
        if (read)
            AddMade(field, "field get", "get_" + field.Name, type);
        if (written)
            AddMade(field, "field set", "set_" + field.Name, type);
    }

    private FunctionSlot AddMade(PackageScriptMember member, string kind, string wanted, PackageScriptType type)
    {
        var slot = new FunctionSlot { Member = member, Kind = kind };
        slot.Name = slot.Alias = FunctionName(wanted);
        var ports = new HashSet<string>(StringComparer.Ordinal);
        if (kind == "field set")
        {
            slot.Parameters.Add(("value", PortName("value", ports), type, null, null));
        }
        else if (kind == "field get")
        {
            slot.Results.Add((PortName("result", ports), type));
            slot.Returns = type;
        }
        _functions[slot] = slot;
        return slot;
    }

    private const string ChangeEntry = "_onVarChange_", OldValue = "_old_";

    // a field with a change entry runs it when a write from outside the behaviour changes it, the way a by-name write
    // or a sync landing does in the program it came from: the old value kept beside it, the new one written, then the
    // entry. false when the field has no entry and was not written -xlinka
    private bool Watched(string field, LoomExpression value, Context c)
    {
        if (Method(ChangeEntry + field) is not { } entry || !_fields.TryGetValue(field, out var slot) || slot.Stored == null || slot.Type.Loom == null || slot.Type.IsComposite)
            return false;
        if (!entry.Lowered)
            LowerFunctionNested(entry);
        var current = new LoomNameExpression { Name = slot.Stored };
        var changed = new LoomBlock();
        if (_fields.TryGetValue(OldValue + field, out var old) && old.Stored != null && old.Type.Loom == slot.Type.Loom)
            changed.Statements.Add(Write(old.Stored, current));
        changed.Statements.Add(Write(slot.Stored, value));
        changed.Statements.Add(new LoomNodeStatement { Call = new LoomCall { Name = entry.Alias } });
        LoomExpression test = slot.Type.Kind == PackageScriptTypeKind.Array || slot.Type.IsHandle
            ? Lit(true)
            : Node("NotEqual", slot.Type.Loom + "," + slot.Type.Loom, ("a", current), ("b", value));
        c.Emit(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", test)), Main = changed });
        return true;
    }

    // unknown named events do nothing - xlinka
    private void DeclareNamedEvent()
    {
        var member = new PackageScriptMember { Kind = PackageScriptMemberKind.Method, Name = string.Empty };
        var slot = new FunctionSlot { Member = member, Kind = "named" };
        slot.Name = slot.Alias = FunctionName(NamedEventName);
        slot.Parameters.Add((NamedEventPort, NamedEventPort, PackageScriptType.String, null, null));
        _functions[slot] = slot;
        _named = slot;
    }

    // unknown classes can only receive named events and by-name field access - xlinka
    private FunctionSlot Untyped(string kind, string name, PackageScriptType type)
    {
        var slot = new FunctionSlot { Member = new PackageScriptMember { Kind = PackageScriptMemberKind.Field, Name = name }, Kind = kind };
        switch (kind)
        {
            case "named":
                slot.Name = slot.Alias = PlainFunctionName(NamedEventName);
                slot.Parameters.Add((NamedEventPort, NamedEventPort, PackageScriptType.String, null, null));
                break;
            case "field get":
                slot.Name = slot.Alias = PlainFunctionName("get_" + name);
                slot.Results.Add(("result", type));
                slot.Returns = type;
                break;
            default:
                slot.Name = slot.Alias = PlainFunctionName("set_" + name);
                slot.Parameters.Add(("value", "value", type, null, null));
                break;
        }
        return slot;
    }

    // ---------------------------------------------------------------- the made Functions' bodies

    private void LowerMade(FunctionSlot slot)
    {
        slot.Lowered = true;
        var item = new LoomFunctionItem { Name = slot.Name, Parameters = new List<LoomParameter>() };
        foreach (var parameter in slot.Parameters)
            item.Parameters.Add(new LoomParameter { Type = parameter.Type.Loom!, Name = parameter.Port });
        foreach (var (port, type) in slot.Results)
            item.Results.Add(new LoomParameter { Type = type.Loom!, Name = port });
        slot.Item = item;
        _functionItems.Add(item);
        var context = new Context(this, slot, item.Body);
        context.Push();
        try
        {
            switch (slot.Kind)
            {
                case "field get":
                    {
                        var value = Convert(FieldRead(slot.Member.Name, context, slot.Member.Line), slot.Returns, context, slot.Member.Line);
                        var back = new LoomReturnStatement();
                        if ((value.Expr ?? DefaultLiteral(slot.Returns)) is { } read)
                            back.Arguments.Add(new LoomArgument { Name = slot.Results[0].Port, Value = read });
                        context.Emit(back);
                        break;
                    }
                case "field set":
                    {
                        var given = new Val(Port(new LoomNameExpression { Name = slot.Alias }, slot.Parameters[0].Port), slot.Parameters[0].Type);
                        if (!Watched(slot.Member.Name, given.Expr!, context))
                            StoreMember(slot.Member.Name, given, context, slot.Member.Line);
                        break;
                    }
                case "named":
                    NamedEntries(slot, context);
                    break;
                case "sync request":
                    LowerSyncRequest(context);
                    break;
            }
        }
        catch (PackageScriptException ex)
        {
            _report.Notes.Add($"{slot.Name}: {ex}");
            item.Body.Statements.Clear();
            if (slot.Results.Count > 0)
                item.Body.Statements.Add(DefaultReturn(slot, context));
        }
        context.Pop();
        slot.Pure = false;
    }

    // the events a behaviour gets from the world go by other names when sent, so a text naming one runs nothing
    private static readonly HashSet<string> BuiltIn = new(StringComparer.Ordinal)
    {
        "Start", "Update", "LateUpdate", "FixedUpdate", "PostLateUpdate", "OnEnable", "OnDisable", "Interact", "OnPickup", "OnDrop",
        "OnPickupUseDown", "OnPickupUseUp", "OnDeserialization", "OnPreSerialization", "OnPostSerialization",
    };

    // one If per method an event can be sent to by a name the package uses, so a graph never carries cards for names
    // nothing sends
    private void NamedEntries(FunctionSlot slot, Context c)
    {
        var name = Port(new LoomNameExpression { Name = slot.Alias }, NamedEventPort);
        foreach (var fn in _functions.Values.ToList())
        {
            if (fn.Kind != "method" || fn.Parameters.Count > 0 || fn.Dropped.Count > 0 || fn.Unsupported || fn.Member.Is("static")
                || !fn.Member.Is("public") || !_program.Reach.EventNames.Contains(fn.Member.Name) || BuiltIn.Contains(fn.Member.Name))
                continue;
            if (!fn.Lowered)
                LowerFunctionNested(fn);
            var branch = new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Node("IsEqual", "string,string", ("a", name), ("b", Lit(fn.Member.Name))))),
                Main = Block(new LoomNodeStatement { Call = new LoomCall { Name = fn.Alias } }),
            };
            c.Emit(branch);
        }
    }

    // ---------------------------------------------------------------- calls into another behaviour

    private static bool IsBehaviourApi(PackageScriptApiType? api, PackageScriptApiType behaviour) => api != null && api.IsA(behaviour);

    private bool IsBehaviourType(PackageScriptType type)
        => type.Kind == PackageScriptTypeKind.Behaviour || type.Kind == PackageScriptTypeKind.Api && IsBehaviourApi(type.Api, BehaviourApi());

    // the object a behaviour value sits on: its graph slot's parent. this behaviour's own object is its binding
    private LoomExpression? ObjectOf(Val target)
    {
        if (target.IsThis || !IsBehaviourType(target.Type))
            return target.Expr;
        return target.Expr == null ? null : Node("ParentSlot", "slot", ("slot", target.Expr));
    }

    // an engine member of another behaviour, its name, a component on it, acts on the object it sits on
    private Val? OnObject(Val? target)
    {
        if (target == null || target.IsThis || target.Expr == null || !IsBehaviourType(target.Type))
            return target;
        return new Val(ObjectOf(target), target.Type);
    }

    // arguments into a Function's ports: defaults for what is left out, out and ref targets written back after
    private List<(PackageScriptExpression Target, string Port, PackageScriptType Type)> FillArguments(FunctionSlot fn, List<PackageScriptArgument> arguments,
        LoomCall call, Context c, int line)
    {
        var outs = new List<(PackageScriptExpression Target, string Port, PackageScriptType Type)>();
        var given = new Dictionary<int, PackageScriptArgument>();
        int position = 0;
        foreach (var argument in arguments)
        {
            int index = argument.Name != null ? fn.Parameters.FindIndex(p => p.CSharp == argument.Name) : position++;
            if (index < 0 || index >= fn.Parameters.Count)
                throw Fail(line, $"{fn.Name} has no parameter for this argument");
            given[index] = argument;
        }
        for (int i = 0; i < fn.Parameters.Count; i++)
        {
            var parameter = fn.Parameters[i];
            if (!given.TryGetValue(i, out var argument))
            {
                if (parameter.Modifier == "out")
                    continue;
                if (parameter.Default == null)
                    throw Fail(line, $"{fn.Name} needs {parameter.CSharp}");
                var fallback = Convert(Expression(parameter.Default, c, parameter.Type), parameter.Type, c, line);
                if (fallback.Expr != null)
                    call.Arguments.Add(new LoomArgument { Name = parameter.Port, Value = fallback.Expr });
                continue;
            }
            if (parameter.Modifier is "out" or "ref")
            {
                var outTarget = argument.Value;
                if (outTarget.Kind == PackageScriptExpressionKind.Declaration)
                {
                    var declared = outTarget.Type!.Name == "var" ? parameter.Type : ResolveType(outTarget.Type, Owner(c));
                    DeclareLocal(outTarget.Text, declared, line, c);
                    outTarget = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = outTarget.Text, Line = line };
                }
                outs.Add((outTarget, ResultPort(fn, parameter.Port), parameter.Type));
                if (parameter.Modifier == "out")
                    continue;
            }
            if (PartsParameter(parameter.Type, parameter.Modifier))
            {
                var whole = Expression(argument.Value, c, parameter.Type);
                foreach (var (part, _, port) in PartPorts(parameter.Port, parameter.Type))
                {
                    if (whole.Parts?.GetValueOrDefault(part) is { } piece)
                        call.Arguments.Add(new LoomArgument { Name = port, Value = piece });
                }
                continue;
            }
            var value = Convert(Expression(argument.Value, c, parameter.Type), parameter.Type, c, line);
            if (value.Expr != null)
                call.Arguments.Add(new LoomArgument { Name = parameter.Port, Value = value.Expr });
        }
        return outs;
    }

    // a struct handed to a Function plainly, one port per part
    private static bool PartsParameter(PackageScriptType type, string? modifier)
        => modifier == null && type.Kind == PackageScriptTypeKind.Api && type.IsComposite;

    private static IEnumerable<(string Part, string Loom, string Port)> PartPorts(string port, PackageScriptType type)
    {
        foreach (var (part, loom) in type.Parts!)
            yield return (part, loom, port + "_" + part);
    }

    private LoomCall RunCall(LoomExpression? target, FunctionSlot fn)
    {
        var call = new LoomCall { Name = ScriptRun, Signature = SignatureOf(fn) };
        if (target != null)
            call.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunTargetPort, Value = target });
        call.Arguments.Add(new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunFunctionPort, Value = Lit(fn.Name) });
        return call;
    }

    // another behaviour's Function now, on its graph slot, outputs read straight after
    private Val RunOther(Val target, FunctionSlot fn, List<PackageScriptArgument> arguments, Context c, int line, bool wantValue)
    {
        _report.Calls++;
        if (fn.Unsupported)
        {
            _report.Placeholder(PackageScriptReason.Language, "method taking a type with no Loom form");
            if (!wantValue)
                _topPlaceholder = true;
            var ph = Placeholder("Method " + fn.Name, new List<(string, LoomExpression?)> { ("target", target.Expr) }, c);
            return new Val(fn.Returns.Kind == PackageScriptTypeKind.Void ? null : Port(new LoomNameExpression { Name = ph }, "result"), fn.Returns);
        }
        _report.CallsReal++;
        var call = RunCall(target.Expr, fn);
        var outs = FillArguments(fn, arguments, call, c, line);
        return Emitted(call, fn, outs, c, line);
    }

    private Val Emitted(LoomCall call, FunctionSlot fn, List<(PackageScriptExpression Target, string Port, PackageScriptType Type)> outs, Context c, int line)
    {
        if (fn.Results.Count == 0)
        {
            c.Emit(new LoomNodeStatement { Call = call });
            return new Val(null, PackageScriptType.Void);
        }
        var alias = Temp(fn.Alias);
        c.Emit(new LoomNodeStatement { Call = call, Alias = alias, UsesVar = true });
        foreach (var (outTarget, port, type) in outs)
            Store(outTarget, new Val(Port(new LoomNameExpression { Name = alias }, port), type), c, line);
        if (fn.Returns.Kind == PackageScriptTypeKind.Void)
            return new Val(null, PackageScriptType.Void);
        return new Val(Port(new LoomNameExpression { Name = alias }, fn.Results[0].Port), fn.Returns);
    }

    // the overload a call means, told apart by what is passed
    private FunctionSlot? Pick(List<FunctionSlot> candidates, List<PackageScriptArgument> arguments, Context c)
    {
        if (candidates.Count <= 1)
            return candidates.FirstOrDefault();
        var fitting = candidates.Where(f => f.Parameters.Count >= arguments.Count && f.Parameters.Skip(arguments.Count).All(p => p.Default != null || p.Modifier == "out")).ToList();
        if (fitting.Count <= 1)
            return fitting.FirstOrDefault() ?? candidates[0];
        var types = arguments.Select(a => a.Value.Kind == PackageScriptExpressionKind.Declaration ? null : TypeOnly(a.Value, c)).ToList();
        FunctionSlot? best = null;
        int bestScore = -1;
        foreach (var f in fitting)
        {
            int score = 0;
            for (int i = 0; i < types.Count && i < f.Parameters.Count; i++)
                score += types[i] == null ? 1 : Fits(types[i]!, f.Parameters[i].Type);
            if (score > bestScore)
            {
                best = f;
                bestScore = score;
            }
        }
        return best;
    }

    private Val BehaviourPlaceholder(Val target, string display, List<PackageScriptArgument>? arguments, PackageScriptType type, Context c, bool wantValue,
        PackageScriptReason reason = PackageScriptReason.OtherBehaviour)
    {
        _report.Calls++;
        _report.Placeholder(reason, display);
        if (!wantValue)
            _topPlaceholder = true;
        var inputs = new List<(string, LoomExpression?)> { ("target", target.Expr) };
        if (arguments != null)
        {
            for (int i = 0; i < arguments.Count; i++)
            {
                if (arguments[i].Modifier == "out")
                    continue;
                inputs.Add(("a" + i.ToString(CultureInfo.InvariantCulture), Expression(arguments[i].Value, c, null).Expr));
            }
        }
        var ph = Placeholder(display, inputs, c);
        return new Val(type.Kind == PackageScriptTypeKind.Void ? null : Port(new LoomNameExpression { Name = ph }, "result"), type);
    }

    private Val OtherBehaviourMember(Val target, string name, List<PackageScriptArgument>? arguments, Context c, int line, bool wantValue,
        List<PackageScriptTypeName>? typeArguments = null)
    {
        var owner = target.Type.Class!;
        if (arguments == null && BehaviourBuiltinRead(target, name) is { } builtinRead)
            return builtinRead;
        var builtin = BehaviourApi();
        if (_api.HasAnyMember(builtin, arguments == null ? "get_" + name : name) && (arguments != null || _api.HasAnyMember(builtin, "get_" + name)))
        {
            if (arguments == null)
                return ApiGet(builtin, target, name, c, line, isStatic: false);
            return ApiInvoke(builtin, target, name, arguments, typeArguments ?? new List<PackageScriptTypeName>(), c, line, wantValue, isStatic: false);
        }
        var face = FaceOf(owner);
        var display = owner.Name + "." + name;
        if (arguments != null)
        {
            var fn = Pick(face.Slots("method", name).ToList(), arguments, c);
            if (fn != null)
                return RunOther(target, fn, arguments, c, line, wantValue);
            var method = owner.Methods(name).FirstOrDefault();
            return BehaviourPlaceholder(target, display, arguments, method != null ? ResolveType(method.Type, method.Owner) : PackageScriptType.Unknown, c, wantValue);
        }
        if (owner.Property(name) is { } property && face.FunctionOf(property, "get") is { } getter)
            return RunOther(target, getter, new List<PackageScriptArgument>(), c, line, wantValue: true);
        if (face.Slots("field get", name).FirstOrDefault() is { } fieldGetter)
            return RunOther(target, fieldGetter, new List<PackageScriptArgument>(), c, line, wantValue: true);
        var type = owner.Field(name) is { } field ? ResolveType(field.Type, field.Owner)
            : owner.Property(name) is { } read ? ResolveType(read.Type, read.Owner) : PackageScriptType.Unknown;
        return BehaviourPlaceholder(target, display, null, type, c, wantValue: true);
    }

    private void OtherBehaviourWrite(Val target, string name, Val value, Context c, int line)
    {
        if (BehaviourBuiltinWrite(target, name, value, c))
            return;
        var owner = target.Type.Class!;
        var face = FaceOf(owner);
        var argument = new List<PackageScriptArgument> { new() { Value = Literalised(value) } };
        if (owner.Property(name) is { } property && face.FunctionOf(property, "set") is { } setter)
        {
            RunOther(target, setter, argument, c, line, wantValue: false);
            return;
        }
        if (face.Slots("field set", name).FirstOrDefault() is { } fieldSetter)
        {
            RunOther(target, fieldSetter, argument, c, line, wantValue: false);
            return;
        }
        _report.Calls++;
        _report.Placeholder(PackageScriptReason.OtherBehaviour, owner.Name + "." + name + " set");
        _topPlaceholder = true;
        Placeholder(owner.Name + "." + name + " set", new List<(string, LoomExpression?)> { ("target", target.Expr), ("value", value.Expr) }, c);
    }

    // enabled maps to the behaviour graph slots active state - xlinka
    private Val? BehaviourBuiltinRead(Val target, string name)
    {
        if (target.IsThis && name == "enabled")
        {
            _report.Calls++;
            _report.CallsReal++;
            return new Val(Node("SlotActiveSelf", "slot", ("slot", Node("SelfSlot", null))), PackageScriptType.Bool);
        }
        if (target.IsThis || !IsBehaviourType(target.Type) || target.Expr == null)
            return null;
        switch (name)
        {
            case "gameObject":
            case "transform":
                _report.Calls++;
                _report.CallsReal++;
                return new Val(ObjectOf(target), PackageScriptType.OfApi(_api.Find(name == "gameObject" ? "UnityEngine.GameObject" : "UnityEngine.Transform")!));
            case "enabled":
                _report.Calls++;
                _report.CallsReal++;
                return new Val(Node("SlotActiveSelf", "slot", ("slot", target.Expr)), PackageScriptType.Bool);
        }
        return null;
    }

    private bool BehaviourBuiltinWrite(Val target, string name, Val value, Context c)
    {
        if (name != "enabled" || !target.IsThis && (!IsBehaviourType(target.Type) || target.Expr == null))
            return false;
        _report.Calls++;
        _report.CallsReal++;
        var on = Convert(value, PackageScriptType.Bool, c, 0);
        var slot = target.IsThis ? Node("SelfSlot", null) : target.Expr;
        c.Emit(new LoomNodeStatement { Call = Node("SetSlotActive", "slot,bool", ("slot", slot), ("active", on.Expr ?? Lit(false))) });
        return true;
    }

    // ---------------------------------------------------------------- by name, delayed, variables, components

    private string? ConstantName(PackageScriptExpression e, Context? c = null) => e.Kind switch
    {
        PackageScriptExpressionKind.Literal when e.LiteralKind == PackageScriptTokenKind.String => e.Text,
        PackageScriptExpressionKind.NameOf => LastName(e.Left!),
        PackageScriptExpressionKind.Name when c?.Lookup(e.Text) == null => HeldName(e.Text),
        _ => null,
    };

    // a name held in a field nothing writes, here or from another script, is the text the behaviour was saved with
    private string? HeldName(string name)
    {
        if (!_fields.TryGetValue(name, out var field) || _assignedFields.Contains(name) || _program.Reach.Written.Contains(name))
            return null;
        if (field.Constant is LoomLiteral { Kind: LoomLiteralKind.String, Text: { Length: > 0 } constant })
            return constant;
        return _instance.Values.TryGetValue(name, out var saved) && saved.Kind == PackageScriptValueKind.String && saved.Text is { Length: > 0 } text ? text : null;
    }

    private static readonly HashSet<string> ComponentLookups = new(StringComparer.Ordinal)
    {
        "GetComponent", "GetComponentInChildren", "GetComponentInParent", "GetComponents", "GetComponentsInChildren",
    };

    // the behaviour pieces an engine call can be: an event or a variable by name, an event later, a behaviour found on
    // an object. null leaves the call to the table
    private Val? BehaviourCall(PackageScriptApiType api, Val? target, string name, List<PackageScriptArgument> arguments,
        List<PackageScriptTypeName> typeArguments, Context c, int line, bool wantValue, bool isStatic)
    {
        if (isStatic || target == null)
            return null;
        if (ComponentLookups.Contains(name))
            return BehaviourLookup(target, name, arguments, typeArguments, c, line);
        if (name == "Drop" && arguments.Count == 0 && api.Display == "Pickup" && target.Expr != null)
            return PickupDrop(target, c);
        if (!IsBehaviourApi(api, BehaviourApi()))
            return null;
        switch (name)
        {
            case "SendCustomEvent" when arguments.Count == 1:
                return SendByName(target, arguments[0].Value, c, line, wantValue);
            case "SendCustomEventDelayedSeconds" when arguments.Count >= 1:
                return Later(target, arguments, frames: false, c, line);
            case "SendCustomEventDelayedFrames" when arguments.Count >= 1:
                return Later(target, arguments, frames: true, c, line);
            case "GetProgramVariable" when arguments.Count == 1:
                return ProgramVariable(target, arguments[0].Value, null, _castTo, c, line);
            case "SetProgramVariable" when arguments.Count == 2:
                return ProgramVariable(target, arguments[0].Value, arguments[1].Value, null, c, line);
            case "RequestSerialization" when arguments.Count == 0:
                return RequestSync(target, c, line);
            case "SendCustomNetworkEvent" when arguments.Count == 2:
                return NetworkEvent(target, arguments, c, line);
        }
        return null;
    }

    // the surrounding cast supplies the type for an untyped GetProgramVariable read - xlinka
    private PackageScriptType? _castTo;

    private Val SendByName(Val target, PackageScriptExpression nameExpression, Context c, int line, bool wantValue)
    {
        var constant = ConstantName(nameExpression, c);
        if (target.IsThis)
        {
            if (constant != null && Method(constant) is { } own)
                return CallUser(own, new List<PackageScriptArgument>(), c, line, wantValue);
            return CallUser(_named!, new List<PackageScriptArgument> { new() { Value = NameArgument(nameExpression, constant) } }, c, line, wantValue);
        }
        if (target.Type.Kind == PackageScriptTypeKind.Behaviour)
        {
            var face = FaceOf(target.Type.Class!);
            if (constant != null && face.Method(constant) is { } method)
                return RunOther(target, method, new List<PackageScriptArgument>(), c, line, wantValue);
            return RunOther(target, face._named!, new List<PackageScriptArgument> { new() { Value = NameArgument(nameExpression, constant) } }, c, line, wantValue);
        }
        return RunOther(target, Untyped("named", NamedEventName, PackageScriptType.String),
            new List<PackageScriptArgument> { new() { Value = NameArgument(nameExpression, constant) } }, c, line, wantValue);
    }

    private PackageScriptExpression NameArgument(PackageScriptExpression nameExpression, string? constant)
        => constant != null ? new PackageScriptExpression { Kind = PackageScriptExpressionKind.Literal, LiteralKind = PackageScriptTokenKind.String, Text = constant, Line = nameExpression.Line } : nameExpression;

    // a field by name: the getter or setter Function of that field on the other script, or this script's own field
    private Val ProgramVariable(Val target, PackageScriptExpression nameExpression, PackageScriptExpression? value, PackageScriptType? wanted, Context c, int line)
    {
        bool write = value != null;
        var constant = ConstantName(nameExpression, c);
        var display = (write ? "Behaviour.SetProgramVariable" : "Behaviour.GetProgramVariable");
        if (constant == null && VariableByName(target, nameExpression, value, wanted, c, line) is { } byName)
            return byName;
        if (constant == null)
        {
            var arguments = new List<PackageScriptArgument> { new() { Value = nameExpression } };
            if (value != null)
                arguments.Add(new PackageScriptArgument { Value = value });
            return BehaviourPlaceholder(target, display, arguments, write ? PackageScriptType.Void : wanted ?? PackageScriptType.Unknown, c, !write, PackageScriptReason.EventByName);
        }
        if (target.IsThis)
        {
            var self = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = constant, Line = line };
            if (!write)
                return Expression(self, c, wanted);
            Store(self, Expression(value!, c, TargetType(self, c)), c, line);
            return new Val(null, PackageScriptType.Void);
        }
        if (target.Type.Kind == PackageScriptTypeKind.Behaviour)
        {
            if (!write)
                return OtherBehaviourMember(target, constant, null, c, line, wantValue: true);
            var owner = target.Type.Class!;
            var fieldType = owner.Field(constant) is { } field ? ResolveType(field.Type, field.Owner) : null;
            OtherBehaviourWrite(target, constant, Expression(value!, c, fieldType), c, line);
            return new Val(null, PackageScriptType.Void);
        }
        if (!write)
        {
            if (wanted == null || wanted.Loom == null || wanted.IsComposite)
                return BehaviourPlaceholder(target, display, new List<PackageScriptArgument> { new() { Value = nameExpression } }, wanted ?? PackageScriptType.Unknown, c, true);
            return RunOther(target, Untyped("field get", constant, wanted), new List<PackageScriptArgument>(), c, line, wantValue: true);
        }
        var given = Expression(value!, c, null);
        if (given.Type.Loom == null || given.Type.IsComposite)
            return BehaviourPlaceholder(target, display, new List<PackageScriptArgument> { new() { Value = nameExpression }, new() { Value = value! } }, PackageScriptType.Void, c, false);
        RunOther(target, Untyped("field set", constant, given.Type), new List<PackageScriptArgument> { new() { Value = Literalised(given) } }, c, line, wantValue: false);
        return new Val(null, PackageScriptType.Void);
    }

    // delayed calls need their own flow so the caller can continue
    // capture arguments and delay before sending the impulse - xlinka
    private Val Later(Val target, List<PackageScriptArgument> arguments, bool frames, Context c, int line)
    {
        _report.Calls++;
        var nameExpression = arguments[0].Value;
        var constant = ConstantName(nameExpression, c);
        var amountType = frames ? PackageScriptType.Int : PackageScriptType.Float;
        var amount = arguments.Count > 1 ? Convert(Expression(arguments[1].Value, c, amountType), amountType, c, line).Expr : null;
        amount ??= frames ? Lit(1) : Lit(0f);
        var tag = _class.Name + " later " + (++_later).ToString(CultureInfo.InvariantCulture);
        var me = Node("SelfSlot", null);
        LoomCall? run = null;
        string carried;
        LoomExpression? carriedValue;
        if (target.IsThis && constant != null && Method(constant) is { } own)
        {
            carried = amountType.Loom!;
            carriedValue = amount;
            run = new LoomCall { Name = own.Alias };
        }
        else if (target.IsThis && constant == null)
        {
            carried = "string";
            carriedValue = Convert(Expression(nameExpression, c, PackageScriptType.String), PackageScriptType.String, c, line).Expr;
            run = new LoomCall { Name = _named!.Alias };
        }
        else if (!target.IsThis && constant != null && target.Expr != null)
        {
            carried = "slot";
            carriedValue = target.Expr;
            FunctionSlot fn;
            if (target.Type.Kind == PackageScriptTypeKind.Behaviour)
            {
                var face = FaceOf(target.Type.Class!);
                fn = face.Method(constant) ?? face._named!;
            }
            else
            {
                fn = Untyped("named", NamedEventName, PackageScriptType.String);
            }
            run = RunCall(null, fn);
            if (fn.Kind == "named")
                run.Arguments.Add(new LoomArgument { Name = NamedEventPort, Value = Lit(constant) });
        }
        else
        {
            _report.Placeholder(PackageScriptReason.Delayed, "Behaviour." + (frames ? "SendCustomEventDelayedFrames" : "SendCustomEventDelayedSeconds"));
            _topPlaceholder = true;
            Placeholder("Behaviour.SendCustomEventLater", new List<(string, LoomExpression?)> { ("target", target.Expr), ("a0", Expression(nameExpression, c, null).Expr), ("a1", amount) }, c);
            return new Val(null, PackageScriptType.Void);
        }
        _report.CallsReal++;
        var alias = Symbol("e_later_" + _later.ToString(CultureInfo.InvariantCulture));
        var body = new LoomBlock();
        LoomExpression wait;
        if (carried == amountType.Loom)
        {
            wait = Port(new LoomNameExpression { Name = alias }, "value");
        }
        else
        {
            var held = Symbol("later_" + _later.ToString(CultureInfo.InvariantCulture) + "_wait");
            _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Stored, Type = amountType.Loom!, Name = held });
            c.Emit(Write(held, amount));
            wait = new LoomNameExpression { Name = held };
        }
        body.Statements.Add(new LoomNodeStatement { Call = frames ? Node("DelayFrames", "int", ("frames", wait)) : Node("Delay", "float", ("seconds", wait)) });
        if (carried == "string")
            run.Arguments.Add(new LoomArgument { Name = NamedEventPort, Value = Port(new LoomNameExpression { Name = alias }, "value") });
        else if (carried == "slot")
            run.Arguments.Insert(0, new LoomArgument { Name = Lumora.Script.NodeRegistry.ScriptRunTargetPort, Value = Port(new LoomNameExpression { Name = alias }, "value") });
        body.Statements.Add(new LoomNodeStatement { Call = run });
        var hear = new LoomCall { Name = "OnSignalWithValue", Signature = carried };
        hear.Arguments.Add(new LoomArgument { Name = "tag", Value = Lit(tag) });
        AddEvent(hear, alias, body);
        var send = Node("SendSignalWithValue", carried, ("target", me), ("tag", Lit(tag)), ("value", carriedValue));
        c.Emit(new LoomNodeStatement { Call = send });
        return new Val(null, PackageScriptType.Void);
    }

    // release by hand only when that local hand holds this object - xlinka
    private Val PickupDrop(Val target, Context c)
    {
        _report.Calls++;
        _report.CallsReal++;
        var held = Share(Node("HoldingHand", "slot", ("slot", target.Expr)), "held");
        c.Emit(new LoomNodeStatement
        {
            Keyword = "if",
            Call = KeywordCall("if", ("condition", Port(Node("IsMachineUser", "user", ("user", Port(held, "user"))), "local"))),
            Main = Block(new LoomNodeStatement { Call = Node("LetGo", "chirality", ("side", Port(held, "side"))) }),
        });
        return new Val(null, PackageScriptType.Void);
    }

    // GetComponent and friends asked for a behaviour: graph slots under the object, told apart by their tag, which
    // placement sets to the class's name. a behaviour asked for by its base class is any class deriving from it
    private Val? BehaviourLookup(Val target, string name, List<PackageScriptArgument> arguments, List<PackageScriptTypeName> typeArguments, Context c, int line)
    {
        PackageScriptType? wanted = null;
        if (typeArguments.Count == 1)
            wanted = ResolveType(typeArguments[0], Owner(c));
        else if (arguments.Count >= 1 && arguments[0].Value.Kind == PackageScriptExpressionKind.TypeOf)
            wanted = ResolveType(arguments[0].Value.Type!, Owner(c));
        if (wanted == null || !IsBehaviourType(wanted))
            return null;
        var holder = ObjectOf(target);
        if (holder == null)
            return null;
        List<string>? tags = null;
        if (wanted.Kind == PackageScriptTypeKind.Behaviour)
        {
            tags = _program.Classes.Where(k => k.IsBehaviour && !k.IsAbstract && k.DerivesFrom(wanted.Class!)).Select(k => k.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (tags.Count == 0)
                return null;
        }
        _report.Calls++;
        _report.CallsReal++;
        bool plural = name is "GetComponents" or "GetComponentsInChildren";
        var resultType = plural ? PackageScriptType.ArrayOf(wanted) : wanted;
        switch (name)
        {
            case "GetComponent" when tags != null:
                return new Val(Found(holder, tags, 1), resultType);
            case "GetComponentInChildren" when tags != null:
                return new Val(Found(holder, tags, 0), resultType);
            case "GetComponentInParent" when tags != null:
                return new Val(FoundAbove(holder, tags, c, line), resultType);
            case "GetComponents":
            case "GetComponent":
                return new Val(Children(holder, tags, deep: false, plural, c, line), resultType);
            case "GetComponentsInChildren":
            case "GetComponentInChildren":
                return new Val(Children(holder, tags, deep: true, plural, c, line), resultType);
        }
        _report.Calls--;
        _report.CallsReal--;
        return null;
    }

    // the first slot under holder with one of the tags, nearest first, then the next tag
    private LoomExpression Found(LoomExpression holder, List<string> tags, int depth)
    {
        LoomExpression? found = null;
        for (int i = tags.Count - 1; i >= 0; i--)
        {
            var one = Node("FindChildByTag", "slot,string,int", ("slot", holder), ("tag", Lit(tags[i])), ("maxDepth", depth == 0 ? null : Lit(depth)));
            found = found == null ? one : Node("Conditional", "slot", ("condition", Port(Node("IsNull", "slot", ("value", one)), "null")), ("whenTrue", found), ("whenFalse", one));
        }
        return found!;
    }

    // the object itself, then each object above it, till one holds the behaviour
    private LoomExpression FoundAbove(LoomExpression holder, List<string> tags, Context c, int line)
    {
        var slotType = PackageScriptType.OfApi(_api.Find("UnityEngine.Transform")!);
        var at = c.Declare("lookup_at", slotType, line);
        var hit = c.Declare("lookup_hit", slotType, line);
        c.Emit(Write(at.Alias!, holder));
        c.Emit(Write(hit.Alias!, new LoomLiteral { Kind = LoomLiteralKind.Null }));
        var atName = new LoomNameExpression { Name = at.Alias! };
        var hitName = new LoomNameExpression { Name = hit.Alias! };
        var test = Node("And", "bool,bool", ("a", Port(Node("IsNull", "slot", ("value", hitName)), "null")),
            ("b", Node("Not", "bool", ("value", Port(Node("IsNull", "slot", ("value", atName)), "null")))));
        var loop = new LoomNodeStatement { Keyword = "while", Call = KeywordCall("while", ("condition", test)), Main = new LoomBlock() };
        loop.Main.Statements.Add(Write(hit.Alias!, Found(atName, tags, 1)));
        loop.Main.Statements.Add(Write(at.Alias!, Node("ParentSlot", "slot", ("slot", atName))));
        c.Emit(loop);
        return new LoomNameExpression { Name = hit.Alias! };
    }

    // graph slots among the children, or anywhere under them breadth first, as a list or the first of it. any tag
    // means any behaviour, and a graph slot is never searched into
    private LoomExpression Children(LoomExpression holder, List<string>? tags, bool deep, bool plural, Context c, int line)
    {
        var foundName = Hoist(Node("NewList", "slot"), "list", c, "lookup_found");
        LoomExpression Matches(LoomExpression slot)
        {
            var tag = Port(Node("SlotTag", "slot", ("slot", slot)), "tag");
            if (tags == null)
                return Node("Not", "bool", ("value", Node("IsEqual", "string,string", ("a", tag), ("b", Lit(string.Empty)))));
            LoomExpression? any = null;
            foreach (var name in tags)
            {
                var one = Node("IsEqual", "string,string", ("a", tag), ("b", Lit(name)));
                any = any == null ? one : Node("Or", "bool,bool", ("a", any), ("b", one));
            }
            return any!;
        }
        LoomNodeStatement Each(LoomExpression of, out LoomExpression item)
        {
            var alias = Temp("child");
            var each = new LoomNodeStatement { Keyword = "foreach", Call = KeywordCall("foreach", ("list", Node("ListChildren", "slot", ("slot", of)))), Alias = alias, Main = new LoomBlock() };
            each.Call.Signature = "slot";
            item = Port(new LoomNameExpression { Name = alias }, "item");
            return each;
        }
        if (!deep)
        {
            var each = Each(holder, out var item);
            each.Main!.Statements.Add(new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Matches(item))),
                Main = Block(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", foundName), ("item", item)) }),
            });
            c.Emit(each);
        }
        else
        {
            var index = c.Declare("lookup_index", PackageScriptType.Int, line);
            var todoName = Hoist(Node("NewList", "slot"), "list", c, "lookup_todo");
            var indexName = new LoomNameExpression { Name = index.Alias! };
            c.Emit(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", todoName), ("item", holder)) });
            c.Emit(Write(index.Alias!, Lit(0)));
            var loop = new LoomNodeStatement
            {
                Keyword = "while",
                Call = KeywordCall("while", ("condition", Node("LessThan", "int,int", ("a", indexName), ("b", Node("ListCount", "slot", ("list", todoName)))))),
                Main = new LoomBlock(),
            };
            var at = Node("ListGetAt", "slot", ("list", todoName), ("index", indexName));
            var each = Each(at, out var item);
            loop.Main.Statements.Add(each);
            loop.Main.Statements.Add(new LoomAssignStatement { Name = index.Alias!, Kind = LoomAssignKind.Increment });
            each.Main!.Statements.Add(new LoomNodeStatement
            {
                Keyword = "if",
                Call = KeywordCall("if", ("condition", Node("IsEqual", "string,string", ("a", Port(Node("SlotTag", "slot", ("slot", item)), "tag")), ("b", Lit(string.Empty))))),
                Main = Block(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", todoName), ("item", item)) }),
                Else = Block(new LoomNodeStatement
                {
                    Keyword = "if",
                    Call = KeywordCall("if", ("condition", Matches(item))),
                    Main = Block(new LoomNodeStatement { Call = Node("ListAdd", "slot", ("list", foundName), ("item", item)) }),
                }),
            });
            c.Emit(loop);
        }
        return plural ? foundName : Node("ListGetAt", "slot", ("list", foundName), ("index", Lit(0)));
    }
}
