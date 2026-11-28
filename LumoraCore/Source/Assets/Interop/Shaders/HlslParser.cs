// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Shaders;

internal sealed class HlslParser
{
    private static readonly Regex NumericType = new(
        @"^(float|half|fixed|double|int|uint|bool|dword|min16float|min10float|min16int|min12int|min16uint|real)([1-4](x[1-4])?)?$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> OtherTypes = new(StringComparer.Ordinal)
    {
        "void", "vector", "matrix", "sampler", "sampler1D", "sampler2D", "sampler3D", "samplerCUBE", "sampler2D_float", "sampler2D_half",
        "samplerCUBE_float", "samplerCUBE_half", "sampler3D_float", "sampler3D_half", "sampler2DShadow", "sampler_state", "SamplerState",
        "SamplerComparisonState", "Texture1D", "Texture2D", "Texture3D", "TextureCube", "Texture2DArray", "TextureCubeArray", "Texture2DMS",
        "RWTexture1D", "RWTexture2D", "RWTexture3D", "RWTexture2DArray", "Buffer", "RWBuffer", "StructuredBuffer", "RWStructuredBuffer",
        "ByteAddressBuffer", "RWByteAddressBuffer", "AppendStructuredBuffer", "ConsumeStructuredBuffer", "texture", "Texture",
        "sampler2DArray", "UNITY_DECLARE_TEX2D", "string",
    };

    private static readonly HashSet<string> Modifiers = new(StringComparer.Ordinal)
    {
        "const", "static", "uniform", "inline", "precise", "nointerpolation", "linear", "centroid", "noperspective", "sample", "extern",
        "volatile", "groupshared", "row_major", "column_major", "shared", "snorm", "unorm", "in", "out", "inout", "point", "line",
        "triangle", "lineadj", "triangleadj", "globallycoherent", "export", "lowp", "mediump", "highp",
    };

    private readonly List<HlslToken> _t;
    private int _p;
    private readonly HlslProgram _program = new();
    private readonly HashSet<string> _structNames = new(StringComparer.Ordinal);

    private HlslParser(List<HlslToken> tokens)
    {
        _t = tokens;
    }

    public static HlslProgram Parse(List<HlslToken> tokens)
    {
        var parser = new HlslParser(tokens);
        parser.ParseTop();
        return parser._program;
    }

    private HlslToken? Peek(int ahead = 0) => _p + ahead < _t.Count ? _t[_p + ahead] : null;

    private int Line => Peek()?.Line ?? (_t.Count > 0 ? _t[^1].Line : 0);

    private bool At(string punct, int ahead = 0) => Peek(ahead)?.Is(punct) == true;

    private bool AtWord(string word, int ahead = 0) => Peek(ahead)?.IsWord(word) == true;

    private bool Accept(string punct)
    {
        if (!At(punct))
            return false;
        _p++;
        return true;
    }

    private bool AcceptWord(string word)
    {
        if (!AtWord(word))
            return false;
        _p++;
        return true;
    }

    private HlslToken Next()
    {
        if (_p >= _t.Count)
            throw Fail("the program ends early");
        return _t[_p++];
    }

    private void Expect(string punct)
    {
        if (!Accept(punct))
            throw Fail($"expected '{punct}' near '{Peek()?.Text ?? "end"}'");
    }

    private string Identifier()
    {
        var t = Next();
        if (t.Kind != HlslTokenKind.Identifier)
            throw Fail($"expected a name near '{t.Text}'");
        return t.Text;
    }

    private ShaderConversionException Fail(string what)
    {
        int from = System.Math.Max(0, _p - 6);
        var near = string.Join(" ", _t.GetRange(from, System.Math.Min(_t.Count, _p + 3) - from).ConvertAll(t => t.Text));
        return new($"the program does not read ({what}, line {Line}: {near})");
    }

    private bool IsTypeName(HlslToken? t)
    {
        if (t == null || t.Kind != HlslTokenKind.Identifier)
            return false;
        var s = t.Text;
        return NumericType.IsMatch(s) || OtherTypes.Contains(s) || _structNames.Contains(s) || _program.Typedefs.ContainsKey(s);
    }

    private void SkipAttributes()
    {
        while (At("[") && Peek(1)?.Kind == HlslTokenKind.Identifier)
        {
            int depth = 0;
            do
            {
                if (At("[")) depth++;
                else if (At("]")) depth--;
                _p++;
            } while (depth > 0 && _p < _t.Count);
        }
    }

    private void ParseTop()
    {
        while (_p < _t.Count)
        {
            if (Accept(";"))
                continue;
            SkipAttributes();
            if (_p >= _t.Count)
                break;
            if (AtWord("struct") && Peek(1)?.Kind == HlslTokenKind.Identifier && At("{", 2))
            {
                ParseStruct();
                continue;
            }
            if (AcceptWord("typedef"))
            {
                while (Peek() is { } m && Modifiers.Contains(m.Text) && m.Kind == HlslTokenKind.Identifier)
                    _p++;
                var type = ParseTypeRef();
                var name = Identifier();
                _program.Typedefs[name] = type;
                Accept(";");
                continue;
            }
            if (AtWord("cbuffer") || AtWord("tbuffer"))
            {
                _p++;
                if (Peek()?.Kind == HlslTokenKind.Identifier)
                    _p++;
                SkipSemantic();
                Expect("{");
                while (!At("}"))
                {
                    if (Accept(";"))
                        continue;
                    ParseGlobalOrFunction();
                }
                Expect("}");
                Accept(";");
                continue;
            }
            ParseGlobalOrFunction();
        }
    }

    private void ParseStruct()
    {
        int line = Line;
        _p++;
        var s = new HlslStruct { Name = Identifier() };
        _structNames.Add(s.Name);
        Expect("{");
        while (!Accept("}"))
        {
            if (Accept(";"))
                continue;
            bool flat = false;
            while (Peek() is { Kind: HlslTokenKind.Identifier } m && Modifiers.Contains(m.Text))
            {
                if (m.Text == "nointerpolation")
                    flat = true;
                _p++;
            }
            var type = ParseTypeRef();
            do
            {
                var f = new HlslField { TypeRef = type, Name = Identifier(), Flat = flat };
                f.Dims = ParseDims();
                f.Semantic = ParseSemantic();
                s.Fields.Add(f);
            } while (Accept(","));
            Expect(";");
        }
        _program.Structs.Add(s);
        Accept(";");
    }

    private List<HlslExpr?> ParseDims()
    {
        var dims = new List<HlslExpr?>();
        while (Accept("["))
        {
            if (Accept("]"))
            {
                dims.Add(null);
                continue;
            }
            dims.Add(ParseExpr());
            Expect("]");
        }
        return dims;
    }

    // ": TEXCOORD0", also register() and packoffset() which mean nothing here
    private string? ParseSemantic()
    {
        string? semantic = null;
        while (At(":") && !At(":", 1))
        {
            _p++;
            var word = Identifier();
            if ((word == "register" || word == "packoffset") && At("("))
            {
                SkipParens();
                continue;
            }
            semantic = word;
        }
        return semantic;
    }

    private void SkipSemantic() => ParseSemantic();

    private void SkipParens()
    {
        int depth = 0;
        do
        {
            if (At("(")) depth++;
            else if (At(")")) depth--;
            _p++;
        } while (depth > 0 && _p < _t.Count);
    }

    private HlslTypeRef ParseTypeRef()
    {
        AcceptWord("struct");
        var t = Next();
        if (t.Kind != HlslTokenKind.Identifier)
            throw Fail($"expected a type near '{t.Text}'");
        var type = new HlslTypeRef { Name = t.Text, Line = t.Line };
        if (At("<") && (t.Text is "vector" or "matrix" || t.Text.StartsWith("Texture", StringComparison.Ordinal)
            || t.Text.Contains("Buffer", StringComparison.Ordinal) || t.Text.StartsWith("RWTexture", StringComparison.Ordinal)))
        {
            _p++;
            var arg = new List<string>();
            int depth = 1;
            while (_p < _t.Count)
            {
                var a = Next();
                if (a.Is("<"))
                    depth++;
                else if (a.Is(">") || a.Is(">>"))
                {
                    depth -= a.Text.Length;
                    if (depth <= 0)
                        break;
                }
                else if (a.Is(",") && depth == 1)
                {
                    type.Args.Add(string.Concat(arg));
                    arg.Clear();
                    continue;
                }
                arg.Add(a.Text);
            }
            if (arg.Count > 0)
                type.Args.Add(string.Concat(arg));
        }
        return type;
    }

    private void ParseGlobalOrFunction()
    {
        int line = Line;
        bool isStatic = false, isConst = false, groupshared = false;
        while (Peek() is { Kind: HlslTokenKind.Identifier } m && Modifiers.Contains(m.Text) && !IsTypeName(m))
        {
            if (m.Text == "static") isStatic = true;
            if (m.Text == "const") isConst = true;
            if (m.Text == "groupshared") groupshared = true;
            _p++;
        }
        if (AtWord("struct") && Peek(1)?.Kind == HlslTokenKind.Identifier && At("{", 2))
        {
            ParseStruct();
            return;
        }
        var type = ParseTypeRef();
        while (Peek() is { Kind: HlslTokenKind.Identifier } m2 && Modifiers.Contains(m2.Text))
        {
            if (m2.Text == "const") isConst = true;
            _p++;
        }
        var name = Identifier();
        if (At("("))
        {
            ParseFunction(type, name, line);
            return;
        }
        while (true)
        {
            var g = new HlslGlobal { TypeRef = type, Name = name, Static = isStatic, Const = isConst, Groupshared = groupshared, Line = line };
            g.Dims = ParseDims();
            g.Semantic = ParseSemantic();
            // sampler_state { ... } blocks and annotations carry nothing we use
            if (At("<"))
                SkipAnnotation();
            if (Accept("="))
            {
                if (At("{") && type.Name is "sampler_state" or "SamplerState")
                    SkipBraces();
                else
                    g.Init = At("{") ? ParseInitList() : ParseAssign();
            }
            else if (At("{") && type.Name is "sampler_state" or "SamplerState")
                SkipBraces();
            _program.Globals.Add(g);
            if (!Accept(","))
                break;
            name = Identifier();
        }
        Expect(";");
    }

    private void SkipAnnotation()
    {
        int depth = 0;
        do
        {
            if (At("<")) depth++;
            else if (At(">")) depth--;
            _p++;
        } while (depth > 0 && _p < _t.Count);
    }

    private void SkipBraces()
    {
        int depth = 0;
        do
        {
            if (At("{")) depth++;
            else if (At("}")) depth--;
            _p++;
        } while (depth > 0 && _p < _t.Count);
    }

    private void ParseFunction(HlslTypeRef returnType, string name, int line)
    {
        var f = new HlslFunction { ReturnRef = returnType, Name = name, Line = line };
        Expect("(");
        if (AtWord("void") && At(")", 1))
            _p++;
        while (!Accept(")"))
        {
            var p = new HlslParam();
            while (Peek() is { Kind: HlslTokenKind.Identifier } m && Modifiers.Contains(m.Text) && !IsTypeName(m))
            {
                switch (m.Text)
                {
                    case "out": p.Mode = ParamMode.Out; break;
                    case "inout": p.Mode = ParamMode.InOut; break;
                    case "uniform": p.Uniform = true; break;
                }
                _p++;
            }
            p.TypeRef = ParseTypeRef();
            while (Peek() is { Kind: HlslTokenKind.Identifier } m3 && Modifiers.Contains(m3.Text))
                _p++;
            p.Name = Peek()?.Kind == HlslTokenKind.Identifier ? Identifier() : "_unnamed" + f.Params.Count;
            p.Dims = ParseDims();
            p.Semantic = ParseSemantic();
            if (Accept("="))
                p.Default = ParseAssign();
            f.Params.Add(p);
            if (!Accept(","))
            {
                Expect(")");
                break;
            }
        }
        f.Semantic = ParseSemantic();
        if (Accept(";"))
            return;
        f.Body = ParseBlock();
        // a later definition replaces a prototype of the same shape
        _program.Functions.Add(f);
    }

    private HlslBlock ParseBlock()
    {
        var block = new HlslBlock { Line = Line };
        Expect("{");
        while (!Accept("}"))
        {
            if (_p >= _t.Count)
                throw Fail("a block never closes");
            block.Statements.Add(ParseStatement());
        }
        return block;
    }

    private HlslStmt ParseStatement()
    {
        SkipAttributes();
        int line = Line;
        if (At("{"))
            return ParseBlock();
        if (Accept(";"))
            return new HlslBlock { Line = line };
        if (AcceptWord("if"))
        {
            Expect("(");
            var cond = ParseExpr();
            Expect(")");
            var s = new IfStmt { Line = line, Condition = cond, Then = ParseStatement() };
            if (AcceptWord("else"))
                s.Else = ParseStatement();
            return s;
        }
        if (AcceptWord("for"))
        {
            Expect("(");
            var s = new ForStmt { Line = line };
            if (!Accept(";"))
            {
                s.Init = IsDeclarationStart() ? ParseDeclaration() : new ExprStmt { Line = Line, Expr = ParseExpr() };
                Expect(";");
            }
            if (!At(";"))
                s.Condition = ParseExpr();
            Expect(";");
            while (!At(")"))
            {
                s.Increments.Add(ParseAssign());
                if (!Accept(","))
                    break;
            }
            Expect(")");
            s.Body = ParseStatement();
            return s;
        }
        if (AcceptWord("while"))
        {
            Expect("(");
            var cond = ParseExpr();
            Expect(")");
            return new WhileStmt { Line = line, Condition = cond, Body = ParseStatement() };
        }
        if (AcceptWord("do"))
        {
            var body = ParseStatement();
            if (!AcceptWord("while"))
                throw Fail("a do loop has no while");
            Expect("(");
            var cond = ParseExpr();
            Expect(")");
            Accept(";");
            return new WhileStmt { Line = line, Condition = cond, Body = body, DoWhile = true };
        }
        if (AcceptWord("return"))
        {
            var r = new ReturnStmt { Line = line };
            if (!At(";"))
                r.Value = ParseExpr();
            Expect(";");
            return r;
        }
        if (AtWord("break") || AtWord("continue") || AtWord("discard"))
        {
            var word = Next().Text;
            Expect(";");
            return new JumpStmt { Line = line, Word = word };
        }
        if (AcceptWord("switch"))
        {
            Expect("(");
            var s = new SwitchStmt { Line = line, Value = ParseExpr() };
            Expect(")");
            Expect("{");
            SwitchCase? current = null;
            while (!Accept("}"))
            {
                if (AcceptWord("case"))
                {
                    if (current == null || current.Body.Count > 0)
                        s.Cases.Add(current = new SwitchCase());
                    current.Labels.Add(ParseTernary());
                    Expect(":");
                    continue;
                }
                if (AcceptWord("default"))
                {
                    if (current == null || current.Body.Count > 0)
                        s.Cases.Add(current = new SwitchCase());
                    current.Labels.Add(null);
                    Expect(":");
                    continue;
                }
                if (current == null)
                    s.Cases.Add(current = new SwitchCase());
                current.Body.Add(ParseStatement());
            }
            return s;
        }
        if (IsDeclarationStart())
        {
            var d = ParseDeclaration();
            Expect(";");
            return d;
        }
        var e = ParseExpr();
        Expect(";");
        return new ExprStmt { Line = line, Expr = e };
    }

    private bool IsDeclarationStart()
    {
        var t = Peek();
        if (t == null || t.Kind != HlslTokenKind.Identifier)
            return false;
        if (Modifiers.Contains(t.Text) && !IsTypeName(t))
            return true;
        if (t.Text == "struct")
            return true;
        if (!IsTypeName(t))
            return false;
        var n = Peek(1);
        if (n == null)
            return false;
        if (n.Kind == HlslTokenKind.Identifier)
            return true;
        if (n.Is("<"))
            return true;
        return false;
    }

    private DeclStmt ParseDeclaration()
    {
        var d = new DeclStmt { Line = Line };
        while (Peek() is { Kind: HlslTokenKind.Identifier } m && Modifiers.Contains(m.Text) && !IsTypeName(m))
        {
            if (m.Text == "const") d.Const = true;
            if (m.Text == "static") d.Static = true;
            _p++;
        }
        d.TypeRef = ParseTypeRef();
        do
        {
            var decl = new HlslDeclarator { Name = Identifier() };
            decl.Dims = ParseDims();
            ParseSemantic();
            if (Accept("="))
                decl.Init = At("{") ? ParseInitList() : ParseAssign();
            d.Declarators.Add(decl);
        } while (Accept(","));
        return d;
    }

    private InitListExpr ParseInitList()
    {
        var list = new InitListExpr { Line = Line };
        Expect("{");
        while (!Accept("}"))
        {
            list.Items.Add(At("{") ? ParseInitList() : ParseAssign());
            if (!Accept(","))
            {
                Expect("}");
                break;
            }
        }
        return list;
    }

    public HlslExpr ParseExpr()
    {
        var first = ParseAssign();
        if (!At(","))
            return first;
        var comma = new CommaExpr { Line = first.Line };
        comma.Items.Add(first);
        while (Accept(","))
            comma.Items.Add(ParseAssign());
        return comma;
    }

    private static readonly HashSet<string> AssignOps = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=",
    };

