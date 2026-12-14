// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// scan cross-script accesses before conversion so getter and setter functions exist regardless of conversion order - xlinka
public sealed class PackageScriptReach
{
    public HashSet<string> Read { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Written { get; } = new(StringComparer.Ordinal);

    // texts and nameof names anywhere in the program, plus the saved texts of every behaviour the package places
    public HashSet<string> EventNames { get; } = new(StringComparer.Ordinal);

    // fields whose text names the variable a by-name read or write reaches. the texts behaviours were saved with in
    // them are names other scripts' fields are reached by
    public HashSet<string> NameFieldsRead { get; } = new(StringComparer.Ordinal);
    public HashSet<string> NameFieldsWritten { get; } = new(StringComparer.Ordinal);

    internal static PackageScriptReach Of(PackageScriptProgram program)
    {
        var reach = new PackageScriptReach();
        var types = new Stack<PackageScriptTypeDeclaration>();
        foreach (var file in program.Files)
        {
            foreach (var type in file.Types)
                types.Push(type);
        }
        while (types.Count > 0)
        {
            var type = types.Pop();
            foreach (var nested in type.Nested)
                types.Push(nested);
            foreach (var member in type.Members)
            {
                if (member.Initializer != null)
                    reach.Scan(member.Initializer);
                foreach (var expression in new[] { member.ExpressionBody, member.GetterExpression, member.SetterExpression })
                {
                    if (expression != null)
                        reach.Scan(expression);
                }
                foreach (var body in new[] { member.Body, member.Getter, member.Setter })
                {
                    if (body == null)
                        continue;
                    foreach (var expression in PackageScriptWalk.Expressions(body))
                        reach.Scan(expression);
                }
            }
        }
        return reach;
    }

    private void Scan(PackageScriptExpression root)
    {
        var called = new HashSet<PackageScriptExpression>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<PackageScriptExpression>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var e = stack.Pop();
            switch (e.Kind)
            {
                case PackageScriptExpressionKind.Literal when e.LiteralKind == PackageScriptTokenKind.String:
                    EventNames.Add(e.Text);
                    break;
                case PackageScriptExpressionKind.NameOf when e.Left != null:
                    EventNames.Add(Last(e.Left));
                    break;
                case PackageScriptExpressionKind.Invoke when e.Target != null:
                    called.Add(e.Target);
                    if (e.Target.Kind == PackageScriptExpressionKind.Member && e.Arguments.Count >= 1 && Named(e.Arguments[0].Value) is { } variable)
                    {
                        if (e.Target.Text == "GetProgramVariable")
                            Read.Add(variable);
                        else if (e.Target.Text == "SetProgramVariable")
                            Written.Add(variable);
                    }
                    else if (e.Target.Kind == PackageScriptExpressionKind.Member && e.Arguments.Count >= 1 && e.Arguments[0].Value.Kind == PackageScriptExpressionKind.Name)
                    {
                        if (e.Target.Text == "GetProgramVariable")
                            NameFieldsRead.Add(e.Arguments[0].Value.Text);
                        else if (e.Target.Text == "SetProgramVariable")
                            NameFieldsWritten.Add(e.Arguments[0].Value.Text);
                    }
                    break;
                case PackageScriptExpressionKind.Member when !called.Contains(e) && e.Target?.Kind is not (PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base):
                    Read.Add(e.Text);
                    break;
                case PackageScriptExpressionKind.Assign:
                case PackageScriptExpressionKind.Postfix:
                case PackageScriptExpressionKind.Unary when e.Text is "++" or "--":
                    if (e.Left is { Kind: PackageScriptExpressionKind.Member } written && written.Target?.Kind is not (PackageScriptExpressionKind.This or PackageScriptExpressionKind.Base))
                        Written.Add(written.Text);
                    break;
            }
            foreach (var child in PackageScriptWalk.Children(e))
                stack.Push(child);
        }
    }

    private static string? Named(PackageScriptExpression e) => e.Kind switch
    {
        PackageScriptExpressionKind.Literal when e.LiteralKind == PackageScriptTokenKind.String => e.Text,
        PackageScriptExpressionKind.NameOf when e.Left != null => Last(e.Left),
        _ => null,
    };

    private static string Last(PackageScriptExpression e) => e.Kind switch
    {
        PackageScriptExpressionKind.Invoke when e.Target != null => Last(e.Target),
        _ => e.Text,
    };
}
