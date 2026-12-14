// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// a + b + c is one Add with three inputs, (a + b) + c is two. the node's "sig" is its operands' types, so an
// operand whose type the text cant tell means writing the node out as a call
public sealed class LoomOperator : LoomExpression
{
    public string Op { get; set; } = string.Empty;
    public List<LoomExpression> Operands { get; } = new();

    // written in parentheses, which keeps a + b from folding into the operator around it
    public bool Parenthesized { get; set; }

    public bool IsUnary => Operands.Count == 1;

    public static string? ClassOf(string op, bool unary) => op switch
    {
        "||" => "Or",
        "&&" => "And",
        "==" => "IsEqual",
        "!=" => "NotEqual",
        "<" => "LessThan",
        ">" => "GreaterThan",
        "<=" => "LessOrEqual",
        ">=" => "GreaterOrEqual",
        "+" => "Add",
        "-" => unary ? "Negate" : "Subtract",
        "*" => "Multiply",
        "/" => "Divide",
        "%" => "Remainder",
        "!" => "Not",
        _ => null,
    };

    public static string? OpOf(string type) => type switch
    {
        "Or" => "||",
        "And" => "&&",
        "IsEqual" => "==",
        "NotEqual" => "!=",
        "LessThan" => "<",
        "GreaterThan" => ">",
        "LessOrEqual" => "<=",
        "GreaterOrEqual" => ">=",
        "Add" => "+",
        "Subtract" => "-",
        "Multiply" => "*",
        "Divide" => "/",
        "Remainder" => "%",
        "Not" => "!",
        "Negate" => "-",
        _ => null,
    };

    public static bool IsUnaryClass(string type) => type is "Not" or "Negate";

    // binding strength, higher binds tighter. unary sits above all of these
    public static int Precedence(string op) => op switch
    {
        "||" => 1,
        "&&" => 2,
        "==" or "!=" => 3,
        "<" or ">" or "<=" or ">=" => 4,
        "+" or "-" => 5,
        "*" or "/" or "%" => 6,
        _ => 0,
    };

    public const int UnaryPrecedence = 7;
}