    private HlslExpr ParseAssign()
    {
        var left = ParseTernary();
        if (Peek() is { Kind: HlslTokenKind.Punct } op && AssignOps.Contains(op.Text))
        {
            _p++;
            var value = ParseAssign();
            return new AssignExpr { Line = left.Line, Op = op.Text, Target = left, Value = value };
        }
        return left;
    }

    private HlslExpr ParseTernary()
    {
        var c = ParseBinary(0);
        if (!Accept("?"))
            return c;
        var a = ParseAssign();
        Expect(":");
        var b = ParseAssign();
        return new TernaryExpr { Line = c.Line, Condition = c, Then = a, Else = b };
    }

    private static readonly string[][] Levels =
    {
        new[] { "||" }, new[] { "&&" }, new[] { "|" }, new[] { "^" }, new[] { "&" }, new[] { "==", "!=" },
        new[] { "<", ">", "<=", ">=" }, new[] { "<<", ">>" }, new[] { "+", "-" }, new[] { "*", "/", "%" },
    };

    private HlslExpr ParseBinary(int level)
    {
        if (level >= Levels.Length)
            return ParseUnary();
        var left = ParseBinary(level + 1);
        while (Peek() is { Kind: HlslTokenKind.Punct } op && Array.IndexOf(Levels[level], op.Text) >= 0)
        {
            _p++;
            var right = ParseBinary(level + 1);
            left = new BinaryExpr { Line = left.Line, Op = op.Text, Left = left, Right = right };
        }
        return left;
    }

