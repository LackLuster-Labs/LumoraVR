// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// every place that makes a node, in the order the text makes them: a node before what it reads, blocks after
// the layout lines follow this order, so the printer and the reader both walk it here and nowhere else -xlinka
public static class LoomSites
{
    public static List<LoomSite> Of(LoomUnit unit)
    {
        var sites = new List<LoomSite>();
        foreach (var item in unit.Items)
            Item(item, sites);
        return sites;
    }

    private static void Item(LoomItem item, List<LoomSite> sites)
    {
        switch (item)
        {
            case LoomDeclarationItem declaration:
                sites.Add(new LoomSite(declaration, null, false));
                break;
            case LoomLetItem let:
                Expression(let.Value, null, sites);
                break;
            case LoomEventItem on:
                sites.Add(new LoomSite(on.Call, null, false));
                Arguments(on.Call, null, sites);
                Block(on.Body, null, sites);
                break;
            case LoomFunctionItem function:
                sites.Add(new LoomSite(function, function, false));
                Block(function.Body, function, sites);
                break;
            case LoomChainItem chain:
                Block(chain.Body, null, sites);
                break;
            case LoomRawItem raw:
                sites.Add(new LoomSite(raw, null, false));
                foreach (var argument in raw.Arguments)
                {
                    if (argument.Value != null)
                        Expression(argument.Value, null, sites);
                }
                break;
            case LoomTopItem top:
                Expression(top.Value, null, sites);
                break;
        }
    }

    private static void Block(LoomBlock block, LoomFunctionItem? function, List<LoomSite> sites)
    {
        LoomSyntaxException.Room(block.Span);
        foreach (var statement in block.Statements)
            Statement(statement, function, sites);
    }

    private static void Statement(LoomStatement statement, LoomFunctionItem? function, List<LoomSite> sites)
    {
        switch (statement)
        {
            case LoomNodeStatement { Keyword: null } node:
                sites.Add(new LoomSite(node.Call!, function, true));
                Arguments(node.Call!, function, sites);
                foreach (var exit in node.Exits)
                    Block(exit.Block, function, sites);
                break;
            case LoomNodeStatement node:
                sites.Add(new LoomSite(node, function, true));
                if (node.Call != null)
                    Arguments(node.Call, function, sites);
                if (node.Main != null)
                    Block(node.Main, function, sites);
                if (node.Else != null)
                    Block(node.Else, function, sites);
                foreach (var step in node.Steps)
                    Block(step, function, sites);
                break;
            case LoomAssignStatement assign:
                sites.Add(new LoomSite(assign, function, true));
                if (assign.Value != null)
                    Expression(assign.Value, function, sites);
                break;
            case LoomReturnStatement back:
                sites.Add(new LoomSite(back, function, true));
                foreach (var argument in back.Arguments)
                {
                    if (argument.Value != null)
                        Expression(argument.Value, function, sites);
                }
                break;
        }
    }

    private static void Arguments(LoomCall call, LoomFunctionItem? function, List<LoomSite> sites)
    {
        foreach (var argument in call.Arguments)
        {
            if (argument.Value != null)
                Expression(argument.Value, function, sites);
        }
    }

    private static void Expression(LoomExpression expression, LoomFunctionItem? function, List<LoomSite> sites)
    {
        LoomSyntaxException.Room(expression.Span);
        switch (expression)
        {
            case LoomCall call:
                sites.Add(new LoomSite(call, function, false));
                Arguments(call, function, sites);
                break;
            case LoomMemberExpression member:
                Expression(member.Target, function, sites);
                break;
            case LoomOperator op:
                sites.Add(new LoomSite(op, function, false));
                foreach (var operand in op.Operands)
                    Expression(operand, function, sites);
                break;
        }
    }
}
