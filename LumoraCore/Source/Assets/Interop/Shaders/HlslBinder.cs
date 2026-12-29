// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Shaders;

// resolve overloads and conversions before writing because Godot shader conversions must be explicit - xlinka
internal sealed class HlslBinder
{
    private static readonly Regex NumericType = new(
        @"^(float|half|fixed|double|int|uint|bool|dword|min16float|min10float|min16int|min12int|min16uint|real)([1-4])?(?:x([1-4]))?$",
        RegexOptions.Compiled);

    public readonly HlslProgram Program;
    private readonly Dictionary<string, HlslStruct> _structs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<HlslFunction>> _functions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HlslSymbol> _globals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HlslSymbol> _builtins = new(StringComparer.Ordinal);
    private readonly List<Dictionary<string, HlslSymbol>> _scopes = new();
    private readonly HashSet<HlslStruct> _resolvedStructs = new();
    private HlslFunction? _current;

    public readonly SortedSet<string> Notes = new(StringComparer.Ordinal);
    public readonly HashSet<HlslSymbol> UsedGlobals = new();
    public readonly HashSet<HlslStruct> UsedStructs = new();
    public readonly List<HlslFunction> Bound = new();
    public readonly HashSet<HlslFunction> Kills = new();
    public readonly HashSet<HlslFunction> Derivatives = new();
    public readonly HashSet<string> FrameMembers = new(StringComparer.Ordinal);

    public HlslBinder(HlslProgram program)
    {
        Program = program;
        foreach (var s in program.Structs)
        {
            s.EmitName = s.Name;
            _structs[s.Name] = s;
        }
        foreach (var f in program.Functions)
        {
            if (!_functions.TryGetValue(f.Name, out var list))
                _functions[f.Name] = list = new List<HlslFunction>();
            list.Add(f);
        }
        foreach (var g in program.Globals)
        {
            // a redeclaration keeps the first, include files love declaring things twice
            if (_globals.ContainsKey(g.Name))
                continue;
            var sym = new HlslSymbol { Kind = SymbolKind.Global, Name = g.Name, EmitName = g.Name, Global = g, Const = g.Static && g.Const };
            g.Symbol = sym;
            _globals[g.Name] = sym;
        }
    }

    public IReadOnlyList<HlslFunction> Overloads(string name) => _functions.TryGetValue(name, out var l) ? l : Array.Empty<HlslFunction>();

    public HlslSymbol? GlobalNamed(string name) => _globals.TryGetValue(name, out var s) ? s : null;

    // TYPES

    public HlslType Resolve(HlslTypeRef r, List<HlslExpr?>? dims = null, HlslExpr? init = null)
    {
        var type = ResolveBase(r, 0);
        if (dims != null)
        {
            for (int i = dims.Count - 1; i >= 0; i--)
            {
                int length;
                if (dims[i] == null)
                    length = init is InitListExpr list ? list.Items.Count : throw new ShaderConversionException("an array has no size");
                else if (ConstInt(dims[i]!) is { } n)
                    length = (int)n;
                else
                    throw new ShaderConversionException("an array's size is not a constant");
                if (length <= 0 || length > 4096)
                    throw new ShaderConversionException("an array is sized past what we can hold");
                type = HlslType.ArrayOf(type, length);
            }
        }
        return type;
    }

