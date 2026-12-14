// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Shaders;

// the binder fills expression types and resolved targets - xlinka
internal sealed class HlslTypeRef
{
    public string Name = "";
    public List<string> Args = new();
    public int Line;

    public override string ToString() => Args.Count == 0 ? Name : Name + "<" + string.Join(",", Args) + ">";
}

internal sealed class HlslField
{
    public HlslTypeRef TypeRef = new();
    public string Name = "";
    public List<HlslExpr?> Dims = new();
    public string? Semantic;
    public bool Flat;
    public HlslType Type = HlslType.Unknown;
    public string EmitName = "";
}

internal sealed class HlslStruct
{
    public string Name = "";
    public string EmitName = "";
    public readonly List<HlslField> Fields = new();

    public HlslField? Field(string name)
    {
        foreach (var f in Fields)
            if (f.Name == name)
                return f;
        return null;
    }
}

internal enum ParamMode
{
    In,
    Out,
    InOut,
}

internal sealed class HlslParam
{
    public ParamMode Mode;
    public HlslTypeRef TypeRef = new();
    public string Name = "";
    public List<HlslExpr?> Dims = new();
    public string? Semantic;
    public HlslExpr? Default;
    public bool Uniform;
    public HlslType Type = HlslType.Unknown;
    public HlslSymbol? Symbol;
}

internal sealed class HlslFunction
{
    public HlslTypeRef ReturnRef = new();
    public HlslType ReturnType = HlslType.Unknown;
    public string Name = "";
    public string EmitName = "";
    public readonly List<HlslParam> Params = new();
    public string? Semantic;
    public HlslBlock? Body;
    public int Line;
    public bool Bound;
    public bool Binding;
    // the frame value goes in as an extra parameter when the body reads built-in values or discards
    public bool NeedsFrame;
    public readonly HashSet<HlslFunction> Calls = new();
    public readonly HashSet<string> Builtins = new();
}

internal sealed class HlslGlobal
{
    public HlslTypeRef TypeRef = new();
    public string Name = "";
    public List<HlslExpr?> Dims = new();
    public HlslExpr? Init;
    public bool Static;
    public bool Const;
    public bool Groupshared;
    public string? Semantic;
    public int Line;
    public HlslType Type = HlslType.Unknown;
    public HlslSymbol? Symbol;
}

internal enum SymbolKind
{
    Local,
    Param,
    Global,
    Builtin,
}

internal sealed class HlslSymbol
{
    public SymbolKind Kind;
    public string Name = "";
    public string EmitName = "";
    public HlslType Type = HlslType.Unknown;
    public HlslGlobal? Global;
    public HlslParam? Param;
    public bool Written;
    public bool Const;
    public HlslExpr? ConstInit;
}

internal abstract class HlslExpr
{
    public int Line;
    public HlslType Type = HlslType.Unknown;
}

internal sealed class LiteralExpr : HlslExpr
{
    public string Text = "";
    public HlslScalar Scalar;
}

internal sealed class NameExpr : HlslExpr
{
    public string Name = "";
    public HlslSymbol? Symbol;
}

internal sealed class MemberExpr : HlslExpr
{
    public HlslExpr Target = null!;
    public string Member = "";
    public HlslField? Field;
    public bool Swizzle;
}

internal sealed class IndexExpr : HlslExpr
{
    public HlslExpr Target = null!;
    public HlslExpr Index = null!;
}

internal enum CallKind
{
    Unresolved,
    User,
    Intrinsic,
    Constructor,
    Method,
}

internal sealed class CallExpr : HlslExpr
{
    public string Name = "";
    public HlslExpr? Object;
    public readonly List<HlslExpr> Args = new();
    public CallKind Kind;
    public HlslFunction? Function;
    public HlslType? Constructed;
    public HlslIntrinsic? Intrinsic;
}

internal sealed class CastExpr : HlslExpr
{
    public HlslTypeRef TypeRef = new();
    public List<HlslExpr?> Dims = new();
    public HlslExpr Operand = null!;
}

internal sealed class UnaryExpr : HlslExpr
{
    public string Op = "";
    public bool Postfix;
    public HlslExpr Operand = null!;
}

internal sealed class BinaryExpr : HlslExpr
{
    public string Op = "";
    public HlslExpr Left = null!;
    public HlslExpr Right = null!;
    // the type both sides are brought to before the operator
    public HlslType Operand = HlslType.Unknown;
}

internal sealed class AssignExpr : HlslExpr
{
    public string Op = "=";
    public HlslExpr Target = null!;
    public HlslExpr Value = null!;
}

internal sealed class TernaryExpr : HlslExpr
{
    public HlslExpr Condition = null!;
    public HlslExpr Then = null!;
    public HlslExpr Else = null!;
}

internal sealed class InitListExpr : HlslExpr
{
    public readonly List<HlslExpr> Items = new();
}

internal sealed class CommaExpr : HlslExpr
{
    public readonly List<HlslExpr> Items = new();
}

internal abstract class HlslStmt
{
    public int Line;
}

internal sealed class HlslBlock : HlslStmt
{
    public readonly List<HlslStmt> Statements = new();
}

internal sealed class HlslDeclarator
{
    public string Name = "";
    public List<HlslExpr?> Dims = new();
    public HlslExpr? Init;
    public HlslSymbol? Symbol;
}

internal sealed class DeclStmt : HlslStmt
{
    public HlslTypeRef TypeRef = new();
    public bool Const;
    public bool Static;
    public readonly List<HlslDeclarator> Declarators = new();
}

internal sealed class ExprStmt : HlslStmt
{
    public HlslExpr Expr = null!;
}

internal sealed class IfStmt : HlslStmt
{
    public HlslExpr Condition = null!;
    public HlslStmt Then = null!;
    public HlslStmt? Else;
}

internal sealed class ForStmt : HlslStmt
{
    public HlslStmt? Init;
    public HlslExpr? Condition;
    public readonly List<HlslExpr> Increments = new();
    public HlslStmt Body = null!;
}

internal sealed class WhileStmt : HlslStmt
{
    public HlslExpr Condition = null!;
    public HlslStmt Body = null!;
    public bool DoWhile;
}

internal sealed class ReturnStmt : HlslStmt
{
    public HlslExpr? Value;
}

internal sealed class JumpStmt : HlslStmt
{
    public string Word = "";
}

internal sealed class SwitchCase
{
    public readonly List<HlslExpr?> Labels = new();
    public readonly List<HlslStmt> Body = new();
}

internal sealed class SwitchStmt : HlslStmt
{
    public HlslExpr Value = null!;
    public readonly List<SwitchCase> Cases = new();
}

internal sealed class HlslProgram
{
    public readonly List<HlslStruct> Structs = new();
    public readonly List<HlslFunction> Functions = new();
    public readonly List<HlslGlobal> Globals = new();
    public readonly Dictionary<string, HlslTypeRef> Typedefs = new();
}
