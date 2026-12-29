// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    private readonly Stack<FunctionSlot> _lowering = new();
    private int _statementPlaceholders;

    // ---------------------------------------------------------------- statements that are expressions

    private void ExpressionStatement(PackageScriptExpression e, Context c)
    {
        switch (e.Kind)
        {
            case PackageScriptExpressionKind.Assign:
                Assign(e, c);
                return;
            case PackageScriptExpressionKind.Postfix:
                Step(e, c, prefix: false, wantValue: false);
                return;
            case PackageScriptExpressionKind.Unary when e.Text is "++" or "--":
                Step(e, c, prefix: true, wantValue: false);
                return;
            case PackageScriptExpressionKind.Invoke:
                Invoke(e, c, wantValue: false);
                return;
            default:
                Expression(e, c, null);
                return;
        }
    }

    // ---------------------------------------------------------------- invocation

    private Val Invoke(PackageScriptExpression e, Context c, bool wantValue)
    {
        var callee = e.Target!;
        var typeArguments = callee.TypeArguments;
        string name;
        Val? target = null;
        bool onThis;
        if (callee.Kind == PackageScriptExpressionKind.Name)
        {
            name = callee.Text;
            onThis = true;
        }
        else if (callee.Kind == PackageScriptExpressionKind.Member)
        {
            name = callee.Text;
            onThis = callee.Target!.Kind is PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base;
            if (!onThis)
            {
                target = QualifiedType(callee.Target, c);
                // a type the table does not know, PlayerData.SetInt, is a call with no node
                if (target == null && callee.Target.Kind == PackageScriptExpressionKind.Name && c.Lookup(callee.Target.Text) == null
                    && !_fields.ContainsKey(callee.Target.Text) && _class.Property(callee.Target.Text) == null
                    && TypeName(callee.Target.Text, callee.Target, c) == null && char.IsUpper(callee.Target.Text[0])
                    && !_api.HasAnyMember(BehaviourApi(), "get_" + callee.Target.Text))
                {
                    var inputs = new List<(string, LoomExpression?)>();
                    for (int i = 0; i < e.Arguments.Count; i++)
                        inputs.Add(("a" + i.ToString(CultureInfo.InvariantCulture), e.Arguments[i].Modifier == "out" ? null : Expression(e.Arguments[i].Value, c, null).Expr));
                    if (!wantValue)
                        _topPlaceholder = true;
                    var made = Unknowable(Plain(callee.Target.Text) + "." + name, inputs, c);
                    UnknownOuts(e.Arguments, made, c, e.Line);
                    return made;
                }
                target ??= Expression(callee.Target, c, null);
            }
        }
        else
        {
            throw Fail(e.Line, "this call is not converted");
        }

        if (onThis)
        {
            if (name == "SendCustomEvent" && e.Arguments.Count == 1 && OwnEvent(e.Arguments[0].Value, c) is { } own)
                return CallUser(own, new List<PackageScriptArgument>(), c, e.Line, wantValue);
            if (OwnMethod(name, e.Arguments, c, e.Line) is { } method)
                return CallUser(method, e.Arguments, c, e.Line, wantValue);
            var self = new Val(new LoomNameExpression { Name = SelfBinding() }, PackageScriptType.OfBehaviour(_class)) { IsThis = true };
            return ApiInvoke(BehaviourApi(), self, name, e.Arguments, typeArguments, c, e.Line, wantValue, isStatic: false);
        }
        var t = target!;
        if (t.Type.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object && !t.IsStatic)
        {
            var inputs = new List<(string, LoomExpression?)> { ("target", t.Expr) };
            for (int i = 0; i < e.Arguments.Count; i++)
                inputs.Add(("a" + i.ToString(CultureInfo.InvariantCulture), e.Arguments[i].Modifier == "out" ? null : Expression(e.Arguments[i].Value, c, null).Expr));
            if (!wantValue)
                _topPlaceholder = true;
            var made = Unknowable(t.Type.Name + "." + name, inputs, c);
            UnknownOuts(e.Arguments, made, c, e.Line);
            return made;
        }
        if (t.StaticApi != null)
            return ApiInvoke(t.StaticApi, null, name, e.Arguments, typeArguments, c, e.Line, wantValue, isStatic: true);
        if (t.StaticClass != null)
        {
            var owner = t.StaticClass;
            if (owner == _class || _class.DerivesFrom(owner))
            {
                if (OwnMethod(name, e.Arguments, c, e.Line) is { } method)
                    return CallUser(method, e.Arguments, c, e.Line, wantValue);
            }
            var helper = owner.Methods(name).FirstOrDefault(m => m.Is("static") && m.Parameters.Count >= e.Arguments.Count);
            if (helper != null)
            {
                var slot = FunctionOf(helper, "method");
                if (slot == null)
                {
                    AddFunction(helper, "method");
                    slot = FunctionOf(helper, "method")!;
                }
                return CallUser(slot, e.Arguments, c, e.Line, wantValue);
            }
            throw Fail(e.Line, $"{owner.Name}.{name} is not converted");
        }
        if (t.IsThis)
        {
            if (OwnMethod(name, e.Arguments, c, e.Line) is { } method)
                return CallUser(method, e.Arguments, c, e.Line, wantValue);
            return ApiInvoke(BehaviourApi(), t, name, e.Arguments, typeArguments, c, e.Line, wantValue, isStatic: false);
        }
        switch (t.Type.Kind)
        {
            case PackageScriptTypeKind.Behaviour:
                return OtherBehaviourMember(t, name, e.Arguments, c, e.Line, wantValue, typeArguments);
            case PackageScriptTypeKind.Api:
                return ApiInvoke(t.Type.Api!, t, name, e.Arguments, typeArguments, c, e.Line, wantValue, isStatic: false);
            case PackageScriptTypeKind.String or PackageScriptTypeKind.Float or PackageScriptTypeKind.Int or PackageScriptTypeKind.Double or PackageScriptTypeKind.Bool or PackageScriptTypeKind.Long:
                return ApiInvoke(PrimitiveApi(t.Type), t, name, e.Arguments, typeArguments, c, e.Line, wantValue, isStatic: false);
            case PackageScriptTypeKind.Enum when name == "ToString":
                return new Val(ToText(new Val(t.Expr, PackageScriptType.Int), null, c, e.Line), PackageScriptType.String);
            case PackageScriptTypeKind.Array when t.Type.Element?.Loom != null && ListCall(t, name, e.Arguments, c, e.Line, wantValue) is { } listed:
                return listed;
            case PackageScriptTypeKind.Dictionary when DictionaryCall(t, name, e.Arguments, c, e.Line, wantValue) is { } looked:
                return looked;
        }
        throw Fail(e.Line, $"{t.Type.Name}.{name}() is not converted");
    }

    // a type name with the platform's prefix taken off, for a card that names a type the table does not know
    private static string Plain(string type)
    {
        foreach (var prefix in new[] { "VRC_", "VRC", "Udon" })
        {
            if (type.Length > prefix.Length && type.StartsWith(prefix, StringComparison.Ordinal) && char.IsUpper(type[prefix.Length]))
                return type[prefix.Length..];
        }
        return type;
    }

    private void UnknownOuts(List<PackageScriptArgument> arguments, Val made, Context c, int line)
    {
        if (made.Expr is not LoomMemberExpression { Target: LoomNameExpression card })
            return;
        for (int i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.Modifier is not ("out" or "ref"))
                continue;
            var read = new Val(Port(card, "a" + i.ToString(CultureInfo.InvariantCulture)), PackageScriptType.Unknown);
            var outTarget = argument.Value;
            if (outTarget.Kind == PackageScriptExpressionKind.Declaration)
            {
                var declared = outTarget.Type!.Name == "var" ? PackageScriptType.Unknown : ResolveType(outTarget.Type, Owner(c));
                if (declared.Loom == null)
                {
                    c.Parameter(outTarget.Text, read.Expr!, PackageScriptType.Unknown);
                    continue;
                }
                DeclareLocal(outTarget.Text, declared, line, c);
                outTarget = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = outTarget.Text, Line = line };
            }
            Store(outTarget, read, c, line);
        }
    }

    // an event sent by name to this same behaviour, the name written out, is just a call to that method
    private FunctionSlot? OwnEvent(PackageScriptExpression argument, Context c)
    {
        string? name = argument.Kind switch
        {
            PackageScriptExpressionKind.Literal when argument.LiteralKind == PackageScriptTokenKind.String => argument.Text,
            PackageScriptExpressionKind.NameOf => LastName(argument.Left!),
            _ => null,
        };
        return name == null ? null : Method(name);
    }

    private FunctionSlot? OwnMethod(string name, List<PackageScriptArgument> arguments, Context c, int line)
    {
        var candidates = _functions.Values.Where(f => f.Kind == "method" && f.Member.Name == name
            && (ReferenceEquals(f.Member.Owner, c.Function?.Member.Owner) || _class.Methods(name).Contains(f.Member) || f.Member.Is("static"))).ToList();
        if (candidates.Count == 0)
            return null;
        if (candidates.Count == 1)
            return candidates[0];
        var fitting = candidates.Where(f => f.Parameters.Count >= arguments.Count && f.Parameters.Skip(arguments.Count).All(p => p.Default != null)).ToList();
        if (fitting.Count <= 1)
            return fitting.FirstOrDefault() ?? candidates[0];
        // overloads told apart by the types of what is passed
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

    // the type an expression has, worked out in a scratch block that is then thrown away
    private PackageScriptType? TypeOnly(PackageScriptExpression e, Context c)
    {
        var block = c.Block;
        int raws = _raws.Count, lets = _lets.Count, declarations = _declarations.Count;
        var saved = (_report.Calls, _report.CallsReal, _report.CallsPlaceholder, _report.CallsDropped, _statementPlaceholders, _topPlaceholder);
        var noNode = new Dictionary<string, int>(_report.NoNode);
        var runtime = new Dictionary<string, int>(_report.Runtime);
        var placeholders = new Dictionary<PackageScriptReason, int>(_report.Placeholders);
        try
        {
            c.Block = new LoomBlock();
            return Expression(e, c, null).Type;
        }
        catch (PackageScriptException)
        {
            return null;
        }
        finally
        {
            c.Block = block;
            _raws.RemoveRange(raws, _raws.Count - raws);
            _lets.RemoveRange(lets, _lets.Count - lets);
            _declarations.RemoveRange(declarations, _declarations.Count - declarations);
            (_report.Calls, _report.CallsReal, _report.CallsPlaceholder, _report.CallsDropped, _statementPlaceholders, _topPlaceholder) = saved;
            Restore(_report.NoNode, noNode);
            Restore(_report.Runtime, runtime);
            Restore(_report.Placeholders, placeholders);
        }
    }

    private static void Restore<TKey>(Dictionary<TKey, int> into, Dictionary<TKey, int> from) where TKey : notnull
    {
        into.Clear();
        foreach (var (k, v) in from)
            into[k] = v;
    }

    // how well a value of one type fits a parameter of another, 0 when it does not
    private static int Fits(PackageScriptType value, PackageScriptType parameter)
    {
        if (value.Same(parameter))
            return 4;
        // a character is written as one-letter text, so text fits where a char goes and the other way
        if (value.Kind is PackageScriptTypeKind.String or PackageScriptTypeKind.Char && parameter.Kind is PackageScriptTypeKind.String or PackageScriptTypeKind.Char)
            return 3;
        if (parameter.Kind is PackageScriptTypeKind.Object or PackageScriptTypeKind.Unknown)
            return 1;
        if (value.Kind == PackageScriptTypeKind.Null && parameter.IsHandle)
            return 3;
        if (value.Kind == PackageScriptTypeKind.Enum && parameter.Kind == PackageScriptTypeKind.Enum)
            return value.Name == parameter.Name ? 4 : 1;
        if (value.Kind == PackageScriptTypeKind.Enum && parameter.Kind == PackageScriptTypeKind.Int)
            return 2;
        // a layer mask is its whole number
        if (value.Kind == PackageScriptTypeKind.Api && value.Loom == "int" && value.Api!.EnumValues == null && parameter.Kind == PackageScriptTypeKind.Int)
            return 2;
        if (value.IsNumeric && parameter.IsNumeric)
        {
            static int Rank(PackageScriptType t) => t.Kind switch
            {
                PackageScriptTypeKind.Int or PackageScriptTypeKind.Char => 1,
                PackageScriptTypeKind.Long => 2,
                PackageScriptTypeKind.Float => 3,
                _ => 4,
            };
            return Rank(value) < Rank(parameter) ? 3 - (Rank(parameter) - Rank(value) > 1 ? 1 : 0) : 0;
        }
        if (value.Kind == PackageScriptTypeKind.Api && parameter.Kind == PackageScriptTypeKind.Api && value.Api!.IsA(parameter.Api!))
            return 3;
        if (value.Kind == PackageScriptTypeKind.Behaviour && parameter.Kind == PackageScriptTypeKind.Api && parameter.Loom == "slot")
            return 2;
        if (value.Kind == PackageScriptTypeKind.Behaviour && parameter.Kind == PackageScriptTypeKind.Behaviour)
            return value.Class!.DerivesFrom(parameter.Class!) ? 3 : 0;
        if (value.Kind == PackageScriptTypeKind.Array && parameter.Kind == PackageScriptTypeKind.Array)
            return Fits(value.Element!, parameter.Element!) >= 3 ? 3 : 0;
        if (value.Kind == PackageScriptTypeKind.Api && parameter.Kind == PackageScriptTypeKind.Api && value.Loom == parameter.Loom && value.IsHandle)
            return 1;
        return 0;
    }

    // ---------------------------------------------------------------- the script's own methods

    private Val CallUser(FunctionSlot fn, List<PackageScriptArgument> arguments, Context c, int line, bool wantValue)
    {
        if (fn.Unsupported)
        {
            _report.Calls++;
            _report.Placeholder(PackageScriptReason.Language, "method taking a type with no Loom form");
            if (!wantValue)
                _topPlaceholder = true;
            var ph = Placeholder("Method " + fn.Name, new List<(string, LoomExpression?)>(), c);
            return new Val(fn.Returns.Kind == PackageScriptTypeKind.Void ? null : Port(new LoomNameExpression { Name = ph }, "result"), fn.Returns);
        }
        _report.Calls++;
        _report.CallsReal++;
        var call = new LoomCall { Name = fn.Alias };
        var outs = FillArguments(fn, arguments, call, c, line);
        if (!fn.Lowered)
            LowerFunctionNested(fn);
        if (fn.Pure == true && outs.Count == 0)
            return new Val(call, fn.Returns);
        return Emitted(call, fn, outs, c, line);
    }

    // a callee lowered in the middle of a caller, so the caller's tallies are kept apart from it
    private void LowerFunctionNested(FunctionSlot fn)
    {
        var saved = (_statementPlaceholders, _topPlaceholder);
        LowerFunction(fn);
        (_statementPlaceholders, _topPlaceholder) = saved;
    }

    // ---------------------------------------------------------------- engine members

    private Val ApiInvoke(PackageScriptApiType api, Val? target, string name, List<PackageScriptArgument> arguments,
        List<PackageScriptTypeName> typeArguments, Context c, int line, bool wantValue, bool isStatic)
    {
        if (BehaviourCall(api, target, name, arguments, typeArguments, c, line, wantValue, isStatic) is { } behaviour)
            return behaviour;
        if (isStatic && name == "LoadUrl" && api.Name == "VRC.SDK3.StringLoading.VRCStringDownloader" && arguments.Count >= 1)
            return StringDownload(arguments, c, line);
        if (isStatic && name == "Format" && api.Name == "System.String" && arguments.Count >= 2 && arguments.All(a => a.Modifier == null)
            && !(arguments.Count == 2 && TypeOnly(arguments[1].Value, c)?.Kind == PackageScriptTypeKind.Array))
            return FormatText(arguments, c, line);
        if (!isStatic && target != null && ComponentLookups.Contains(name) && EngineLookup(target, name, arguments, typeArguments, c, line) is { } found)
            return found;
        target = OnObject(target);
        var args = new List<Val>();
        var outs = new List<(int Index, PackageScriptExpression Target)>();
        for (int i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.Modifier is "out" or "ref")
            {
                var outTarget = argument.Value;
                outs.Add((i, outTarget));
                if (argument.Modifier == "out")
                {
                    args.Add(new Val(null, PackageScriptType.Unknown));
                    continue;
                }
            }
            args.Add(Expression(argument.Value, c, null));
        }
        PackageScriptType? generic = typeArguments.Count == 1 ? ResolveType(typeArguments[0], Owner(c)) : null;
        var candidates = _api.Members(api, name).Where(m => m.IsStatic == isStatic && (generic != null) == (m.Return == "T" || m.Parameters.Any(p => p.Type == "T"))).ToList();
        if (candidates.Count == 0)
            candidates = _api.Members(api, name).Where(m => m.IsStatic == isStatic).ToList();
        var chosen = Choose(candidates, args, line, api.Display + "." + name, outs.Select(o => o.Index).ToHashSet());
        if (chosen == null)
        {
            // a call that leaves optional trailing parameters out, the delay timing on a delayed event
            var longer = candidates.Where(m => m.Parameters.Count > args.Count).OrderBy(m => m.Parameters.Count).ToList();
            foreach (var member in longer)
            {
                var padded = args.Concat(member.Parameters.Skip(args.Count).Select(p => new Val(null, _api.TypeOfExtern(p.Type)))).ToList();
                if (Choose(new List<PackageScriptApiMember> { member }, padded, line, name, outs.Select(o => o.Index).ToHashSet()) is { } fits)
                {
                    chosen = fits;
                    args = padded;
                    break;
                }
            }
        }
        if (chosen == null)
        {
            _report.Calls++;
            var display = api.Display + "." + name;
            _report.Placeholder(PackageScriptReason.NoNode, display);
            if (!wantValue)
                _topPlaceholder = true;
            var inputs = new List<(string, LoomExpression?)>();
            if (target?.Expr != null)
                inputs.Add(("target", target.Expr));
            for (int i = 0; i < args.Count; i++)
                inputs.Add(("a" + i.ToString(CultureInfo.InvariantCulture), args[i].Expr));
            var ph = Placeholder(display, inputs, c);
            return new Val(Port(new LoomNameExpression { Name = ph }, "result"), generic ?? PackageScriptType.Unknown);
        }
        var outTargets = new Dictionary<int, PackageScriptExpression>();
        foreach (var (index, outTarget) in outs)
        {
            var real = outTarget;
            if (real.Kind == PackageScriptExpressionKind.Declaration)
            {
                var parameterType = index < chosen.Parameters.Count ? _api.TypeOfExtern(chosen.Parameters[index].Type) : PackageScriptType.Unknown;
                var declared = real.Type!.Name == "var" ? parameterType : ResolveType(real.Type, Owner(c));
                DeclareLocal(real.Text, declared, line, c);
                real = new PackageScriptExpression { Kind = PackageScriptExpressionKind.Name, Text = real.Text, Line = line };
            }
            outTargets[index] = real;
        }
        // some mappings hand a value back through a plain argument, a property block filled by its renderer - xlinka
        if (chosen.Mapping != null && Template(chosen).Statements is { } steps)
        {
            for (int i = 0; i < arguments.Count; i++)
            {
                if (outTargets.ContainsKey(i) || arguments[i].Value.Kind is not (PackageScriptExpressionKind.Name or PackageScriptExpressionKind.Member))
                    continue;
                var written = "a" + i.ToString(CultureInfo.InvariantCulture);
                if (steps.Any(s => s is LoomAssignStatement assign && assign.Name == written))
                    outTargets[i] = arguments[i].Value;
            }
        }
        return ApiCall(chosen, target, args, c, line, wantValue, outTargets, generic);
    }

    private PackageScriptApiMember? Choose(List<PackageScriptApiMember> candidates, List<Val> args, int line, string display, HashSet<int>? outs = null)
    {
        PackageScriptApiMember? best = null;
        int bestScore = -1;
        foreach (var member in candidates)
        {
            if (member.Parameters.Count != args.Count)
                continue;
            int score = 0;
            bool fits = true;
            for (int i = 0; i < args.Count; i++)
            {
                if (outs != null && outs.Contains(i))
                {
                    if (!member.Parameters[i].ByRef)
                    {
                        fits = false;
                        break;
                    }
                    score += 2;
                    continue;
                }
                if (member.Parameters[i].Type == "T")
                {
                    score += 1;
                    continue;
                }
                var parameter = _api.TypeOfExtern(member.Parameters[i].Type);
                int fit = Fits(args[i].Type, parameter);
                // one item where a params array goes, Split(',')
                if (fit == 0 && parameter.Kind == PackageScriptTypeKind.Array && Fits(args[i].Type, parameter.Element!) >= 3)
                    fit = 1;
                if (fit == 0 && args[i].StaticApi != null && member.Parameters[i].Type == "SystemType")
                    fit = 3;
                if (fit == 0)
                {
                    fits = false;
                    break;
                }
                score += fit;
            }
            if (fits && score > bestScore)
            {
                best = member;
                bestScore = score;
            }
        }
        return best;
    }

    // op_Addition and friends, looked up on either operand's type - xlinka
    private Val? Operator(string name, Val a, Val? b, Context c, int line, PackageScriptType? to = null)
    {
        var args = b == null ? new List<Val> { a } : new List<Val> { a, b };
        var candidates = new List<PackageScriptApiMember>();
        foreach (var side in args)
        {
            if (side.Type.Api != null)
                candidates.AddRange(_api.Members(side.Type.Api, name).Where(m => m.IsStatic));
        }
        if (to?.Api != null)
            candidates.AddRange(_api.Members(to.Api, name).Where(m => m.IsStatic));
        if (to != null)
            candidates = candidates.Where(m => _api.TypeOfExtern(m.Return).Same(to)).ToList();
        var chosen = Choose(candidates.Distinct().ToList(), args, line, name);
        if (chosen == null)
            return null;
        return ApiCall(chosen, null, args, c, line, wantValue: true);
    }

    private Val ApiCall(PackageScriptApiMember member, Val? target, List<Val> args, Context c, int line, bool wantValue,
        Dictionary<int, PackageScriptExpression>? outs = null, PackageScriptType? generic = null)
    {
        _report.Calls++;
        var returns = member.Return == "T" ? generic ?? PackageScriptType.Unknown : _api.TypeOfExtern(member.Return);
        if (member.Dropped)
        {
            _report.CallsDropped++;
            return new Val(null, returns);
        }
        var converted = new List<Val>();
        for (int i = 0; i < args.Count; i++)
        {
            var type = member.Parameters[i].Type == "T" ? PackageScriptType.Unknown : _api.TypeOfExtern(member.Parameters[i].Type);
            bool spread = type.Kind == PackageScriptTypeKind.Array && args[i].Type.Kind != PackageScriptTypeKind.Array;
            converted.Add(outs != null && outs.ContainsKey(i) || spread || args[i].Parts != null ? args[i] : Convert(args[i], type, c, line));
        }
        if (member.Mapping == null)
        {
            _report.Placeholder(member.Reason == PackageScriptReason.None ? PackageScriptReason.NoNode : member.Reason, member.Display);
            _statementPlaceholders++;
            if (!wantValue)
                _topPlaceholder = true;
            var inputs = new List<(string, LoomExpression?)>();
            if (target?.Expr != null)
                inputs.Add(("target", target.Expr));
            for (int i = 0; i < converted.Count; i++)
                inputs.Add(("a" + i.ToString(CultureInfo.InvariantCulture), converted[i].Expr));
            var ph = Placeholder(member.Display, inputs, c);
            var read = returns.Kind == PackageScriptTypeKind.Void ? null : Port(new LoomNameExpression { Name = ph }, "result");
            if (outs != null)
            {
                foreach (var (index, outTarget) in outs)
                    Store(outTarget, new Val(Port(new LoomNameExpression { Name = ph }, "a" + index.ToString(CultureInfo.InvariantCulture)), PackageScriptType.Unknown), c, line);
            }
            return new Val(read, returns);
        }
        _report.CallsReal++;
        var bindings = new TemplateBindings(target, converted, generic);
        var template = Template(member);
        if (template.Statements != null)
        {
            Val? result = null;
            Statements(template.Statements, bindings, member, returns, outs, c, line, ref result);
            return result ?? new Val(null, returns);
        }
        var expression = Instantiate(template.Expression!, bindings, c);
        if (AsParts(expression, returns, c) is { } composite)
            return composite;
        if (expression is LoomCall top && IsFlowNode(top.Name))
        {
            HoistArguments(top, c);
            if (!wantValue || returns.Kind == PackageScriptTypeKind.Void)
            {
                c.Emit(new LoomNodeStatement { Call = top });
                return new Val(null, returns);
            }
            return new Val(Hoist(top, FirstOutput(top) ?? "result", c, member.Name), returns);
        }
        if (expression is LoomMemberExpression { Target: LoomCall inner } member2 && IsFlowNode(inner.Name))
        {
            HoistArguments(inner, c);
            return new Val(Hoist(inner, member2.Port, c, member.Name), returns);
        }
        return new Val(HoistActions(expression, c), returns);
    }

    // steps that need something to be there get an if round them, a material may not have the property - xlinka
    private void Statements(List<LoomStatement> statements, TemplateBindings bindings, PackageScriptApiMember member, PackageScriptType returns,
        Dictionary<int, PackageScriptExpression>? outs, Context c, int line, ref Val? result)
    {
        foreach (var statement in statements)
        {
            if (statement is LoomAssignStatement assign)
            {
                var value = Instantiate(assign.Value!, bindings, c);
                if (assign.Name.Length == 2 && assign.Name[0] == 's' && char.IsAsciiDigit(assign.Name[1]))
                {
                    bindings.Shared[assign.Name] = Share(HoistActions(value, c), "read");
                    continue;
                }
                if (assign.Name == "result")
                {
                    result = AsParts(value, returns, c) ?? new Val(HoistActions(value, c), returns);
                    continue;
                }
                if (assign.Name.Length > 1 && assign.Name[0] == 'a' && int.TryParse(assign.Name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                    && outs != null && outs.TryGetValue(index, out var outTarget))
                {
                    var outType = _api.TypeOfExtern(member.Parameters[index].Type);
                    Store(outTarget, AsParts(value, outType, c) ?? new Val(HoistActions(value, c), outType), c, line);
                }
                continue;
            }
            if (statement is LoomNodeStatement { Keyword: "if", Call: { } test, Main: { } main } branch)
            {
                var condition = new LoomCall { Name = "if" };
                foreach (var argument in test.Arguments)
                    condition.Arguments.Add(new LoomArgument { Name = argument.Name, Value = argument.Value == null ? null : HoistActions(Instantiate(argument.Value, bindings, c), c) });
                var inside = new LoomBlock();
                LoomBlock? otherwise = branch.Else != null ? new LoomBlock() : null;
                var outer = c.Block;
                try
                {
                    c.Block = inside;
                    Statements(main.Statements, bindings, member, returns, outs, c, line, ref result);
                    if (otherwise != null)
                    {
                        c.Block = otherwise;
                        Statements(branch.Else!.Statements, bindings, member, returns, outs, c, line, ref result);
                    }
                }
                finally
                {
                    c.Block = outer;
                }
                c.Emit(new LoomNodeStatement { Keyword = "if", Call = condition, Main = inside, Else = otherwise });
                continue;
            }
            if (statement is LoomNodeStatement node && node.Call != null)
            {
                var call = (LoomCall)Instantiate(node.Call, bindings, c);
                HoistArguments(call, c);
                c.Emit(new LoomNodeStatement { Call = call });
            }
        }
    }

    private bool IsFlowNode(string type) => KindOf(type) is NodeKind.Action or NodeKind.Flow or NodeKind.Await;

    // an action buried in a value runs as a step first, and the value reads its output
    private LoomExpression HoistActions(LoomExpression expression, Context c)
    {
        switch (expression)
        {
            case LoomCall call:
                HoistArguments(call, c);
                if (IsFlowNode(call.Name))
                    return Hoist(call, FirstOutput(call) ?? "result", c, call.Name);
                return call;
            case LoomMemberExpression { Target: LoomCall inner } member:
                HoistArguments(inner, c);
                if (IsFlowNode(inner.Name))
                    return Hoist(inner, member.Port, c, inner.Name);
                return member;
        }
        return expression;
    }

    private void HoistArguments(LoomCall call, Context c)
    {
        foreach (var argument in call.Arguments)
        {
            if (argument.Value != null)
                argument.Value = HoistActions(argument.Value, c);
        }
    }

    // ---------------------------------------------------------------- templates

    private sealed class TemplateForm
    {
        public LoomExpression? Expression;
        public List<LoomStatement>? Statements;
    }

    private sealed record TemplateBindings(Val? Target, List<Val> Args, PackageScriptType? Generic)
    {
        // s0 to s9, values a block of statements reads more than once
        public Dictionary<string, LoomExpression> Shared { get; } = new(StringComparer.Ordinal);
    }

    private static readonly Dictionary<string, TemplateForm> Templates = new(StringComparer.Ordinal);

    private static TemplateForm Template(PackageScriptApiMember member)
    {
        var mapping = member.Mapping!;
        lock (Templates)
        {
            if (Templates.TryGetValue(mapping, out var known))
                return known;
            var diagnostics = new List<LoomDiagnostic>();
            var form = new TemplateForm();
            if (mapping.StartsWith('{'))
            {
                var unit = LoomText.ParseSyntax("loom 1;\non Template() " + mapping, diagnostics);
                if (unit?.Items.FirstOrDefault() is LoomEventItem item)
                    form.Statements = item.Body.Statements;
            }
            else
            {
                // wrapped as an argument, so a bare name, a literal or an output read reads as well as a call
                var unit = LoomText.ParseSyntax("loom 1;\nlet template = T(v: " + mapping + ");", diagnostics);
                if (unit?.Items.FirstOrDefault() is LoomLetItem { Value: LoomCall wrapper } && wrapper.Arguments.Count == 1)
                    form.Expression = wrapper.Arguments[0].Value;
            }
            if (form.Expression == null && form.Statements == null)
                throw new PackageScriptException(0, $"the table's mapping for {member.Signature} does not read: {string.Join("; ", diagnostics)}");
            Templates[mapping] = form;
            return form;
        }
    }

    // a template's syntax copied with the receiver and arguments put in, and its lowercase helpers spelled out
    private LoomExpression Instantiate(LoomExpression template, TemplateBindings b, Context c)
    {
        switch (template)
        {
            case LoomNameExpression name when !name.IsNodeId:
                if (b.Shared.TryGetValue(name.Name, out var shared))
                    return shared;
                return Bound(name.Name, b) ?? throw new PackageScriptException(0, $"a mapping names '{name.Name}', which is no argument");
            case LoomLiteral literal:
                return new LoomLiteral { Kind = literal.Kind, Bool = literal.Bool, Number = literal.Number, Text = literal.Text, Numbers = literal.Numbers, NumberType = literal.NumberType };
            case LoomMemberExpression member:
                // a part of a struct argument, a0.origin
                if (member.Target is LoomNameExpression { IsNodeId: false } holder && BoundVal(holder.Name, b) is { Parts: { } parts })
                    return parts.GetValueOrDefault(member.Port) ?? throw new PackageScriptException(0, $"no part {member.Port}");
                return Port(Instantiate(member.Target, b, c), member.Port);
            case LoomCall call when call.Name.Length > 0 && char.IsAsciiLetterLower(call.Name[0]):
                return Helper(call, b, c);
            case LoomCall call:
                {
                    var copy = new LoomCall { Name = call.Name, Signature = call.Signature == "T" ? b.Generic?.Loom : call.Signature };
                    foreach (var argument in call.Arguments)
                    {
                        if (argument.Value is LoomNameExpression { IsNodeId: false } bare && IsArgumentName(bare.Name) && Bound(bare.Name, b) == null)
                            continue;
                        var value = argument.Value == null ? null : Instantiate(argument.Value, b, c);
                        copy.Arguments.Add(new LoomArgument { Name = argument.Name, Value = value });
                    }
                    return copy;
                }
            case LoomOperator op:
                {
                    var copy = new LoomOperator { Op = op.Op, Parenthesized = op.Parenthesized };
                    foreach (var operand in op.Operands)
                        copy.Operands.Add(Instantiate(operand, b, c));
                    return copy;
                }
        }
        throw new PackageScriptException(0, "a mapping holds something it cannot copy");
    }

    private static bool IsArgumentName(string name) => name == "target" || (name.Length >= 2 && name[0] == 'a' && char.IsAsciiDigit(name[1]));

    private static Val? BoundVal(string name, TemplateBindings b)
    {
        if (name == "target")
            return b.Target;
        if (name.Length >= 2 && name[0] == 'a' && int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index < b.Args.Count)
            return b.Args[index];
        return null;
    }

    private LoomExpression? Bound(string name, TemplateBindings b)
    {
        switch (name)
        {
            case "target":
                return b.Target?.Expr;
            case "self":
                return new LoomNameExpression { Name = SelfBinding() };
            case "root":
                return new LoomNameExpression { Name = RootBinding() };
        }
        if (name.Length >= 2 && name[0] == 'a' && int.TryParse(name[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            return index < b.Args.Count ? b.Args[index].Expr : null;
        return null;
    }

    private static readonly LoomLiteral MirrorLanes = Lanes(-1, 1, 1);

    // world space in and out goes across the import's mirror - xlinka
    private LoomExpression Helper(LoomCall call, TemplateBindings b, Context c)
    {
        LoomExpression Arg(int i) => i < call.Arguments.Count && call.Arguments[i].Value != null
            ? Instantiate(call.Arguments[i].Value!, b, c)
            : throw new PackageScriptException(0, $"{call.Name} takes {i + 1} arguments");
        LoomExpression Mirror(LoomExpression v) => Node("Multiply", "float3,float3", ("a", v), ("b", Lanes(-1, 1, 1)));
        LoomExpression MirrorRotation(LoomExpression q)
        {
            var split = Share(Node("SplitRotation", "floatQ", ("rotation", q)), "rotation");
            return Node("MakeRotation", "float,float,float,float", ("x", Port(split, "x")), ("y", Node("Negate", "float", ("value", Port(split, "y")))),
                ("z", Node("Negate", "float", ("value", Port(split, "z")))), ("w", Port(split, "w")));
        }
        LoomExpression Root() => new LoomNameExpression { Name = RootBinding() };
        switch (call.Name)
        {
            case "mirror":
                return Mirror(Arg(0));
            case "mirrorQ":
                return MirrorRotation(Arg(0));
            case "pointOut":
                return Mirror(Port(Node("ConvertPoint", "slot,slot,float3", ("to", Root()), ("point", Arg(0))), "converted"));
            case "pointIn":
                return Port(Node("ConvertPoint", "slot,slot,float3", ("from", Root()), ("point", Mirror(Arg(0)))), "converted");
            case "dirOut":
                return Mirror(Port(Node("ConvertDirection", "slot,slot,float3", ("to", Root()), ("direction", Arg(0))), "converted"));
            case "dirIn":
                return Port(Node("ConvertDirection", "slot,slot,float3", ("from", Root()), ("direction", Mirror(Arg(0)))), "converted");
            case "vecOut":
                return Mirror(Port(Node("ConvertVector", "slot,slot,float3", ("to", Root()), ("vector", Arg(0))), "converted"));
            case "vecIn":
                return Port(Node("ConvertVector", "slot,slot,float3", ("from", Root()), ("vector", Mirror(Arg(0)))), "converted");
            case "rotOut":
                return MirrorRotation(Port(Node("ConvertRotation", "slot,slot,floatQ", ("to", Root()), ("rotation", Arg(0))), "converted"));
            case "rotIn":
                return Port(Node("ConvertRotation", "slot,slot,floatQ", ("from", Root()), ("rotation", MirrorRotation(Arg(0)))), "converted");
            case "personOut":
                return HalfTurn(MirrorRotation(Port(Node("ConvertRotation", "slot,slot,floatQ", ("to", Root()), ("rotation", Arg(0))), "converted")));
            case "personIn":
                return Port(Node("ConvertRotation", "slot,slot,floatQ", ("from", Root()), ("rotation", MirrorRotation(HalfTurn(Arg(0))))), "converted");
            case "share":
                // a step inside runs first, the shared value reads what it gave
                return Share(HoistActions(Arg(0), c), "shared");
            case "sky":
                // the import's own sky, on its slot under the world it built
                return Share(Node("FindComponent", "slot,string,bool", ("slot", Node("FindChild", "slot,string,bool,bool,int", ("slot", Root()), ("name", Lit("Sky")),
                    ("maxDepth", Lit(1)))), ("type", Lit("Skybox"))), "sky");
            case "axis":
            case "button":
            case "buttonDown":
            case "buttonUp":
                return InputByName(call.Name, call.Arguments.Count == 1 && call.Arguments[0].Value is LoomNameExpression { IsNodeId: false } axisName ? BoundVal(axisName.Name, b) : null, c);
            case "inverseQ":
                {
                    var split = Share(Node("SplitRotation", "floatQ", ("rotation", Arg(0))), "rotation");
                    return Node("MakeRotation", "float,float,float,float", ("x", Node("Negate", "float", ("value", Port(split, "x")))),
                        ("y", Node("Negate", "float", ("value", Port(split, "y")))), ("z", Node("Negate", "float", ("value", Port(split, "z")))), ("w", Port(split, "w")));
                }
            case "text":
            case "notNull":
            case "enumName":
                {
                    var held = call.Arguments.Count == 1 && call.Arguments[0].Value is LoomNameExpression { IsNodeId: false } argument ? BoundVal(argument.Name, b) : null;
                    if (held == null)
                        throw new PackageScriptException(0, $"{call.Name} takes one argument by name");
                    switch (call.Name)
                    {
                        case "text":
                            return ToText(held, null, c, 0);
                        case "notNull":
                            return Truth(held, c, 0).Expr!;
                        default:
                            if (held.Expr is LoomLiteral { Kind: LoomLiteralKind.Number } number && held.Type.EnumValues != null)
                            {
                                foreach (var (key, value) in held.Type.EnumValues)
                                {
                                    if (value == (int)number.Number)
                                        return Lit(key);
                                }
                            }
                            throw new PackageScriptException(0, "an enum named here has to be written out");
                    }
                }
            case "tracking":
                return Tracking(Arg(0), Arg(1));
            case "owner":
                return OwnerOf(Arg(0));
            case "playerData":
                return Lit(StorePath());
            case "keep":
                return Keep(Arg(0));
            case "pointsOut":
            case "dirsOut":
                {
                    // every point or direction of a list carried out across the mirror and root, into a list of its own
                    var source = Arg(0);
                    var made = Hoist(Node("NewList", "float3"), "list", c, "converted");
                    var alias = Temp("each");
                    var each = new LoomNodeStatement { Keyword = "foreach", Call = KeywordCall("foreach", ("list", source)), Alias = alias, Main = new LoomBlock() };
                    each.Call.Signature = "float3";
                    var item = Port(new LoomNameExpression { Name = alias }, "item");
                    var converted = call.Name == "pointsOut"
                        ? Mirror(Port(Node("ConvertPoint", "slot,slot,float3", ("to", Root()), ("point", item)), "converted"))
                        : Mirror(Port(Node("ConvertDirection", "slot,slot,float3", ("to", Root()), ("direction", item)), "converted"));
                    each.Main.Statements.Add(new LoomNodeStatement { Call = Node("ListAdd", "float3", ("list", made), ("item", converted)) });
                    c.Emit(each);
                    return made;
                }
            case "bone":
                {
                    // a bone written out is that body node, one worked out as the script runs has no node to name it
                    var held = call.Arguments.Count == 1 && call.Arguments[0].Value is LoomNameExpression { IsNodeId: false } argument ? BoundVal(argument.Name, b) : null;
                    if (held?.Expr is LoomLiteral { Kind: LoomLiteralKind.Number } number && PackageScriptBones.NodeOf((int)number.Number) is { } node)
                        return Lit(node);
                    _report.CallsReal--;
                    _report.Placeholder(PackageScriptReason.Player, "Player bone worked out as it runs");
                    return Port(new LoomNameExpression { Name = Placeholder("Player bone", new List<(string, LoomExpression?)> { ("bone", held?.Expr) }, c) }, "result");
                }
            case "formatted":
                {
                    var held = call.Arguments.Count == 2 && call.Arguments[0].Value is LoomNameExpression { IsNodeId: false } number ? BoundVal(number.Name, b) : null;
                    var format = call.Arguments.Count == 2 && call.Arguments[1].Value is LoomNameExpression { IsNodeId: false } spec ? BoundVal(spec.Name, b) : null;
                    if (held == null)
                        throw new PackageScriptException(0, "a format has to be written out");
                    // a format held in a field is only known as the script runs, the number is written in full then
                    return ToText(held, format?.Expr is LoomLiteral { Kind: LoomLiteralKind.String } written ? written.Text : null, c, 0);
                }
            case "parts":
                {
                    var marker = new LoomCall { Name = "parts" };
                    foreach (var argument in call.Arguments)
                        marker.Arguments.Add(new LoomArgument { Name = argument.Name, Value = argument.Value == null ? null : Instantiate(argument.Value, b, c) });
                    return marker;
                }
        }
        throw new PackageScriptException(0, $"a mapping calls {call.Name}, which is no helper");
    }

    // our heads hands and feet look down -Z and the package's down +Z, so a user rotation crossing over takes a half
    // turn about its own up on top of the mirror. world objects dont, they were built there - xlinka
    private LoomExpression HalfTurn(LoomExpression q)
        => Node("CombineRotations", "floatQ,floatQ", ("first", Lanes(0, 1, 0, 0)), ("then", q));

    // the kind is nearly always a constant so thats one read, otherwise every one gets read and the kind picks - xlinka
    private LoomExpression Tracking(LoomExpression user, LoomExpression kind)
    {
        LoomExpression Root() => new LoomNameExpression { Name = RootBinding() };
        LoomExpression PointOut(LoomExpression p) => Node("Multiply", "float3,float3", ("a", Port(Node("ConvertPoint", "slot,slot,float3", ("to", Root()), ("point", p)), "converted")), ("b", Lanes(-1, 1, 1)));
        LoomExpression RotOut(LoomExpression q)
        {
            var converted = Port(Node("ConvertRotation", "slot,slot,floatQ", ("to", Root()), ("rotation", q)), "converted");
            var split = Share(Node("SplitRotation", "floatQ", ("rotation", converted)), "rotation");
            return HalfTurn(Node("MakeRotation", "float,float,float,float", ("x", Port(split, "x")), ("y", Node("Negate", "float", ("value", Port(split, "y")))),
                ("z", Node("Negate", "float", ("value", Port(split, "z")))), ("w", Port(split, "w"))));
        }
        (LoomExpression Position, LoomExpression Rotation) One(int which)
        {
            switch (which)
            {
                case 1:
                case 2:
                    {
                        var hand = Share(Node("UserTrackedSlot", "user,bodyNode", ("user", user), ("node", Lit(which == 1 ? "LeftHand" : "RightHand"))), "hand");
                        return (PointOut(Node("SlotPosition", "slot", ("slot", hand))), RotOut(Node("SlotRotation", "slot", ("slot", hand))));
                    }
                case 3:
                    {
                        var body = Share(Node("UserBodyRoot", "user", ("user", user)), "body");
                        return (PointOut(Node("SlotPosition", "slot", ("slot", body))), RotOut(Node("SlotRotation", "slot", ("slot", body))));
                    }
                default:
                    return (PointOut(Node("HeadPosition", "user", ("user", user))), RotOut(Node("HeadOrientation", "user", ("user", user))));
            }
        }
        var marker = new LoomCall { Name = "parts" };
        if (kind is LoomLiteral { Kind: LoomLiteralKind.Number } literal)
        {
            var (position, rotation) = One((int)literal.Number);
            marker.Arguments.Add(new LoomArgument { Name = "position", Value = position });
            marker.Arguments.Add(new LoomArgument { Name = "rotation", Value = rotation });
            return marker;
        }
        var shared = Share(kind, "kind");
        var head = One(0);
        var left = One(1);
        var right = One(2);
        LoomExpression Pick(string type, LoomExpression h, LoomExpression l, LoomExpression r)
            => Node("Conditional", type, ("condition", Node("IsEqual", "int,int", ("a", shared), ("b", Lit(1)))), ("whenTrue", l),
                ("whenFalse", Node("Conditional", type, ("condition", Node("IsEqual", "int,int", ("a", shared), ("b", Lit(2)))), ("whenTrue", r), ("whenFalse", h))));
        marker.Arguments.Add(new LoomArgument { Name = "position", Value = Pick("float3", head.Position, left.Position, right.Position) });
        marker.Arguments.Add(new LoomArgument { Name = "rotation", Value = Pick("floatQ", head.Rotation, left.Rotation, right.Rotation) });
        return marker;
    }

    // input names read local controls and unknown names stay placeholders
    // mouse wheel axes use a tenth per notch - xlinka
    private LoomExpression InputByName(string kind, Val? held, Context c)
    {
        var text = held?.Expr is LoomLiteral { Kind: LoomLiteralKind.String } literal ? literal.Text : null;
        LoomExpression Lane(LoomExpression vector, string lane) => Port(Node("SplitVector", "float2", ("vector", vector)), lane);
        LoomExpression Hand(bool right, string port) => Port(Node("ControllerState", "bool,user", ("right", Lit(right))), port);
        var state = kind switch { "buttonDown" => "pressed", "buttonUp" => "released", _ => "held" };
        LoomExpression? read = kind == "axis"
            ? text switch
            {
                "Horizontal" => Lane(Port(Node("MoveInput", null), "value"), "x"),
                "Vertical" => Lane(Port(Node("MoveInput", null), "value"), "y"),
                "Mouse ScrollWheel" => Node("Multiply", "float,float", ("a", Port(Node("MouseWheel", "user"), "scroll")), ("b", Lit(0.1f))),
                "Oculus_CrossPlatform_PrimaryIndexTrigger" => Hand(false, "trigger"),
                "Oculus_CrossPlatform_SecondaryIndexTrigger" => Hand(true, "trigger"),
                "Oculus_CrossPlatform_PrimaryHandTrigger" => Hand(false, "grip"),
                "Oculus_CrossPlatform_SecondaryHandTrigger" => Hand(true, "grip"),
                _ => null,
            }
            : text switch
            {
                "Jump" => Port(Node("PrimaryButton", "bool,actionButton", ("action", Lit("Jump"))), state),
                "Fire1" => Port(Node("MouseButtonState", "int,user", ("button", Lit(0))), state),
                "Fire2" => Port(Node("MouseButtonState", "int,user", ("button", Lit(1))), state),
                _ => null,
            };
        if (read != null)
            return read;
        _report.CallsReal--;
        var what = (kind == "axis" ? "Input axis" : "Input button") + (text != null ? " " + text : " worked out as it runs");
        _report.Placeholder(PackageScriptReason.NoNode, what);
        return Port(new LoomNameExpression { Name = Placeholder(kind == "axis" ? "Input axis" : "Input button", new List<(string, LoomExpression?)> { ("name", held?.Expr) }, c) }, "result");
    }

    // a parts(...) a mapping made, as a struct value, each part run first if it is a step
    private Val? AsParts(LoomExpression expression, PackageScriptType type, Context c)
    {
        if (expression is not LoomCall { Name: "parts" } marker)
            return null;
        var parts = new Dictionary<string, LoomExpression?>(StringComparer.Ordinal);
        foreach (var argument in marker.Arguments)
            parts[argument.Name!] = argument.Value == null ? null : HoistActions(argument.Value, c);
        return new Val(null, type) { Parts = parts };
    }

    // one node read in several places, as a let so it is one card
    private LoomExpression Share(LoomExpression value, string hint)
    {
        if (value is not (LoomCall or LoomOperator))
            return value;
        // the same stateless read twice is one card, one a rolled back statement took away gets made again - xlinka
        string? key = PureKey(value);
        if (key != null && _shared.TryGetValue(key, out var made) && _lets.Contains(made))
            return new LoomNameExpression { Name = made.Name };
        var alias = Symbol(hint + "_" + (++_temp).ToString(CultureInfo.InvariantCulture));
        var let = new LoomLetItem { Name = alias, Value = value };
        _lets.Add(let);
        if (key != null)
            _shared[key] = let;
        return new LoomNameExpression { Name = alias };
    }

    private readonly Dictionary<string, LoomLetItem> _shared = new(StringComparer.Ordinal);

    // a value made of plain reads and sums only, spelled out whole, or null when some node in it remembers anything
    private string? PureKey(LoomExpression value)
    {
        var text = new System.Text.StringBuilder();
        return PureKey(value, text, 0) ? text.ToString() : null;
    }

    private bool PureKey(LoomExpression? value, System.Text.StringBuilder text, int depth)
    {
        if (depth > 64)
            return false;
        switch (value)
        {
            case null:
                text.Append('~');
                return true;
            case LoomNameExpression name:
                text.Append(name.IsNodeId ? "@" : "$").Append(name.Name).Append(';');
                return true;
            case LoomLiteral literal:
                text.Append('#').Append((int)literal.Kind).Append(':').Append(literal.Bool).Append(':')
                    .Append(literal.Number.ToString("R", CultureInfo.InvariantCulture)).Append(':').Append(literal.NumberType).Append(':')
                    .Append(literal.Text?.Length ?? -1).Append(':').Append(literal.Text).Append(':')
                    .Append(string.Join(",", literal.Numbers.Select(n => n.ToString("R", CultureInfo.InvariantCulture)))).Append(':').Append(literal.Binding).Append(';');
                return true;
            case LoomMemberExpression member:
                text.Append('.').Append(member.Port).Append('(');
                if (!PureKey(member.Target, text, depth + 1))
                    return false;
                text.Append(')');
                return true;
            case LoomOperator op:
                text.Append('o').Append(op.Op).Append(op.Operands.Count).Append('(');
                foreach (var operand in op.Operands)
                {
                    if (!PureKey(operand, text, depth + 1))
                        return false;
                }
                text.Append(')');
                return true;
            case LoomCall call:
                if (KindOf(call.Name) is not (NodeKind.Value or NodeKind.Read))
                    return false;
                text.Append('c').Append(call.Name).Append('<').Append(call.Signature).Append(">(");
                foreach (var argument in call.Arguments)
                {
                    text.Append(argument.Name).Append('=');
                    if (!PureKey(argument.Value, text, depth + 1))
                        return false;
                }
                text.Append(')');
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- placeholders

    // off the flow so the method around it still runs, its inputs get wired in so the card shows them - xlinka
    private string Placeholder(string original, List<(string Port, LoomExpression? Value)> inputs, Context c)
    {
        _statementPlaceholders++;
        if (_lowering.Count > 0)
            _lowering.Peek().Placeholders++;
        var alias = Symbol("missing_" + (++_temp).ToString(CultureInfo.InvariantCulture));
        var raw = new LoomRawItem { Alias = alias, Type = NodePlaceholder.For(original) };
        var ports = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (port, value) in inputs)
        {
            if (value == null)
                continue;
            raw.Arguments.Add(new LoomArgument { Name = PortName(port, ports), Value = value });
        }
        _raws.Add(raw);
        return alias;
    }

    // ---------------------------------------------------------------- what runs flow

    private HashSet<string>? _actionNames;

    // names of engine members whose nodes are steps, so a call to one cannot sit inside a node that picks
    private HashSet<string> ActionNames()
    {
        if (_actionNames != null)
            return _actionNames;
        _actionNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in _api.Types)
        {
            foreach (var (name, members) in type.Members)
            {
                foreach (var member in members)
                {
                    if (member.Mapping == null)
                        continue;
                    var form = Template(member);
                    if (form.Statements != null || (form.Expression != null && HasFlowNode(form.Expression)))
                        _actionNames.Add(name.StartsWith("get_", StringComparison.Ordinal) ? name[4..] : name);
                }
            }
        }
        return _actionNames;
    }

    private bool HasFlowNode(LoomExpression e) => e switch
    {
        LoomCall call => IsFlowNode(call.Name) || call.Arguments.Any(a => a.Value != null && HasFlowNode(a.Value)),
        LoomMemberExpression member => HasFlowNode(member.Target),
        LoomOperator op => op.Operands.Any(HasFlowNode),
        _ => false,
    };

    private bool NeedsFlow(PackageScriptExpression root, Context c)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            switch (e.Kind)
            {
                case PackageScriptExpressionKind.Assign:
                case PackageScriptExpressionKind.Postfix:
                case PackageScriptExpressionKind.NewArray:
                    return true;
                case PackageScriptExpressionKind.Unary when e.Text is "++" or "--":
                    return true;
                case PackageScriptExpressionKind.Invoke:
                    {
                        if (e.Arguments.Any(a => a.Modifier is "out" or "ref"))
                            return true;
                        var name = e.Target!.Kind is PackageScriptExpressionKind.Name or PackageScriptExpressionKind.Member ? e.Target.Text : string.Empty;
                        bool own = e.Target.Kind == PackageScriptExpressionKind.Name || e.Target.Target?.Kind is PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base;
                        if (own)
                        {
                            var methods = _functions.Values.Where(f => f.Kind == "method" && f.Member.Name == name).ToList();
                            if (methods.Count > 0)
                            {
                                foreach (var f in methods)
                                {
                                    if (!f.Lowered)
                                        LowerFunctionNested(f);
                                    if (f.Pure != true)
                                        return true;
                                }
                                break;
                            }
                        }
                        if (ActionNames().Contains(name))
                            return true;
                        break;
                    }
                case PackageScriptExpressionKind.Name when _class.Property(e.Text) is { } property:
                    {
                        var getter = FunctionOf(property, "get");
                        if (getter != null)
                        {
                            if (!getter.Lowered)
                                LowerFunctionNested(getter);
                            if (getter.Pure != true)
                                return true;
                        }
                        break;
                    }
            }
            foreach (var child in PackageScriptWalk.Children(e))
                stack.Push(child);
        }
        return false;
    }
}