    private HlslType ResolveBase(HlslTypeRef r, int depth)
    {
        if (depth > 16)
            throw new ShaderConversionException("type names loop on each other");
        var name = r.Name;
        if (Program.Typedefs.TryGetValue(name, out var alias))
            return ResolveBase(alias, depth + 1);
        var m = NumericType.Match(name);
        if (m.Success)
        {
            var scalar = Scalar(m.Groups[1].Value);
            if (!m.Groups[2].Success)
                return HlslType.OfScalar(scalar);
            int a = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (!m.Groups[3].Success)
                return HlslType.Vector(scalar, a);
            int b = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (a == 1 && b == 1)
                return HlslType.OfScalar(scalar);
            if (a == 1 || b == 1)
                return HlslType.Vector(scalar, System.Math.Max(a, b));
            return HlslType.Matrix(a, b);
        }
        switch (name)
        {
            case "void":
                return HlslType.Void;
            case "vector":
                {
                    var s = r.Args.Count > 0 ? Scalar(r.Args[0]) : HlslScalar.Float;
                    int n = r.Args.Count > 1 && int.TryParse(r.Args[1], out var nn) ? nn : 4;
                    return HlslType.Vector(s, n);
                }
            case "matrix":
                {
                    int rows = r.Args.Count > 1 && int.TryParse(r.Args[1], out var rr) ? rr : 4;
                    int cols = r.Args.Count > 2 && int.TryParse(r.Args[2], out var cc) ? cc : 4;
                    return HlslType.Matrix(rows, cols);
                }
            case "sampler":
            case "sampler2D":
            case "sampler2D_float":
            case "sampler2D_half":
            case "sampler2DShadow":
            case "Texture2D":
            case "texture":
            case "Texture":
            case "Texture2DMS":
                return HlslType.Sampler(SamplerShape.Tex2D);
            case "sampler1D":
            case "Texture1D":
                return HlslType.Sampler(SamplerShape.Tex1D);
            case "sampler3D":
            case "sampler3D_float":
            case "sampler3D_half":
            case "Texture3D":
                return HlslType.Sampler(SamplerShape.Tex3D);
            case "samplerCUBE":
            case "samplerCUBE_float":
            case "samplerCUBE_half":
            case "TextureCube":
                return HlslType.Sampler(SamplerShape.Cube);
            case "Texture2DArray":
            case "sampler2DArray":
                return HlslType.Sampler(SamplerShape.Tex2DArray);
            case "SamplerState":
            case "SamplerComparisonState":
            case "sampler_state":
                return HlslType.SamplerState;
        }
        if (_structs.TryGetValue(name, out var st))
        {
            ResolveStruct(st);
            return HlslType.OfStruct(st);
        }
        if (name.Contains("Buffer", StringComparison.Ordinal) || name.StartsWith("RW", StringComparison.Ordinal) || name == "TextureCubeArray")
            throw new ShaderConversionException("it reads data buffers written by scripts");
        throw new ShaderConversionException($"it uses the type '{name}' which has no counterpart here");
    }

    private static HlslScalar Scalar(string name) => name switch
    {
        "int" or "min16int" or "min12int" => HlslScalar.Int,
        "uint" or "dword" or "min16uint" => HlslScalar.UInt,
        "bool" => HlslScalar.Bool,
        _ => HlslScalar.Float,
    };

    private void ResolveStruct(HlslStruct s)
    {
        if (!_resolvedStructs.Add(s))
            return;
        foreach (var f in s.Fields)
        {
            f.Type = Resolve(f.TypeRef, f.Dims);
            if (f.Type.Kind is HlslTypeKind.Sampler or HlslTypeKind.SamplerState)
                throw new ShaderConversionException("a struct holds a texture, which our language cannot carry");
        }
    }

    // CONSTANTS

