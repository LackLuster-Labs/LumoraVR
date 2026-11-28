// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// Kind determines active fields and Target also holds a ternary condition - xlinka
public sealed class PackageScriptExpression
{
    public PackageScriptExpressionKind Kind { get; set; }
    public int Line { get; set; }
    public string Text { get; set; } = string.Empty;
    public PackageScriptTokenKind LiteralKind { get; set; }
    public PackageScriptTypeName? Type { get; set; }
    public PackageScriptExpression? Target { get; set; }
    public PackageScriptExpression? Left { get; set; }
    public PackageScriptExpression? Right { get; set; }
    public List<PackageScriptTypeName> TypeArguments { get; } = new();
    public List<PackageScriptArgument> Arguments { get; } = new();
    public List<PackageScriptExpression> Items { get; } = new();
    public List<PackageScriptInterpolation> Parts { get; } = new();

    public override string ToString() => Kind switch
    {
        PackageScriptExpressionKind.Name => Text,
        PackageScriptExpressionKind.Literal => Text,
        PackageScriptExpressionKind.Member => Target + "." + Text,
        PackageScriptExpressionKind.Invoke => Target + "(...)",
        PackageScriptExpressionKind.Binary => "(" + Left + " " + Text + " " + Right + ")",
        _ => Kind.ToString(),
    };
}