    private HlslExpr ParseUnary()
    {
        int line = Line;
        if (Peek() is { Kind: HlslTokenKind.Punct } op && op.Text is "-" or "+" or "!" or "~" or "++" or "--")
        {
            _p++;
            return new UnaryExpr { Line = line, Op = op.Text, Operand = ParseUnary() };
        }
        if (At("(") && IsTypeName(Peek(1)))
        {
            int save = _p;
            _p++;
            var type = ParseTypeRef();
            var dims = ParseDims();
            if (Accept(")") && !At(")") && !At(";") && !At(","))
                return new CastExpr { Line = line, TypeRef = type, Dims = dims, Operand = ParseUnary() };
            _p = save;
        }
        return ParsePostfix(ParsePrimary());
    }

    private HlslExpr ParsePostfix(HlslExpr e)
    {
        while (true)
        {
            int line = Line;
            if (Accept("."))
            {
                var member = Identifier();
                if (At("("))
                {
                    var call = new CallExpr { Line = line, Name = member, Object = e };
                    ParseArgs(call.Args);
                    e = call;
                }
                else
                    e = new MemberExpr { Line = line, Target = e, Member = member };
                continue;
            }
            if (Accept("["))
            {
                var index = ParseExpr();
                Expect("]");
                e = new IndexExpr { Line = line, Target = e, Index = index };
                continue;
            }
            if (At("++") || At("--"))
            {
                var op = Next().Text;
                e = new UnaryExpr { Line = line, Op = op, Postfix = true, Operand = e };
                continue;
            }
            return e;
        }
    }