    public long? ConstInt(HlslExpr e)
    {
        switch (e)
        {
            case LiteralExpr l:
                if (l.Scalar is HlslScalar.Int or HlslScalar.UInt)
                {
                    var text = l.Text;
                    if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                        && long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                        return hex;
                    if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                        return v;
                }
                if (l.Scalar == HlslScalar.Float && double.TryParse(l.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    && d == System.Math.Floor(d) && System.Math.Abs(d) < 1e9)
                    return (long)d;
                return null;
            case UnaryExpr { Op: "-", Postfix: false } u:
                return ConstInt(u.Operand) is { } x ? -x : null;
            case UnaryExpr { Op: "+", Postfix: false } u2:
                return ConstInt(u2.Operand);
            case CastExpr c:
                return ConstInt(c.Operand);
            case CallExpr { Kind: CallKind.Constructor or CallKind.Unresolved, Args.Count: 1 } call when IsScalarTypeName(call.Name):
                return ConstInt(call.Args[0]);
            case NameExpr n:
                {
                    var g = n.Symbol?.Global ?? (_globals.TryGetValue(n.Name, out var s) ? s.Global : null);
                    if (g != null && g.Const && g.Init != null && g.Dims.Count == 0)
                        return ConstInt(g.Init);
                    if (n.Symbol is { Kind: SymbolKind.Local, Const: true, ConstInit: { } init })
                        return ConstInt(init);
                    return null;
                }
            case BinaryExpr b:
                {
                    if (ConstInt(b.Left) is not { } l2 || ConstInt(b.Right) is not { } r2)
                        return null;
                    return b.Op switch
                    {
                        "+" => l2 + r2,
                        "-" => l2 - r2,
                        "*" => l2 * r2,
                        "/" => r2 == 0 ? null : l2 / r2,
                        "%" => r2 == 0 ? null : l2 % r2,
                        "<<" => l2 << (int)r2,
                        ">>" => l2 >> (int)r2,
                        "&" => l2 & r2,
                        "|" => l2 | r2,
                        _ => null,
                    };
                }
        }
        return null;
    }

    private static bool IsScalarTypeName(string name) => NumericType.Match(name) is { Success: true } m && !m.Groups[2].Success;

    // FUNCTIONS

    public HlslFunction? Entry(string name)
    {
        var list = Overloads(name);
        var withBody = list.Where(f => f.Body != null).ToList();
        return withBody.Count > 0 ? withBody[^1] : null;
    }

    public void BindFunction(HlslFunction f)
    {
        if (f.Bound)
            return;
        if (f.Binding)
            throw new ShaderConversionException("a function calls itself, which our language cannot do");
        if (f.Body == null)
            throw new ShaderConversionException($"'{f.Name}' is declared but never written");
        f.Binding = true;
        var outer = _current;
        var outerScopes = _scopes.ToList();
        _scopes.Clear();
        _current = f;
        try
        {
            f.ReturnType = Resolve(f.ReturnRef);
            Mark(f.ReturnType);
            var scope = new Dictionary<string, HlslSymbol>(StringComparer.Ordinal);
            foreach (var p in f.Params)
            {
                p.Type = Resolve(p.TypeRef, p.Dims);
                Mark(p.Type);
                var sym = new HlslSymbol { Kind = SymbolKind.Param, Name = p.Name, EmitName = p.Name, Type = p.Type, Param = p };
                p.Symbol = sym;
                scope[p.Name] = sym;
            }
            _scopes.Add(scope);
            BindBlock(f.Body, newScope: false);
        }
        finally
        {
            _current = outer;
            _scopes.Clear();
            _scopes.AddRange(outerScopes);
            f.Binding = false;
        }
        f.Bound = true;
        Bound.Add(f);
    }

    private void Mark(HlslType t)
    {
        if (t.Kind == HlslTypeKind.Struct && t.Struct != null && UsedStructs.Add(t.Struct))
            foreach (var field in t.Struct.Fields)
                Mark(field.Type);
        if (t.Kind == HlslTypeKind.Array)
            Mark(t.Element!);
    }

    // frame needs spread from callee to caller, done once every entry is bound
    public void Settle()
    {
        foreach (var f in Bound)
            if (f.Builtins.Count > 0 || Kills.Contains(f))
                f.NeedsFrame = true;
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var f in Bound)
            {
                if (f.NeedsFrame)
                    continue;
                if (f.Calls.Any(c => c.NeedsFrame))
                {
                    f.NeedsFrame = true;
                    changed = true;
                }
            }
        }
    }

    public HashSet<HlslFunction> Reachable(HlslFunction root)
    {
        var seen = new HashSet<HlslFunction>();
        var stack = new Stack<HlslFunction>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var f = stack.Pop();
            if (!seen.Add(f))
                continue;
            foreach (var c in f.Calls)
                stack.Push(c);
        }
        return seen;
    }

    // STATEMENTS

    private void BindBlock(HlslBlock block, bool newScope = true)
    {
        if (newScope)
            _scopes.Add(new Dictionary<string, HlslSymbol>(StringComparer.Ordinal));
        foreach (var s in block.Statements)
            BindStatement(s);
        if (newScope)
            _scopes.RemoveAt(_scopes.Count - 1);
    }

    private void BindStatement(HlslStmt s)
    {
        switch (s)
        {
            case HlslBlock b:
                BindBlock(b);
                break;
            case DeclStmt d:
                foreach (var decl in d.Declarators)
                {
                    var type = Resolve(d.TypeRef, decl.Dims, decl.Init);
                    Mark(type);
                    if (type.Kind is HlslTypeKind.Sampler)
                        throw new ShaderConversionException("a texture is copied into a local, which our language cannot do");
                    if (decl.Init != null)
                        BindExpr(decl.Init, type);
                    var sym = new HlslSymbol { Kind = SymbolKind.Local, Name = decl.Name, EmitName = decl.Name, Type = type, Const = d.Const };
                    if (d.Const && decl.Init != null)
                        sym.ConstInit = decl.Init;
                    decl.Symbol = sym;
                    _scopes[^1][decl.Name] = sym;
                }
                break;
            case ExprStmt e:
                BindExpr(e.Expr);
                break;
            case IfStmt i:
                BindExpr(i.Condition);
                BindScoped(i.Then);
                if (i.Else != null)
                    BindScoped(i.Else);
                break;
            case ForStmt f:
                _scopes.Add(new Dictionary<string, HlslSymbol>(StringComparer.Ordinal));
                if (f.Init != null)
                    BindStatement(f.Init);
                if (f.Condition != null)
                    BindExpr(f.Condition);
                foreach (var inc in f.Increments)
                    BindExpr(inc);
                BindScoped(f.Body);
                _scopes.RemoveAt(_scopes.Count - 1);
                break;
            case WhileStmt w:
                BindExpr(w.Condition);
                BindScoped(w.Body);
                break;
            case ReturnStmt r:
                if (r.Value != null)
                    BindExpr(r.Value, _current!.ReturnType);
                break;
            case JumpStmt j:
                if (j.Word == "discard")
                    Kills.Add(_current!);
                break;
            case SwitchStmt sw:
                BindExpr(sw.Value);
                foreach (var c in sw.Cases)
                {
                    foreach (var label in c.Labels)
                        if (label != null)
                            BindExpr(label);
                    _scopes.Add(new Dictionary<string, HlslSymbol>(StringComparer.Ordinal));
                    foreach (var st in c.Body)
                        BindStatement(st);
                    _scopes.RemoveAt(_scopes.Count - 1);
                }
                break;
        }
    }

    private void BindScoped(HlslStmt s)
    {
        _scopes.Add(new Dictionary<string, HlslSymbol>(StringComparer.Ordinal));
        BindStatement(s);
        _scopes.RemoveAt(_scopes.Count - 1);
    }

    // EXPRESSIONS

    private HlslSymbol Lookup(string name, int line)
    {
        for (int i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var local))
                return local;
        if (HlslBuiltinValue.Find(name) is { } builtin)
        {
            if (!_builtins.TryGetValue(name, out var sym))
                _builtins[name] = sym = new HlslSymbol { Kind = SymbolKind.Builtin, Name = name, EmitName = name, Type = builtin.Type };
            return sym;
        }
        if (_globals.TryGetValue(name, out var global))
        {
            if (global.Type.Kind == HlslTypeKind.Unknown)
            {
                var g = global.Global!;
                global.Type = Resolve(g.TypeRef, g.Dims, g.Init);
                Mark(global.Type);
                if (g.Init != null)
                    BindGlobalInit(g, global.Type);
                if (g.Static && !g.Const && g.Init != null)
                    global.Const = true;
            }
            return global;
        }
        throw new ShaderConversionException($"it reads '{name}', which has no counterpart here");
    }

    private void BindGlobalInit(HlslGlobal g, HlslType type)
    {
        var saved = _scopes.ToList();
        _scopes.Clear();
        try
        {
            BindExpr(g.Init!, type);
        }
        finally
        {
            _scopes.AddRange(saved);
        }
    }

    private void UseSymbol(HlslSymbol sym)
    {
        if (sym.Kind == SymbolKind.Global)
            UsedGlobals.Add(sym);
        else if (sym.Kind == SymbolKind.Builtin && _current != null)
        {
            var b = HlslBuiltinValue.Find(sym.Name)!;
            if (b.Note != null)
                Notes.Add(b.Note);
            foreach (var member in b.Members())
            {
                _current.Builtins.Add(member);
                FrameMembers.Add(member);
            }
        }
    }

    public HlslType BindExpr(HlslExpr e, HlslType? expected = null)
    {
        var t = BindInner(e, expected);
        e.Type = t;
        return t;
    }

    private HlslType BindInner(HlslExpr e, HlslType? expected)
    {
        switch (e)
        {
            case LiteralExpr l:
                return HlslType.OfScalar(l.Scalar);
            case NameExpr n:
                {
                    var sym = Lookup(n.Name, n.Line);
                    n.Symbol = sym;
                    UseSymbol(sym);
                    return sym.Type;
                }
            case MemberExpr m:
                return BindMember(m);
            case IndexExpr ix:
                {
                    var target = BindExpr(ix.Target);
                    BindExpr(ix.Index);
                    return target.Kind switch
                    {
                        HlslTypeKind.Array => target.Element!,
                        HlslTypeKind.Vector => HlslType.OfScalar(target.Scalar),
                        HlslTypeKind.Matrix => HlslType.Vector(HlslScalar.Float, target.Cols),
                        _ => throw new ShaderConversionException("something that is not a list is indexed"),
                    };
                }
            case CallExpr c:
                return BindCall(c);
            case CastExpr cast:
                {
                    var type = Resolve(cast.TypeRef, cast.Dims);
                    Mark(type);
                    var from = BindExpr(cast.Operand, type.Kind == HlslTypeKind.Struct ? null : null);
                    if (type.Kind == HlslTypeKind.Struct && !(from.Kind == HlslTypeKind.Struct && ReferenceEquals(from.Struct, type.Struct))
                        && ConstInt(cast.Operand) != 0)
                        throw new ShaderConversionException("a value is cast to a struct");
                    return type;
                }
            case UnaryExpr u:
                {
                    var t = BindExpr(u.Operand);
                    if (u.Op is "++" or "--")
                        MarkWritten(u.Operand);
                    return u.Op switch
                    {
                        "!" => t.IsNumeric ? HlslType.Vector(HlslScalar.Bool, t.IsMatrix ? 1 : t.Width) : HlslType.Bool,
                        "-" or "+" => t.Scalar == HlslScalar.Bool ? t.WithScalar(HlslScalar.Int) : t,
                        _ => t,
                    };
                }
            case BinaryExpr b:
                return BindBinary(b);
            case AssignExpr a:
                {
                    var target = BindExpr(a.Target);
                    MarkWritten(a.Target);
                    BindExpr(a.Value, a.Op == "=" ? target : null);
                    return target;
                }
            case TernaryExpr t:
                {
                    var c = BindExpr(t.Condition);
                    var a = BindExpr(t.Then, expected);
                    var b = BindExpr(t.Else, expected);
                    if (a.Kind == HlslTypeKind.Struct || b.Kind == HlslTypeKind.Struct)
                        return a;
                    var common = Common(a, b);
                    if (c.IsVector && common.IsScalar)
                        common = common.WithWidth(c.Width);
                    return common;
                }
            case InitListExpr list:
                if (expected == null)
                    throw new ShaderConversionException("a brace list stands where no type is known");
                BindInitList(list, expected);
                return expected;
            case CommaExpr comma:
                {
                    HlslType last = HlslType.Void;
                    foreach (var item in comma.Items)
                        last = BindExpr(item);
                    return last;
                }
        }
        throw new ShaderConversionException("an expression of an unknown shape");
    }

    private void BindInitList(InitListExpr list, HlslType type)
    {
        if (type.Kind == HlslTypeKind.Array)
        {
            foreach (var item in list.Items)
                BindExpr(item, type.Element);
            return;
        }
        if (type.Kind == HlslTypeKind.Struct)
        {
            for (int i = 0; i < list.Items.Count; i++)
                BindExpr(list.Items[i], i < type.Struct!.Fields.Count ? type.Struct.Fields[i].Type : null);
            return;
        }
        foreach (var item in list.Items)
            BindExpr(item, HlslType.OfScalar(type.Scalar == HlslScalar.None ? HlslScalar.Float : type.Scalar));
    }

    private void MarkWritten(HlslExpr target)
    {
        while (true)
        {
            switch (target)
            {
                case MemberExpr m:
                    target = m.Target;
                    continue;
                case IndexExpr i:
                    target = i.Target;
                    continue;
                case NameExpr n when n.Symbol != null:
                    n.Symbol.Written = true;
                    if (n.Symbol.Kind == SymbolKind.Global)
                        n.Symbol.Const = false;
                    if (n.Symbol.Kind == SymbolKind.Builtin)
                        throw new ShaderConversionException($"it changes the built-in light or camera value '{n.Name}' in place, which our language cannot");
                    return;
                default:
                    return;
            }
        }
    }

    private static readonly Regex MatrixSwizzle = new(@"^(?:_m([0-3])([0-3]))+$|^(?:_([1-4])([1-4]))+$", RegexOptions.Compiled);

    private HlslType BindMember(MemberExpr m)
    {
        var target = BindExpr(m.Target);
        if (target.Kind == HlslTypeKind.Struct)
        {
            var field = target.Struct!.Field(m.Member) ?? throw new ShaderConversionException($"'{target.Struct.Name}' has no member '{m.Member}'");
            m.Field = field;
            return field.Type;
        }
        if (target.Kind is HlslTypeKind.Scalar or HlslTypeKind.Vector)
        {
            m.Swizzle = true;
            int width = target.IsScalar ? 1 : target.Rows;
            if (m.Member.Length > 4 || !ValidSwizzle(m.Member, width))
                throw new ShaderConversionException($"the swizzle '.{m.Member}' does not fit a {target}");
            return HlslType.Vector(target.Scalar, m.Member.Length);
        }
        if (target.Kind == HlslTypeKind.Matrix && MatrixSwizzle.IsMatch(m.Member))
        {
            m.Swizzle = true;
            int count = m.Member.Count(ch => ch == '_');
            return HlslType.Vector(HlslScalar.Float, count);
        }
        throw new ShaderConversionException($"'.{m.Member}' is read from a {target}");
    }

    private static bool ValidSwizzle(string s, int width)
    {
        const string xyzw = "xyzw", rgba = "rgba";
        bool a = s.All(c => xyzw.IndexOf(c) >= 0 && xyzw.IndexOf(c) < width);
        bool b = s.All(c => rgba.IndexOf(c) >= 0 && rgba.IndexOf(c) < width);
        return a || b;
    }

    public static HlslScalar Promote(HlslScalar a, HlslScalar b)
    {
        if (a == HlslScalar.Float || b == HlslScalar.Float)
            return HlslScalar.Float;
        if (a == HlslScalar.UInt || b == HlslScalar.UInt)
            return HlslScalar.UInt;
        return HlslScalar.Int;
    }

    // the type two numeric values meet at, by the package language's rules: wider number kind, narrower shape
    public static HlslType Common(HlslType a, HlslType b)
    {
        if (!a.IsNumeric || !b.IsNumeric)
            return a.Kind == HlslTypeKind.Unknown ? b : a;
        var scalar = a.Scalar == b.Scalar ? a.Scalar : Promote(a.Scalar, b.Scalar);
        if (a.IsMatrix || b.IsMatrix)
        {
            if (a.IsMatrix && b.IsMatrix)
                return HlslType.Matrix(System.Math.Min(a.Rows, b.Rows), System.Math.Min(a.Cols, b.Cols));
            return a.IsMatrix ? a : b;
        }
        if (a.IsScalar && b.IsScalar)
            return HlslType.OfScalar(scalar);
        if (a.IsScalar)
            return HlslType.Vector(scalar, b.Rows);
        if (b.IsScalar)
            return HlslType.Vector(scalar, a.Rows);
        return HlslType.Vector(scalar, System.Math.Min(a.Rows, b.Rows));
    }

    private HlslType BindBinary(BinaryExpr b)
    {
        var l = BindExpr(b.Left);
        var r = BindExpr(b.Right);
        if (!l.IsNumeric || !r.IsNumeric)
            throw new ShaderConversionException($"'{b.Op}' is used on a {l} and a {r}");
        switch (b.Op)
        {
            case "&&":
            case "||":
                {
                    b.Operand = HlslType.Bool;
                    int w = System.Math.Max(l.IsVector ? l.Width : 1, r.IsVector ? r.Width : 1);
                    return HlslType.Vector(HlslScalar.Bool, w);
                }
            case "==":
            case "!=":
            case "<":
            case ">":
            case "<=":
            case ">=":
                {
                    var common = Common(l.Scalar == HlslScalar.Bool && r.Scalar == HlslScalar.Bool ? l : l.Scalar == HlslScalar.Bool ? l.WithScalar(HlslScalar.Int) : l,
                        r.Scalar == HlslScalar.Bool && l.Scalar != HlslScalar.Bool ? r.WithScalar(HlslScalar.Int) : r);
                    b.Operand = common;
                    return HlslType.Vector(HlslScalar.Bool, common.IsMatrix ? 1 : common.Width);
                }
            case "<<":
            case ">>":
            case "&":
            case "|":
            case "^":
                {
                    var common = Common(l.Scalar == HlslScalar.Float ? l.WithScalar(HlslScalar.Int) : l, r.Scalar == HlslScalar.Float ? r.WithScalar(HlslScalar.Int) : r);
                    if (common.Scalar == HlslScalar.Bool)
                        common = common.WithScalar(HlslScalar.Int);
                    b.Operand = common;
                    return common;
                }
            default:
                {
                    var common = Common(l, r);
                    if (common.Scalar == HlslScalar.Bool)
                        common = common.WithScalar(HlslScalar.Int);
                    b.Operand = common;
                    return common;
                }
        }
    }

    // CALLS

    private HlslType BindCall(CallExpr c)
    {
        if (c.Object != null)
            return BindMethod(c);
        var argTypes = new List<HlslType>();

        // constructors, float3(...) and vector<float,3>(...)
        string ctorName = c.Name;
        HlslTypeRef? ctorRef = null;
        if (ctorName.Contains('<'))
        {
            int open = ctorName.IndexOf('<');
            ctorRef = new HlslTypeRef { Name = ctorName[..open] };
            ctorRef.Args.AddRange(ctorName[(open + 1)..^1].Split(','));
        }
        else if (NumericType.IsMatch(ctorName) || Program.Typedefs.ContainsKey(ctorName))
            ctorRef = new HlslTypeRef { Name = ctorName };
        if (ctorRef != null)
        {
            var type = Resolve(ctorRef);
            if (type.IsNumeric)
            {
                foreach (var a in c.Args)
                    argTypes.Add(BindExpr(a));
                c.Kind = CallKind.Constructor;
                c.Constructed = type;
                int total = argTypes.Sum(t => t.Width);
                if (!(total == type.Width || (argTypes.Count == 1 && (argTypes[0].IsScalar || total >= type.Width))))
                    throw new ShaderConversionException($"a {type} is built from {total} values");
                return type;
            }
        }

        foreach (var a in c.Args)
            argTypes.Add(BindExpr(a));

        var users = Overloads(c.Name).Where(f => f.Body != null).ToList();
        if (users.Count > 0)
        {
            var best = PickOverload(users, argTypes);
            if (best == null)
                throw new ShaderConversionException($"no form of '{c.Name}' takes these {c.Args.Count} values");
            BindFunction(best);
            c.Kind = CallKind.User;
            c.Function = best;
            _current?.Calls.Add(best);
            for (int i = 0; i < c.Args.Count && i < best.Params.Count; i++)
            {
                var p = best.Params[i];
                if (p.Mode != ParamMode.In)
                    MarkWritten(c.Args[i]);
                if (p.Type.Kind == HlslTypeKind.Sampler && c.Args[i] is not NameExpr)
                    throw new ShaderConversionException("a texture reaches a function through an expression");
            }
            return best.ReturnType;
        }

        var intrinsic = HlslIntrinsic.Find(c.Name) ?? throw new ShaderConversionException($"it calls '{c.Name}', which has no counterpart here");
        if (c.Args.Count < intrinsic.MinArgs || c.Args.Count > intrinsic.MaxArgs)
            throw new ShaderConversionException($"'{c.Name}' is given {c.Args.Count} values");
        c.Kind = CallKind.Intrinsic;
        c.Intrinsic = intrinsic;
        if (intrinsic.FragmentOnly && _current != null)
            Derivatives.Add(_current);
        return IntrinsicType(c, intrinsic, argTypes);
    }

    public HlslFunction? PickOverload(List<HlslFunction> candidates, List<HlslType> args)
    {
        HlslFunction? best = null;
        int bestCost = int.MaxValue;
        foreach (var f in candidates)
        {
            int required = f.Params.Count(p => p.Default == null);
            if (args.Count < required || args.Count > f.Params.Count)
                continue;
            int cost = 0;
            for (int i = 0; i < args.Count && cost < int.MaxValue; i++)
            {
                var pt = f.Params[i].Type.Kind == HlslTypeKind.Unknown ? Resolve(f.Params[i].TypeRef, f.Params[i].Dims) : f.Params[i].Type;
                int c = Cost(args[i], pt);
                cost = c == int.MaxValue ? int.MaxValue : cost + c;
            }
            if (cost < bestCost)
            {
                bestCost = cost;
                best = f;
            }
        }
        return best;
    }

    public static int Cost(HlslType from, HlslType to)
    {
        if (from.Equals(to))
            return 0;
        if (from.Kind == HlslTypeKind.Unknown || to.Kind == HlslTypeKind.Unknown)
            return 10;
        if (from.IsNumeric && to.IsNumeric)
        {
            int kind = from.Scalar == to.Scalar ? 0 : 1;
            if (from.Kind == to.Kind && from.Rows == to.Rows && from.Cols == to.Cols)
                return kind;
            if (from.IsScalar)
                return 2 + kind;
            if (from.IsVector && to.IsVector && from.Rows > to.Rows)
                return 3 + kind;
            if (from.IsVector && to.IsScalar)
                return 4 + kind;
            if (from.IsMatrix && to.IsMatrix && from.Rows >= to.Rows && from.Cols >= to.Cols)
                return 3;
            return int.MaxValue;
        }
        if (from.Kind == HlslTypeKind.Sampler && to.Kind == HlslTypeKind.Sampler)
            return from.Shape == to.Shape ? 0 : (from.Shape is SamplerShape.Tex2D or SamplerShape.Tex1D && to.Shape is SamplerShape.Tex2D or SamplerShape.Tex1D ? 1 : int.MaxValue);
        if (from.Kind == HlslTypeKind.SamplerState && to.Kind == HlslTypeKind.SamplerState)
            return 0;
        return int.MaxValue;
    }

    private static int GenericWidth(List<HlslType> args)
    {
        int width = 0;
        foreach (var a in args)
            if (a.IsVector)
                width = width == 0 ? a.Rows : System.Math.Min(width, a.Rows);
        return width == 0 ? 1 : width;
    }

    private HlslType IntrinsicType(CallExpr c, HlslIntrinsic intrinsic, List<HlslType> args)
    {
        foreach (var a in args)
            if (a.Kind == HlslTypeKind.Struct)
                throw new ShaderConversionException($"'{c.Name}' is given a struct");
        switch (intrinsic.Args)
        {
            case IntrinsicArgs.Float:
            case IntrinsicArgs.Numeric:
                {
                    if (args.Any(a => a.IsMatrix))
                    {
                        if (intrinsic.Return == IntrinsicReturn.Same && args.Count == 1)
                            return args[0];
                        throw new ShaderConversionException($"'{c.Name}' is used on a matrix");
                    }
                    int width = GenericWidth(args);
                    var scalar = HlslScalar.Float;
                    if (intrinsic.Args == IntrinsicArgs.Numeric && args.All(a => a.Scalar is HlslScalar.Int or HlslScalar.UInt or HlslScalar.Bool))
                        scalar = args.Any(a => a.Scalar == HlslScalar.UInt) ? HlslScalar.UInt : HlslScalar.Int;
                    var common = HlslType.Vector(scalar, width);
                    c.Constructed = common;
                    return intrinsic.Return switch
                    {
                        IntrinsicReturn.Same => common,
                        IntrinsicReturn.Scalar => HlslType.Float,
                        IntrinsicReturn.Bool => HlslType.Vector(HlslScalar.Bool, width),
                        IntrinsicReturn.BoolScalar => HlslType.Bool,
                        IntrinsicReturn.Vec3 => HlslType.Vector(HlslScalar.Float, 3),
                        _ => common,
                    };
                }
        }
        switch (c.Name)
        {
            case "refract":
                {
                    var v = HlslType.Vector(HlslScalar.Float, GenericWidth(args.Take(2).ToList()));
                    c.Constructed = v;
                    return v;
                }
            case "any":
            case "all":
                return HlslType.Bool;
            case "transpose":
                if (!args[0].IsMatrix)
                    return args[0];
                return HlslType.Matrix(args[0].Cols, args[0].Rows);
            case "determinant":
                return HlslType.Float;
            case "asfloat":
                return args[0].WithScalar(HlslScalar.Float);
            case "asint":
                return args[0].WithScalar(HlslScalar.Int);
            case "asuint":
                return args[0].WithScalar(HlslScalar.UInt);
            case "countbits":
            case "firstbithigh":
            case "firstbitlow":
            case "reversebits":
                return args[0].Scalar == HlslScalar.Float ? args[0].WithScalar(HlslScalar.UInt) : args[0];
            case "f16tof32":
                return args[0].WithScalar(HlslScalar.Float);
            case "f32tof16":
                return args[0].WithScalar(HlslScalar.UInt);
            case "clip":
                if (_current != null)
                    Kills.Add(_current);
                return HlslType.Void;
            case "sincos":
                MarkWritten(c.Args[1]);
                MarkWritten(c.Args[2]);
                return HlslType.Void;
            case "modf":
                MarkWritten(c.Args[1]);
                return args[0].WithScalar(HlslScalar.Float);
            case "mul":
                return MulType(args[0], args[1]);
        }
        if (c.Name.StartsWith("tex", StringComparison.Ordinal))
        {
            if (args[0].Kind != HlslTypeKind.Sampler)
                throw new ShaderConversionException($"'{c.Name}' reads from something that is not a texture");
            if (c.Args[0] is not NameExpr)
                throw new ShaderConversionException("a texture fetch names its texture through an expression");
            return HlslType.Vector(HlslScalar.Float, 4);
        }
        throw new ShaderConversionException($"it calls '{c.Name}', which has no counterpart here");
    }

    public static HlslType MulType(HlslType a, HlslType b)
    {
        if (a.IsScalar || b.IsScalar)
            return Common(a, b).WithScalar(HlslScalar.Float);
        if (a.IsMatrix && b.IsMatrix)
            return HlslType.Matrix(a.Rows, b.Cols);
        if (a.IsMatrix && b.IsVector)
            return HlslType.Vector(HlslScalar.Float, a.Rows);
        if (a.IsVector && b.IsMatrix)
            return HlslType.Vector(HlslScalar.Float, b.Cols);
        if (a.IsVector && b.IsVector)
            return HlslType.Float;
        throw new ShaderConversionException("mul is given values it cannot multiply");
    }

    private HlslType BindMethod(CallExpr c)
    {
        var target = BindExpr(c.Object!);
        foreach (var a in c.Args)
            BindExpr(a);
        if (target.Kind != HlslTypeKind.Sampler)
            throw new ShaderConversionException($"'.{c.Name}()' is called on a {target}");
        if (c.Object is not NameExpr)
            throw new ShaderConversionException("a texture is reached through an expression");
        c.Kind = CallKind.Method;
        switch (c.Name)
        {
            case "Sample":
            case "SampleLevel":
            case "SampleBias":
            case "SampleGrad":
            case "Load":
                if (c.Name == "Sample" && _current != null)
                    Derivatives.Add(_current);
                return HlslType.Vector(HlslScalar.Float, 4);
            case "GetDimensions":
                foreach (var a in c.Args)
                    MarkWritten(a);
                return HlslType.Void;
        }
        throw new ShaderConversionException($"textures here have no '.{c.Name}()'");
    }
}
