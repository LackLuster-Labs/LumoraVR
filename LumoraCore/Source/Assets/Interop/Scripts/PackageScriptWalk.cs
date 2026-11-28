// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// use explicit traversal stacks because untrusted scripts can nest deeply - xlinka
public static class PackageScriptWalk
{
    public static void Assigned(PackageScriptStatement statement, HashSet<string> into)
    {
        foreach (var expression in Expressions(statement))
            Assigned(expression, into);
    }

    public static void Assigned(PackageScriptExpression root, HashSet<string> into)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            switch (e.Kind)
            {
                case PackageScriptExpressionKind.Assign:
                    Target(e.Left, into);
                    break;
                case PackageScriptExpressionKind.Unary when e.Text is "++" or "--":
                case PackageScriptExpressionKind.Postfix:
                    Target(e.Left, into);
                    break;
                case PackageScriptExpressionKind.Invoke:
                    foreach (var argument in e.Arguments)
                    {
                        if (argument.Modifier is "out" or "ref")
                            Target(argument.Value, into);
                    }
                    break;
            }
            foreach (var child in Children(e))
                stack.Push(child);
        }
    }

    // the fields a body gives a new object to, x = new T() and this.x = new T(), the ones a set up done once may
    // test for null afterwards -xlinka
    public static void MadeByNew(PackageScriptStatement statement, HashSet<string> into)
    {
        foreach (var expression in Expressions(statement))
            MadeByNew(expression, into);
    }

    public static void MadeByNew(PackageScriptExpression root, HashSet<string> into)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            if (e.Kind == PackageScriptExpressionKind.Assign && e.Text == "=" && e.Right?.Kind == PackageScriptExpressionKind.New)
            {
                var target = e.Left;
                if (target?.Kind == PackageScriptExpressionKind.Name
                    || target?.Kind == PackageScriptExpressionKind.Member && target.Target?.Kind == PackageScriptExpressionKind.This)
                    into.Add(target.Text);
            }
            foreach (var child in Children(e))
                stack.Push(child);
        }
    }

    // the variable a write lands in: x, this.x, and the x under x.y = and x[i] = since those write x's contents
    private static void Target(PackageScriptExpression? e, HashSet<string> into)
    {
        while (e != null)
        {
            switch (e.Kind)
            {
                case PackageScriptExpressionKind.Name:
                case PackageScriptExpressionKind.Declaration:
                    into.Add(e.Text);
                    return;
                case PackageScriptExpressionKind.Member when e.Target?.Kind == PackageScriptExpressionKind.This:
                    into.Add(e.Text);
                    return;
                case PackageScriptExpressionKind.Member:
                    // v.x = 1 changes the struct v, transform.position = p changes no variable
                    if (e.Target?.Kind is PackageScriptExpressionKind.Name or PackageScriptExpressionKind.Index && e.Text is "x" or "y" or "z" or "w" or "r" or "g" or "b" or "a")
                        e = e.Target;
                    else
                        return;
                    break;
                default:
                    return;
            }
        }
    }

    public static IEnumerable<PackageScriptExpression> Children(PackageScriptExpression e)
    {
        if (e.Target != null)
            yield return e.Target;
        if (e.Left != null)
            yield return e.Left;
        if (e.Right != null)
            yield return e.Right;
        foreach (var argument in e.Arguments)
            yield return argument.Value;
        foreach (var item in e.Items)
            yield return item;
        foreach (var part in e.Parts)
        {
            if (part.Value != null)
                yield return part.Value;
        }
    }

    // every expression a statement holds, nested statements included
    public static IEnumerable<PackageScriptExpression> Expressions(PackageScriptStatement root)
    {
        var stack = new Stack<PackageScriptStatement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var s = stack.Pop();
            if (s.Expression != null)
                yield return s.Expression;
            foreach (var (_, value) in s.Declarations)
            {
                if (value != null)
                    yield return value;
            }
            foreach (var increment in s.Increments)
                yield return increment;
            foreach (var child in Statements(s))
                stack.Push(child);
        }
    }

    public static IEnumerable<PackageScriptStatement> Statements(PackageScriptStatement s)
    {
        foreach (var child in s.Initializers)
            yield return child;
        foreach (var child in s.Body)
            yield return child;
        if (s.Then != null)
            yield return s.Then;
        if (s.Else != null)
            yield return s.Else;
        foreach (var section in s.Sections)
        {
            foreach (var child in section.Statements)
                yield return child;
        }
    }

    // a break in this statement that leaves the loop or switch around it, not one inside a nested loop or switch
    public static bool Breaks(PackageScriptStatement root) => Finds(root, PackageScriptStatementKind.Break, stopAtSwitch: true);

    // a continue that goes to the loop around it, through any switch between
    public static bool Continues(PackageScriptStatement root) => Finds(root, PackageScriptStatementKind.Continue, stopAtSwitch: false);

    public static bool Breaks(IEnumerable<PackageScriptStatement> list)
    {
        foreach (var s in list)
        {
            if (Breaks(s))
                return true;
        }
        return false;
    }

    public static bool Continues(IEnumerable<PackageScriptStatement> list)
    {
        foreach (var s in list)
        {
            if (Continues(s))
                return true;
        }
        return false;
    }

    private static bool Finds(PackageScriptStatement root, PackageScriptStatementKind kind, bool stopAtSwitch)
    {
        var stack = new Stack<PackageScriptStatement>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var s = stack.Pop();
            if (s.Kind == kind)
                return true;
            if (s.Kind is PackageScriptStatementKind.While or PackageScriptStatementKind.Do or PackageScriptStatementKind.For or PackageScriptStatementKind.Foreach)
                continue;
            if (stopAtSwitch && s.Kind == PackageScriptStatementKind.Switch)
                continue;
            foreach (var child in Statements(s))
                stack.Push(child);
        }
        return false;
    }

    // the statement never falls through to the one after it: it breaks, continues or returns on every path
    public static bool AlwaysLeaves(PackageScriptStatement s)
    {
        switch (s.Kind)
        {
            case PackageScriptStatementKind.Break:
            case PackageScriptStatementKind.Continue:
            case PackageScriptStatementKind.Return:
            case PackageScriptStatementKind.Throw:
                return true;
            case PackageScriptStatementKind.Block:
                foreach (var child in s.Body)
                {
                    if (AlwaysLeaves(child))
                        return true;
                }
                return false;
            case PackageScriptStatementKind.If:
                return s.Then != null && s.Else != null && AlwaysLeaves(s.Then) && AlwaysLeaves(s.Else);
        }
        return false;
    }

    public static bool Mentions(PackageScriptExpression root, string name)
    {
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            if (e.Kind == PackageScriptExpressionKind.Name && e.Text == name)
                return true;
            foreach (var child in Children(e))
                stack.Push(child);
        }
        return false;
    }
}