    private void ParseArgs(List<HlslExpr> args)
    {
        Expect("(");
        if (Accept(")"))
            return;
        while (true)
        {
            args.Add(ParseAssign());
            if (Accept(")"))
                return;
            Expect(",");
        }
    }

    private HlslExpr ParsePrimary()
    {
        int line = Line;
        var t = Next();
        if (t.Kind == HlslTokenKind.Number)
            return Literal(t);
        if (t.Is("("))
        {
            var inner = ParseExpr();
            Expect(")");
            return inner;
        }
        if (t.Is("{"))
        {
            _p--;
            return ParseInitList();
        }
        if (t.Kind == HlslTokenKind.Identifier)
        {
            if (t.Text is "true" or "false")
                return new LiteralExpr { Line = line, Text = t.Text, Scalar = HlslScalar.Bool };
            if (IsTypeName(t) && At("<"))
            {
                _p--;
                var type = ParseTypeRef();
                var ctor = new CallExpr { Line = line, Name = type.Name + "<" + string.Join(",", type.Args) + ">" };
                ParseArgs(ctor.Args);
                return ctor;
            }
            if (At("("))
            {
                var call = new CallExpr { Line = line, Name = t.Text };
                ParseArgs(call.Args);
                return call;
            }
            return new NameExpr { Line = line, Name = t.Text };
        }
        throw Fail($"unexpected '{t.Text}'");
    }

    private static LiteralExpr Literal(HlslToken t)
    {
        var text = t.Text;
        if (text.Contains('#'))
            return new LiteralExpr { Line = t.Line, Text = "1.0e30", Scalar = HlslScalar.Float };
        bool hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var trimmed = hex ? text.TrimEnd('u', 'U', 'l', 'L') : text.TrimEnd('f', 'F', 'h', 'H', 'u', 'U', 'l', 'L');
        HlslScalar scalar;
        if (!hex && (trimmed.Contains('.') || trimmed.Contains('e') || trimmed.Contains('E') || text.EndsWith("f", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith("h", StringComparison.OrdinalIgnoreCase)))
            scalar = HlslScalar.Float;
        else if (text.EndsWith("u", StringComparison.OrdinalIgnoreCase))
            scalar = HlslScalar.UInt;
        else
            scalar = HlslScalar.Int;
        return new LiteralExpr { Line = t.Line, Text = trimmed, Scalar = scalar };
    }
}
