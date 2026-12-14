// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;
using Lumora.Script;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

// missing behaviour events or variables continue flow
// faults end the event and must not restart the current loop turn - xlinka
public sealed partial class PackageScriptLowerer
{
    // a turn that stops short, an action failing with nothing on its failed exit, leaves the While to read the same
    // test again with nothing moved on, for ever. the program it came from stops there, so the loop stops: a flag the
    // turn clears as it starts and sets again as it reaches its end -xlinka
    private void TurnGuard(LoomNodeStatement loop, Context c)
    {
        if (loop.Main == null || !StopsShort(loop.Main) || loop.Call?.Arguments.FirstOrDefault() is not { Value: { } test } condition)
            return;
        int at = c.Block.Statements.IndexOf(loop);
        if (at < 0)
            return;
        var turn = Symbol(Hint(c) + "_turn");
        _declarations.Add(new LoomDeclarationItem { Kind = LoomDeclarationKind.Local, Type = "bool", Name = turn });
        condition.Value = Node("And", "bool,bool", ("a", new LoomNameExpression { Name = turn }), ("b", test));
        loop.Main.Statements.Insert(0, Write(turn, Lit(false)));
        loop.Main.Statements.Add(Write(turn, Lit(true)));
        c.Block.Statements.Insert(at, Write(turn, Lit(true)));
    }

    // a step in this turn that can fail and end the chain before the turn's end. a loop inside has turns of its own
    private bool StopsShort(LoomBlock block)
    {
        foreach (var statement in block.Statements)
        {
            if (statement is not LoomNodeStatement node)
                continue;
            switch (node.Keyword)
            {
                case null:
                    if (node.Exits.Count > 0)
                        return true;
                    // a by-name call carries on past a behaviour with no answer but a call on nothing stops the event,
                    // see CarryOn, so it ends a turn short too. a list a placeholder never tidied held a null and the
                    // While went round on it until the call ran out of time, ten seconds frozen each time -xlinka
                    if (node.Call is { } call && (call.Name == ScriptRun || !_functionNames.Contains(call.Name)
                        && KindOf(call.Name) is NodeKind.Action or NodeKind.Await or null))
                        return true;
                    break;
                case "if":
                    if (StopsShort(node.Main!) || (node.Else != null && StopsShort(node.Else)))
                        return true;
                    break;
            }
        }
        return false;
    }

    // connect failed by-name calls to the next statement so absent events or fields do not end flow - xlinka
    private void CarryOn()
    {
        var found = new List<(LoomNodeStatement Call, LoomBlock Block, int Index)>();
        // a chain in a function that gives values back has to reach a Return, so only events and functions that give
        // nothing back can stop where a call on nothing faults
        var canEnd = new HashSet<LoomNodeStatement>();
        foreach (var item in _functionItems.OfType<LoomFunctionItem>())
        {
            int before = found.Count;
            CarryOn(item.Body, null, found);
            if (item.Results.Count == 0)
                for (int i = before; i < found.Count; i++)
                    canEnd.Add(found[i].Call);
        }
        foreach (var item in _events.OfType<LoomEventItem>())
        {
            int before = found.Count;
            CarryOn(item.Body, null, found);
            for (int i = before; i < found.Count; i++)
                canEnd.Add(found[i].Call);
        }
        var targets = new Dictionary<(LoomBlock, int), string>();
        var joins = new List<(LoomBlock Block, int Index, LoomStatement Join)>();
        foreach (var (call, block, index) in found)
        {
            var follow = block.Statements[index];
            if (follow is LoomReturnStatement { Arguments.Count: 0 })
                continue;
            if (!targets.TryGetValue((block, index), out var target))
            {
                if (follow is LoomNodeStatement { Keyword: not "pulse" } named)
                {
                    named.Alias ??= Symbol("after");
                    target = named.Alias;
                }
                else if (follow is LoomAssignStatement { Kind: LoomAssignKind.Write, Value: { } value } write && VariableType(write.Name) is { } type)
                {
                    // a write can't carry a name, the same write spelt as its node can
                    target = Symbol("after");
                    var node = Node("WriteValue", type, ("var", new LoomPointer { Name = write.Name }), ("value", value));
                    node.Signature = type;
                    block.Statements[index] = new LoomNodeStatement { Call = node, Alias = target };
                }
                else
                {
                    target = Symbol("after");
                    joins.Add((block, index, new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", Lit(true))), Alias = target, Main = new LoomBlock() }));
                }
                targets[(block, index)] = target;
            }
            var away = new LoomBlock();
            var onward = new LoomGotoStatement { Target = new LoomTarget { Name = target } };
            // only a behaviour that is there and has no answer is shrugged off. a call on nothing is a fault in the
            // program it came from and stops the event, so a pool that could not find its system never goes on to
            // trim every object as if the system held none -xlinka
            if (canEnd.Contains(call) && call.Call?.Arguments.FirstOrDefault(a => a.Name == Lumora.Script.NodeRegistry.ScriptRunTargetPort)?.Value is { } other)
            {
                var there = new LoomBlock();
                there.Statements.Add(onward);
                var exists = Node("Not", "bool", ("value", Port(Node("IsNull", "slot", ("value", other)), "null")));
                away.Statements.Add(new LoomNodeStatement { Keyword = "if", Call = KeywordCall("if", ("condition", exists)), Main = there });
            }
            else
            {
                away.Statements.Add(onward);
            }
            call.Exits.Add(new LoomExitBlock { Exit = Lumora.Script.ActionNode.FailedExit, Block = away });
        }
        foreach (var (block, index, join) in joins.OrderByDescending(j => j.Index))
            block.Statements.Insert(index, join);
    }

    private string? VariableType(string name)
    {
        foreach (var item in _declarations)
        {
            if (item is LoomDeclarationItem { Kind: LoomDeclarationKind.Stored or LoomDeclarationKind.Local } declaration && (declaration.Alias ?? declaration.Name) == name)
                return declaration.Type;
        }
        return null;
    }

    private static void CarryOn(LoomBlock block, (LoomBlock Block, int Index)? after, List<(LoomNodeStatement, LoomBlock, int)> found)
    {
        for (int i = 0; i < block.Statements.Count; i++)
        {
            var follow = i + 1 < block.Statements.Count ? (block, i + 1) : after;
            if (block.Statements[i] is not LoomNodeStatement node)
                continue;
            switch (node.Keyword)
            {
                case null:
                    if (node.Call?.Name == ScriptRun && node.Exits.Count == 0 && follow is { } next)
                        found.Add((node, next.Block, next.Index));
                    foreach (var exit in node.Exits)
                        CarryOn(exit.Block, null, found);
                    break;
                case "if":
                    CarryOn(node.Main!, follow, found);
                    if (node.Else != null)
                        CarryOn(node.Else, follow, found);
                    break;
                case "sequence":
                case "waiting":
                    foreach (var step in node.Steps)
                        CarryOn(step, null, found);
                    break;
                default:
                    if (node.Main != null)
                        CarryOn(node.Main, null, found);
                    break;
            }
        }
    }
}
