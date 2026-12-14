// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Assets.Interop.Scripts;

public static class PackageScriptNames
{
    public static void Collect(LoomItem item, HashSet<string> into)
    {
        switch (item)
        {
            case LoomDeclarationItem declaration:
                Collect(declaration.Initial, into);
                break;
            case LoomLetItem let:
                Collect(let.Value, into);
                break;
            case LoomFunctionItem function:
                Collect(function.Body, into);
                break;
            case LoomEventItem on:
                Collect(on.Call, into);
                Collect(on.Body, into);
                break;
            case LoomRawItem raw:
                foreach (var argument in raw.Arguments)
                    Collect(argument.Value, into);
                break;
            case LoomTopItem top:
                Collect(top.Value, into);
                break;
        }
    }

    public static void Collect(LoomBlock? block, HashSet<string> into)
    {
        if (block == null)
            return;
        var stack = new Stack<LoomBlock>();
        stack.Push(block);
        while (stack.Count > 0)
        {
            foreach (var statement in stack.Pop().Statements)
            {
                switch (statement)
                {
                    case LoomNodeStatement node:
                        Collect(node.Call, into);
                        if (node.Main != null)
                            stack.Push(node.Main);
                        if (node.Else != null)
                            stack.Push(node.Else);
                        foreach (var step in node.Steps)
                            stack.Push(step);
                        foreach (var exit in node.Exits)
                            stack.Push(exit.Block);
                        break;
                    case LoomAssignStatement assign:
                        into.Add(assign.Name);
                        Collect(assign.Value, into);
                        break;
                    case LoomReturnStatement back:
                        foreach (var argument in back.Arguments)
                            Collect(argument.Value, into);
                        break;
                    case LoomGotoStatement jump:
                        into.Add(jump.Target.Name);
                        break;
                }
            }
        }
    }

    public static void Collect(LoomExpression? root, HashSet<string> into)
    {
        if (root == null)
            return;
        var stack = new Stack<LoomExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            switch (stack.Pop())
            {
                case LoomNameExpression name:
                    into.Add(name.Name);
                    break;
                case LoomPointer pointer:
                    into.Add(pointer.Name);
                    break;
                case LoomMemberExpression member:
                    stack.Push(member.Target);
                    break;
                case LoomCall call:
                    into.Add(call.Name);
                    foreach (var argument in call.Arguments)
                    {
                        if (argument.Value != null)
                            stack.Push(argument.Value);
                    }
                    break;
                case LoomOperator op:
                    foreach (var operand in op.Operands)
                        stack.Push(operand);
                    break;
            }
        }
    }
}
