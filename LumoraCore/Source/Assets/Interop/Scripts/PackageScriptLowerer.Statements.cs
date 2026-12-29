// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed partial class PackageScriptLowerer
{
    private bool _topPlaceholder;

    // atTurnEnd: nothing runs after this list before the loop around it starts its next turn, so a continue here is
    // just the end of the flow and a branch that leaves can take the rest of the list as its other side
    private void Statements(List<PackageScriptStatement> list, Context c, bool atTurnEnd = false)
    {
        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            bool last = i == list.Count - 1;
            if (!last && atTurnEnd && s.Kind == PackageScriptStatementKind.If && s.Then != null)
            {
                bool thenLeaves = PackageScriptWalk.AlwaysLeaves(s.Then);
                bool elseLeaves = s.Else != null && PackageScriptWalk.AlwaysLeaves(s.Else);
                if (thenLeaves != elseLeaves)
                {
                    var rest = list.GetRange(i + 1, list.Count - i - 1);
                    IfWithRest(s, rest, restOnElse: thenLeaves, c);
                    return;
                }
            }
            Guarded(s, c, atTurnEnd && last);
            if (!last && (Leaves(s, c)))
            {
                var guard = Guard(c);
                if (guard == null)
                    continue;
                var rest = list.GetRange(i + 1, list.Count - i - 1);
                var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", guard)), Main = new LoomBlock() };
                c.Emit(branch);
                Inside(c, branch.Main, () => Statements(rest, c, atTurnEnd));
                return;
            }
        }
    }

    // one statement, and one that does not convert becomes a placeholder card of its own, with whatever it had put
    // down taken back, so the statements around it in the method still convert -xlinka
    private void Guarded(PackageScriptStatement s, Context c, bool atTurnEnd)
    {
        var block = c.Block;
        int statements = block.Statements.Count, breakables = c.Breakables.Count, depth = c.Depth, outs = c.Outs.Count, lets = _lets.Count, raws = _raws.Count;
        try
        {
            Statement(s, c, atTurnEnd);
        }
        catch (PackageScriptException ex)
        {
            c.Block = block;
            if (block.Statements.Count > statements)
                block.Statements.RemoveRange(statements, block.Statements.Count - statements);
            if (c.Breakables.Count > breakables)
                c.Breakables.RemoveRange(breakables, c.Breakables.Count - breakables);
            if (c.Outs.Count > outs)
                c.Outs.RemoveRange(outs, c.Outs.Count - outs);
            c.PopTo(depth);
            if (_lets.Count > lets)
                _lets.RemoveRange(lets, _lets.Count - lets);
            if (_raws.Count > raws)
                _raws.RemoveRange(raws, _raws.Count - raws);
            _report.Statements++;
            Unsupported("statement on line " + s.Line.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, c);
        }
    }

    // a break or continue in it can leave the statements after it unrun
    private static bool Leaves(PackageScriptStatement s, Context c)
    {
        if (c.Breakables.Count == 0)
            return false;
        return PackageScriptWalk.Breaks(s) || (c.InnermostLoop() != null && PackageScriptWalk.Continues(s));
    }

    private LoomExpression? Guard(Context c)
    {
        var flags = new List<LoomExpression>();
        var inner = c.Breakables[^1];
        if (inner.BreakFlag != null)
            flags.Add(new LoomNameExpression { Name = inner.BreakFlag });
        var loop = c.InnermostLoop();
        if (loop?.ContinueFlag != null)
            flags.Add(new LoomNameExpression { Name = loop.ContinueFlag });
        if (!ReferenceEquals(loop, inner) && loop?.BreakFlag != null && loop.BreakFlag != inner.BreakFlag)
            flags.Add(new LoomNameExpression { Name = loop.BreakFlag });
        if (flags.Count == 0)
            return null;
        LoomExpression any = flags[0];
        for (int i = 1; i < flags.Count; i++)
            any = Node("Or", "bool,bool", ("a", any), ("b", flags[i]));
        return Node("Not", "bool", ("value", any));
    }

    private static void Inside(Context c, LoomBlock block, Action fill)
    {
        var outer = c.Block;
        c.Block = block;
        try
        {
            fill();
        }
        finally
        {
            c.Block = outer;
        }
    }

    private void IfWithRest(PackageScriptStatement s, List<PackageScriptStatement> rest, bool restOnElse, Context c)
    {
        _report.Statements++;
        _report.StatementsReal++;
        var condition = Condition(s.Expression!, c);
        var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", condition)), Main = new LoomBlock(), Else = new LoomBlock() };
        c.Emit(branch);
        c.Push();
        Inside(c, branch.Main, () =>
        {
            Branch(s.Then!, c, atTurnEnd: true);
            if (!restOnElse)
                Statements(rest, c, atTurnEnd: true);
        });
        c.Pop();
        c.Push();
        Inside(c, branch.Else, () =>
        {
            if (s.Else != null)
                Branch(s.Else, c, atTurnEnd: true);
            if (restOnElse)
                Statements(rest, c, atTurnEnd: true);
        });
        c.Pop();
    }

    private void Branch(PackageScriptStatement s, Context c, bool atTurnEnd)
    {
        if (s.Kind == PackageScriptStatementKind.Block)
        {
            c.Push();
            Statements(s.Body, c, atTurnEnd);
            c.Pop();
        }
        else
        {
            Statements(new List<PackageScriptStatement> { s }, c, atTurnEnd);
        }
    }

    private void Statement(PackageScriptStatement s, Context c, bool atTurnEnd)
    {
        switch (s.Kind)
        {
            case PackageScriptStatementKind.Block:
                c.Push();
                Statements(s.Body, c, atTurnEnd);
                c.Pop();
                return;
            case PackageScriptStatementKind.Empty:
                return;
            case PackageScriptStatementKind.Expression:
                Counted(s, c, () => ExpressionStatement(s.Expression!, c));
                return;
            case PackageScriptStatementKind.Local:
                foreach (var (name, value) in s.Declarations)
                {
                    var declared = s.Type!.Name == "var" ? null : ResolveType(s.Type, Owner(c));
                    // a token read out of a list or dictionary is the value it holds, typed by what was put in
                    if (declared?.Api?.Name == "VRC.SDK3.Data.DataToken" && value != null)
                        declared = null;
                    if (declared == null && value is { Kind: PackageScriptExpressionKind.New, Type: { } made })
                        declared = ResolveType(made, Owner(c)) is { } madeType && (IsDataList(madeType) || IsDataDictionary(madeType)) ? madeType : null;
                    var collection = declared != null ? DataCollection(name, declared, c) : null;
                    if (collection?.Kind == PackageScriptTypeKind.Unknown)
                        declared = collection;
                    else if (collection != null)
                    {
                        var held = DeclareLocal(name, collection, s.Line, c);
                        if (value != null)
                            Counted(s, c, () => Store(held, value.Kind == PackageScriptExpressionKind.New ? NewCollection(collection, c) : Convert(Expression(value, c, collection), collection, c, s.Line), c, s.Line));
                        continue;
                    }
                    if (s.IsConst && value != null)
                    {
                        var type = declared ?? PackageScriptType.Unknown;
                        if (ConstantOf(value, type) is { } constant)
                        {
                            c.Parameter(name, constant, type.Kind == PackageScriptTypeKind.Unknown ? TypeOfConstant(constant) : type);
                            continue;
                        }
                    }
                    if (value == null)
                    {
                        if (declared == null)
                            throw Fail(s.Line, $"'{name}' has no type");
                        // a local nothing here can hold reads as nothing, and what is put in it later is what it reads,
                        // so the method around it still converts and only what uses it is a placeholder -xlinka
                        if (declared.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object || declared.Loom == null && !declared.IsComposite)
                        {
                            c.Parameter(name, new LoomLiteral { Kind = LoomLiteralKind.Null }, PackageScriptType.Unknown);
                            c.Lookup(name)!.Holder = true;
                            continue;
                        }
                        DeclareLocal(name, declared, s.Line, c);
                        continue;
                    }
                    Counted(s, c, () =>
                    {
                        var v = Expression(value, c, declared);
                        var type = declared ?? v.Type;
                        if (type.Kind is PackageScriptTypeKind.Unknown or PackageScriptTypeKind.Object || type.Loom == null && !type.IsComposite)
                        {
                            // nothing here can hold it, so the name reads the placeholder it came from
                            c.Parameter(name, v.Expr ?? new LoomLiteral { Kind = LoomLiteralKind.Null }, PackageScriptType.Unknown);
                            return;
                        }
                        var local = DeclareLocal(name, type, s.Line, c);
                        Store(local, Convert(v, type, c, s.Line), c, s.Line);
                    });
                }
                return;
            case PackageScriptStatementKind.If:
                {
                    _report.Statements++;
                    _report.StatementsReal++;
                    var condition = Condition(s.Expression!, c);
                    var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", condition)), Main = new LoomBlock() };
                    c.Emit(branch);
                    Inside(c, branch.Main, () => Branch(s.Then!, c, atTurnEnd));
                    if (s.Else != null)
                    {
                        branch.Else = new LoomBlock();
                        Inside(c, branch.Else, () => Branch(s.Else, c, atTurnEnd));
                    }
                    return;
                }
            case PackageScriptStatementKind.Return:
                Counted(s, c, () =>
                {
                    if (s.Expression == null)
                    {
                        Return(null, c);
                        return;
                    }
                    var want = c.Function?.Returns ?? PackageScriptType.Void;
                    var value = Expression(s.Expression, c, want);
                    Return(Convert(value, want, c, s.Line), c);
                });
                return;
            case PackageScriptStatementKind.Break:
                {
                    var target = c.Breakables.Count > 0 ? c.Breakables[^1] : throw Fail(s.Line, "break outside a loop");
                    if (target.BreakFlag != null)
                        c.Emit(Write(target.BreakFlag, Lit(true)));
                    return;
                }
            case PackageScriptStatementKind.Continue:
                {
                    var loop = c.InnermostLoop() ?? throw Fail(s.Line, "continue outside a loop");
                    if (atTurnEnd && ReferenceEquals(loop, c.Breakables[^1]))
                        return;
                    loop.ContinueFlag ??= ContinueFlag(loop);
                    c.Emit(Write(loop.ContinueFlag, Lit(true)));
                    return;
                }
            case PackageScriptStatementKind.For:
                ForLoop(s, c);
                return;
            case PackageScriptStatementKind.Foreach:
                ForeachLoop(s, c);
                return;
            case PackageScriptStatementKind.While:
                WhileLoop(s, c);
                return;
            case PackageScriptStatementKind.Do:
                DoLoop(s, c);
                return;
            case PackageScriptStatementKind.Switch:
                Switch(s, c, atTurnEnd);
                return;
            case PackageScriptStatementKind.Throw:
                Counted(s, c, () => Unsupported("throw", "throw stops a behaviour, there is nothing here to stop", c));
                return;
            default:
                Counted(s, c, () => Unsupported(s.Unsupported ?? s.Kind.ToString(), "outside the subset", c));
                return;
        }
    }

    private PackageScriptTypeDeclaration? Owner(Context c) => c.Function?.Member.Owner ?? _class.Parts.FirstOrDefault();

    private Local DeclareLocal(string name, PackageScriptType type, int line, Context c) => c.Declare(name, type, line);

    private void Store(Local local, Val value, Context c, int line)
    {
        if (local.Parts != null)
        {
            if (value.Parts == null)
                return;
            foreach (var (part, alias) in local.Parts)
            {
                if (value.Parts.TryGetValue(part, out var partValue) && partValue != null)
                    c.Emit(Write(alias, partValue));
            }
            return;
        }
        if (local.Alias == null && local.Holder && local.Parts == null)
        {
            local.Read = value.Expr ?? new LoomLiteral { Kind = LoomLiteralKind.Null };
            local.Type = value.Type.Kind == PackageScriptTypeKind.Null ? PackageScriptType.Unknown : value.Type;
            return;
        }
        if (local.Alias == null)
            throw Fail(line, "this name cannot be written");
        // a handle set to null takes the type's default, which for a handle is none
        c.Emit(Write(local.Alias, value.Expr ?? DefaultLiteral(local.Type) ?? new LoomLiteral { Kind = LoomLiteralKind.Null }));
    }

    // a statement's tally: real when it lowered to nodes, placeholder when its own work is a placeholder, mixed when
    // it runs but reads something that is
    private void Counted(PackageScriptStatement s, Context c, Action lower)
    {
        _report.Statements++;
        int before = _report.CallsPlaceholder;
        _topPlaceholder = false;
        lower();
        if (_topPlaceholder)
            _report.StatementsPlaceholder++;
        else if (_report.CallsPlaceholder > before)
            _report.StatementsMixed++;
        else
            _report.StatementsReal++;
        _topPlaceholder = false;
    }

    private void Return(Val? value, Context c)
    {
        var function = c.Function;
        var back = new LoomReturnStatement();
        if (function == null)
        {
            c.Emit(back);
            return;
        }
        foreach (var (port, type) in function.Results)
        {
            var outLocal = c.Outs.FirstOrDefault(o => o.Port == port);
            if (outLocal.Local != null)
            {
                back.Arguments.Add(new LoomArgument { Name = port, Value = new LoomNameExpression { Name = outLocal.Local } });
                continue;
            }
            var expression = value?.Expr ?? DefaultLiteral(type);
            if (expression != null)
                back.Arguments.Add(new LoomArgument { Name = port, Value = expression });
        }
        c.Emit(back);
    }

    private string BreakFlag(string hint)
    {
        var alias = Symbol(hint + "_break");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "bool", Name = alias });
        return alias;
    }

    private string ContinueFlag(Breakable loop)
    {
        var alias = Symbol("loop_continue");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "bool", Name = alias });
        // cleared as each turn starts
        loop.Body!.Statements.Insert(0, Write(alias, Lit(false)));
        return alias;
    }

    private string Hint(Context c) => c.Function?.Name ?? "init";

    // ---------------------------------------------------------------- loops

    private void ForLoop(PackageScriptStatement s, Context c)
    {
        _report.Statements++;
        _report.StatementsReal++;
        c.Push();
        var body = s.Body[0];
        bool breaks = PackageScriptWalk.Breaks(body);
        if (!breaks && Countable(s, out var variable, out var start, out var limit, out bool inclusive))
        {
            var startValue = Convert(Expression(start, c, PackageScriptType.Int), PackageScriptType.Int, c, s.Line);
            var limitValue = Convert(Expression(limit, c, PackageScriptType.Int), PackageScriptType.Int, c, s.Line);
            LoomExpression count = limitValue.Expr!;
            bool zeroStart = start.Kind == PackageScriptExpressionKind.Literal && start.Text == "0";
            if (!zeroStart)
                count = Node("Subtract", "int,int", ("a", count), ("b", startValue.Expr));
            if (inclusive)
                count = Node("Add", "int,int", ("a", count), ("b", Lit(1)));
            var alias = Symbol(Hint(c) + "_for_" + variable);
            var loop = new LoomNodeStatement { Keyword = "repeat", Call = KeywordCall("repeat", ("count", count)), Alias = alias, Main = new LoomBlock() };
            c.Emit(loop);
            LoomExpression index = Port(new LoomNameExpression { Name = alias }, "index");
            if (!zeroStart)
                index = Node("Add", "int,int", ("a", index), ("b", startValue.Expr));
            var breakable = new Breakable { IsLoop = true, Body = loop.Main };
            c.Breakables.Add(breakable);
            Inside(c, loop.Main, () =>
            {
                c.Push();
                c.Parameter(variable, index, PackageScriptType.Int);
                Branch(body, c, atTurnEnd: true);
                c.Pop();
            });
            c.Breakables.RemoveAt(c.Breakables.Count - 1);
            c.Pop();
            return;
        }

        foreach (var init in s.Initializers)
            Statement(init, c, atTurnEnd: false);
        var flag = breaks ? BreakFlag(Hint(c)) : null;
        if (flag != null)
            c.Emit(Write(flag, Lit(false)));
        var breakableLoop = new Breakable { IsLoop = true, BreakFlag = flag };
        Loop(s.Expression, flag, breakableLoop, c, s.Line, () =>
        {
            Branch(body, c, atTurnEnd: s.Increments.Count == 0);
            if (s.Increments.Count == 0)
                return;
            if (flag != null)
            {
                var guarded = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Node("Not", "bool", ("value", new LoomNameExpression { Name = flag })))), Main = new LoomBlock() };
                c.Emit(guarded);
                Inside(c, guarded.Main, () => Increments(s, c));
            }
            else
            {
                Increments(s, c);
            }
        });
        c.Pop();
    }

    private void Increments(PackageScriptStatement s, Context c)
    {
        foreach (var increment in s.Increments)
            ExpressionStatement(increment, c);
    }

    // for (int i = a; i < b; i++) with b not changed by the body and i only read: a For node, no While or flags
    private static bool Countable(PackageScriptStatement s, out string variable, out PackageScriptExpression start, out PackageScriptExpression limit, out bool inclusive)
    {
        variable = string.Empty;
        start = limit = null!;
        inclusive = false;
        if (s.Initializers.Count != 1 || s.Initializers[0] is not { Kind: PackageScriptStatementKind.Local } init || init.Declarations.Count != 1)
            return false;
        if (init.Type!.Name is not ("int" or "var") || init.Declarations[0].Value == null)
            return false;
        variable = init.Declarations[0].Name;
        start = init.Declarations[0].Value!;
        if (s.Expression is not { Kind: PackageScriptExpressionKind.Binary } condition || condition.Left?.Kind != PackageScriptExpressionKind.Name
            || condition.Left.Text != variable || condition.Text is not ("<" or "<="))
            return false;
        inclusive = condition.Text == "<=";
        limit = condition.Right!;
        if (s.Increments.Count != 1)
            return false;
        var step = s.Increments[0];
        bool plusOne = (step.Kind is PackageScriptExpressionKind.Postfix || (step.Kind == PackageScriptExpressionKind.Unary && step.Text == "++"))
            && step.Text == "++" && step.Left?.Kind == PackageScriptExpressionKind.Name && step.Left.Text == variable;
        plusOne |= step.Kind == PackageScriptExpressionKind.Assign && step.Text == "+=" && step.Left?.Kind == PackageScriptExpressionKind.Name
            && step.Left.Text == variable && step.Right is { Kind: PackageScriptExpressionKind.Literal, Text: "1" };
        if (!plusOne)
            return false;
        var written = new HashSet<string>(StringComparer.Ordinal);
        PackageScriptWalk.Assigned(s.Body[0], written);
        if (written.Contains(variable))
            return false;
        // the limit is read once as the loop starts, so nothing in the body may move it
        foreach (var name in written)
        {
            if (PackageScriptWalk.Mentions(limit, name))
                return false;
        }
        if (PackageScriptWalk.Mentions(start, variable))
            return false;
        return !HasCall(limit);
    }

    private static bool HasCall(PackageScriptExpression e)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(e);
        while (stack.Count > 0)
        {
            var at = stack.Pop();
            if (at.Kind is PackageScriptExpressionKind.Invoke or PackageScriptExpressionKind.Assign or PackageScriptExpressionKind.Postfix)
                return true;
            foreach (var child in PackageScriptWalk.Children(at))
                stack.Push(child);
        }
        return false;
    }

    // a While that also stops on flag. a condition that has to run flow is worked out at the top of each turn instead
    private void Loop(PackageScriptExpression? condition, string? flag, Breakable breakable, Context c, int line, Action body)
    {
        bool flowing = condition != null && NeedsFlow(condition, c);
        if (flowing && flag == null)
        {
            flag = BreakFlag(Hint(c));
            breakable.BreakFlag = flag;
            c.Emit(Write(flag, Lit(false)));
        }
        LoomExpression test;
        if (condition == null || flowing)
            test = flag != null ? Node("Not", "bool", ("value", new LoomNameExpression { Name = flag })) : Lit(true);
        else
        {
            var value = Condition(condition, c);
            test = flag != null ? Node("And", "bool,bool", ("a", Node("Not", "bool", ("value", new LoomNameExpression { Name = flag }))), ("b", value)) : value;
        }
        var loop = new LoomNodeStatement { Keyword = "while", Call = KeywordCall("while", ("condition", test)), Main = new LoomBlock() };
        c.Emit(loop);
        breakable.Body = loop.Main;
        c.Breakables.Add(breakable);
        Inside(c, loop.Main, () =>
        {
            c.Push();
            if (flowing)
            {
                var value = Condition(condition!, c);
                var check = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", value)), Main = new LoomBlock(), Else = new LoomBlock() };
                c.Emit(check);
                Inside(c, check.Else, () => c.Emit(Write(flag!, Lit(true))));
                Inside(c, check.Main, body);
            }
            else
            {
                body();
            }
            c.Pop();
        });
        c.Breakables.RemoveAt(c.Breakables.Count - 1);
        TurnGuard(loop, c);
    }

    private void WhileLoop(PackageScriptStatement s, Context c)
    {
        _report.Statements++;
        _report.StatementsReal++;
        var body = s.Body[0];
        var flag = PackageScriptWalk.Breaks(body) ? BreakFlag(Hint(c)) : null;
        if (flag != null)
            c.Emit(Write(flag, Lit(false)));
        Loop(s.Expression, flag, new Breakable { IsLoop = true, BreakFlag = flag }, c, s.Line, () => Branch(body, c, atTurnEnd: true));
    }

    // body first then the test, as a While on a flag the test clears
    private void DoLoop(PackageScriptStatement s, Context c)
    {
        _report.Statements++;
        _report.StatementsReal++;
        var body = s.Body[0];
        var flag = BreakFlag(Hint(c));
        c.Emit(Write(flag, Lit(false)));
        var breakable = new Breakable { IsLoop = true, BreakFlag = flag };
        Loop(null, flag, breakable, c, s.Line, () =>
        {
            Branch(body, c, atTurnEnd: false);
            // a continue still goes on to the test, only a break skips it
            var guard = Node("Not", "bool", ("value", new LoomNameExpression { Name = flag }));
            var test = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", guard)), Main = new LoomBlock() };
            c.Emit(test);
            Inside(c, test.Main, () =>
            {
                var value = Condition(s.Expression!, c);
                var stop = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Node("Not", "bool", ("value", value)))), Main = new LoomBlock() };
                c.Emit(stop);
                Inside(c, stop.Main, () => c.Emit(Write(flag, Lit(true))));
            });
        });
    }

    private void ForeachLoop(PackageScriptStatement s, Context c)
    {
        _report.Statements++;
        _report.StatementsReal++;
        var body = s.Body[0];
        var source = Expression(s.Expression!, c, null);
        var name = s.Name!;
        var alias = Symbol(Hint(c) + "_each_" + name);
        if (source.Type.Kind == PackageScriptTypeKind.Api && source.Type.Loom == "slot" && source.Type.Name.EndsWith("Transform", StringComparison.Ordinal))
        {
            // a transform walks its children
            var children = new LoomNodeStatement { Call = Node("ForEachChild", "slot,bool,bool", ("slot", source.Expr)), Alias = alias };
            children.Exits.Add(new LoomExitBlock { Exit = "body", Block = new LoomBlock() });
            c.Emit(children);
            EachBody(children.Exits[0].Block, name, Port(new LoomNameExpression { Name = alias }, "child"), source.Type, body, c);
            return;
        }
        if (source.Type.Kind != PackageScriptTypeKind.Array || source.Type.Element!.Loom == null)
        {
            _report.Calls++;
            _report.Placeholder(PackageScriptReason.Language, "foreach over " + (source.Type.Kind == PackageScriptTypeKind.Unknown ? "a type with no Loom form" : source.Type.Name));
            Placeholder("Foreach", new List<(string, LoomExpression?)> { ("list", source.Expr) }, c);
            return;
        }
        var element = source.Type.Element;
        if (!PackageScriptWalk.Breaks(body))
        {
            var each = new LoomNodeStatement { Keyword = "foreach", Call = KeywordCall("foreach", ("list", source.Expr)), Alias = alias, Main = new LoomBlock() };
            each.Call.Signature = element.Loom;
            c.Emit(each);
            EachBody(each.Main, name, Port(new LoomNameExpression { Name = alias }, "item"), element, body, c);
            return;
        }
        // a break needs a loop it can stop, so walk the list by index
        var list = c.Declare("each_list", source.Type, s.Line);
        c.Emit(Write(list.Alias!, source.Expr!));
        var index = c.Declare("each_index", PackageScriptType.Int, s.Line);
        c.Emit(Write(index.Alias!, Lit(0)));
        var flag = BreakFlag(Hint(c));
        c.Emit(Write(flag, Lit(false)));
        var count = Node("ListCount", element.Loom!, ("list", new LoomNameExpression { Name = list.Alias! }));
        var test = Node("And", "bool,bool", ("a", Node("Not", "bool", ("value", new LoomNameExpression { Name = flag }))),
            ("b", Node("LessThan", "int,int", ("a", new LoomNameExpression { Name = index.Alias! }), ("b", count))));
        var loop = new LoomNodeStatement { Keyword = "while", Call = KeywordCall("while", ("condition", test)), Main = new LoomBlock() };
        c.Emit(loop);
        var breakable = new Breakable { IsLoop = true, BreakFlag = flag, Body = loop.Main };
        c.Breakables.Add(breakable);
        Inside(c, loop.Main, () =>
        {
            c.Push();
            var item = Node("ListGetAt", element.Loom!, ("list", new LoomNameExpression { Name = list.Alias! }), ("index", new LoomNameExpression { Name = index.Alias! }));
            var local = c.Declare(name, element, s.Line);
            c.Emit(Write(local.Alias!, item));
            c.Emit(new LoomAssignStatement { Name = index.Alias!, Kind = LoomAssignKind.Increment });
            Branch(body, c, atTurnEnd: true);
            c.Pop();
        });
        c.Breakables.RemoveAt(c.Breakables.Count - 1);
    }

    private void EachBody(LoomBlock block, string name, LoomExpression item, PackageScriptType type, PackageScriptStatement body, Context c)
    {
        var breakable = new Breakable { IsLoop = true, Body = block };
        c.Breakables.Add(breakable);
        Inside(c, block, () =>
        {
            c.Push();
            c.Parameter(name, item, type);
            Branch(body, c, atTurnEnd: true);
            c.Pop();
        });
        c.Breakables.RemoveAt(c.Breakables.Count - 1);
    }

    // ---------------------------------------------------------------- switch

    private void Switch(PackageScriptStatement s, Context c, bool atTurnEnd)
    {
        _report.Statements++;
        _report.StatementsReal++;
        var subject = Expression(s.Expression!, c, null);
        LoomExpression read = subject.Expr!;
        if (read is not (LoomNameExpression or LoomLiteral or LoomMemberExpression))
        {
            var held = c.Declare("switch", subject.Type, s.Line);
            c.Emit(Write(held.Alias!, read));
            read = new LoomNameExpression { Name = held.Alias! };
        }
        bool innerBreaks = s.Sections.Any(section => section.Statements.Take(System.Math.Max(0, section.Statements.Count - 1)).Any(PackageScriptWalk.Breaks)
            || (section.Statements.Count > 0 && section.Statements[^1].Kind != PackageScriptStatementKind.Break && PackageScriptWalk.Breaks(section.Statements[^1])));
        var flag = innerBreaks ? BreakFlag(Hint(c) + "_switch") : null;
        if (flag != null)
            c.Emit(Write(flag, Lit(false)));
        var breakable = new Breakable { IsLoop = false, BreakFlag = flag };
        var ordered = s.Sections.Where(x => !x.Labels.Contains(null)).Concat(s.Sections.Where(x => x.Labels.Contains(null))).ToList();
        var block = c.Block;
        c.Breakables.Add(breakable);
        foreach (var section in ordered)
        {
            var statements = section.Statements.ToList();
            if (statements.Count > 0 && statements[^1].Kind == PackageScriptStatementKind.Break)
                statements.RemoveAt(statements.Count - 1);
            if (section.Labels.Contains(null))
            {
                Inside(c, block, () =>
                {
                    c.Push();
                    Statements(statements, c, atTurnEnd);
                    c.Pop();
                });
                break;
            }
            LoomExpression? match = null;
            foreach (var label in section.Labels)
            {
                var value = Expression(label!, c, subject.Type);
                var equal = Compare("==", new Val(read, subject.Type), value, c, s.Line).Expr!;
                match = match == null ? equal : Node("Or", "bool,bool", ("a", match), ("b", equal));
            }
            var branch = new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", match!)), Main = new LoomBlock(), Else = new LoomBlock() };
            block.Statements.Add(branch);
            Inside(c, branch.Main, () =>
            {
                c.Push();
                Statements(statements, c, atTurnEnd);
                c.Pop();
            });
            block = branch.Else;
        }
        c.Breakables.RemoveAt(c.Breakables.Count - 1);
    }

    // ---------------------------------------------------------------- what does not convert

    // a construct outside the subset, as a placeholder card so the method around it still converts
    private void Unsupported(string what, string why, Context c)
    {
        _report.Placeholder(PackageScriptReason.Language, what);
        _topPlaceholder = true;
        Placeholder("Language " + what, new List<(string, LoomExpression?)>(), c);
        _report.Notes.Add(what + ": " + why);
    }
}
