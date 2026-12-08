// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Shaders;

internal sealed class GlobalPlan
{
    public string Read = "";
    public string? Declaration;
    public string? StandIn;
    public bool Sampler;
    public bool FrameTexture;
}

internal readonly record struct SamplerRef(string? Uniform, string? StandIn, SamplerShape Shape, bool FrameTexture = false)
{
    public string Key => Uniform ?? ("standin:" + StandIn);
}

// emit explicit conversions and specialize texture arguments because sampler filters are fixed per uniform - xlinka
internal sealed class GodotShaderWriter
{
    private sealed class FunctionContext
    {
        public HlslFunction Function = null!;
        public Dictionary<HlslSymbol, string> Names = new();
        public HashSet<string> Taken = new(StringComparer.Ordinal);
        public Dictionary<HlslParam, SamplerRef> Samplers = new();
        public HashSet<string> Deps = new(StringComparer.Ordinal);
        public long LoopProduct = 1;
        public bool Stage;
    }

    private sealed class Emitted
    {
        public string Name = "";
        public string Text = "";
        public HashSet<string> Deps = new(StringComparer.Ordinal);
    }

    public static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "void", "bool", "bvec2", "bvec3", "bvec4", "int", "ivec2", "ivec3", "ivec4", "uint", "uvec2", "uvec3", "uvec4", "float", "vec2",
        "vec3", "vec4", "mat2", "mat3", "mat4", "mat2x3", "mat2x4", "mat3x2", "mat3x4", "mat4x2", "mat4x3", "sampler2D", "isampler2D",
        "usampler2D", "sampler2DArray", "isampler2DArray", "usampler2DArray", "sampler3D", "isampler3D", "usampler3D", "samplerCube",
        "samplerCubeArray", "samplerExternalOES", "flat", "smooth", "const", "struct", "lowp", "mediump", "highp", "if", "else", "for",
        "while", "do", "switch", "case", "default", "break", "continue", "return", "discard", "uniform", "varying", "in", "out", "inout",
        "render_mode", "stencil_mode", "shader_type", "instance", "global", "group_uniforms", "true", "false", "precision", "invariant",
        "centroid", "patch", "sample", "subroutine", "buffer", "shared", "coherent", "volatile", "restrict", "readonly", "writeonly",
        "layout", "attribute", "inline", "noinline", "namespace", "class", "union", "enum", "typedef", "template", "this", "goto",
        "extern", "static", "external", "interface", "long", "short", "double", "half", "fixed", "unsigned", "superp", "input", "output",
        "hvec2", "hvec3", "hvec4", "dvec2", "dvec3", "dvec4", "fvec2", "fvec3", "fvec4", "sampler1D", "sampler1DShadow", "sampler2DShadow",
        "sampler2DRect", "sampler3DRect", "sizeof", "cast", "using", "filter", "active", "common", "partition", "image1D", "image2D",
        "texture", "textureLod", "textureGrad", "textureProj", "textureSize", "texelFetch", "textureGather", "radians", "degrees", "sin",
        "cos", "tan", "asin", "acos", "atan", "sinh", "cosh", "tanh", "asinh", "acosh", "atanh", "pow", "exp", "log", "exp2", "log2",
        "sqrt", "inversesqrt", "abs", "sign", "floor", "trunc", "round", "roundEven", "ceil", "fract", "mod", "modf", "min", "max",
        "clamp", "mix", "step", "smoothstep", "isnan", "isinf", "floatBitsToInt", "floatBitsToUint", "intBitsToFloat", "uintBitsToFloat",
        "fma", "frexp", "ldexp", "packHalf2x16", "unpackHalf2x16", "length", "distance", "dot", "cross", "normalize", "reflect",
        "refract", "faceforward", "matrixCompMult", "outerProduct", "transpose", "determinant", "inverse", "lessThan", "lessThanEqual",
        "greaterThan", "greaterThanEqual", "equal", "notEqual", "any", "all", "not", "dFdx", "dFdy", "fwidth", "bitCount", "findMSB",
        "findLSB", "bitfieldReverse", "bitfieldExtract", "bitfieldInsert", "packUnorm2x16", "packSnorm2x16", "packUnorm4x8",
        "packSnorm4x8", "unpackUnorm2x16", "unpackSnorm2x16", "unpackUnorm4x8", "unpackSnorm4x8", "umulExtended", "imulExtended",
        "uaddCarry", "usubBorrow", "dFdxCoarse", "dFdyCoarse", "dFdxFine", "dFdyFine", "fwidthCoarse", "fwidthFine", "noise",
        "hint_range", "source_color", "repeat_enable", "repeat_disable", "vertex", "fragment", "light", "start", "process", "sky", "fog",
    };

    private static readonly Regex Simple = new(@"^[A-Za-z_][\w]*(\.[\w]+|\[[^\[\]]*\])*$", RegexOptions.Compiled);
    private static readonly Regex FrameRead = new(@"\bF\.", RegexOptions.Compiled);

    private readonly HlslBinder _b;
    private readonly Func<HlslSymbol, GlobalPlan> _plan;
    private readonly Dictionary<HlslSymbol, GlobalPlan> _plans = new();
    private readonly Dictionary<string, Emitted> _emitted = new(StringComparer.Ordinal);
    private readonly Dictionary<HlslFunction, int> _specialCount = new();
    private readonly HashSet<string> _globalNames = new(StringComparer.Ordinal);
    private readonly Stack<FunctionContext> _stack = new();
    private FunctionContext _ctx = null!;

    public bool UsesUv;
    public bool UsesDv;
    // a slider's top end, so a loop run to a material value is capped where the value can reach
    public Func<string, float?>? RangeMax;
    public Func<string, string, SamplerRef>? FrameSampler;
    public Action<string>? FrameMipmaps;
    public readonly SortedSet<string> Notes = new(StringComparer.Ordinal);
    public readonly HashSet<HlslSymbol> Globals = new();

    public GodotShaderWriter(HlslBinder binder, Func<HlslSymbol, GlobalPlan> plan, IEnumerable<string> takenNames)
    {
        _b = binder;
        _plan = plan;
        _globalNames.UnionWith(takenNames);
        foreach (var s in binder.UsedStructs)
        {
            s.EmitName = Unique(s.Name, _globalNames);
            foreach (var f in s.Fields)
                f.EmitName = Reserved.Contains(f.Name) || f.Name.StartsWith("gl_", StringComparison.Ordinal) ? f.Name + "_" : f.Name;
        }
        foreach (var group in binder.Bound.GroupBy(f => f.Name))
            foreach (var f in group)
                f.EmitName = Unique(f.Name, _globalNames);
    }

    public static string Unique(string name, HashSet<string> taken)
    {
        var baseName = name.StartsWith("gl_", StringComparison.Ordinal) || name.StartsWith("__", StringComparison.Ordinal) ? "u" + name : name;
        if (baseName.StartsWith("lm_", StringComparison.Ordinal))
            baseName = "u_" + baseName;
        if (Reserved.Contains(baseName) || char.IsUpper(baseName[0]) && baseName.ToUpperInvariant() == baseName && baseName.Length > 2)
            baseName += "_";
        var candidate = baseName;
        for (int k = 1; !taken.Add(candidate); k++)
            candidate = baseName + "_" + k;
        return candidate;
    }

    public GlobalPlan PlanOf(HlslSymbol sym)
    {
        if (!_plans.TryGetValue(sym, out var p))
        {
            _plans[sym] = p = _plan(sym);
            Globals.Add(sym);
        }
        return p;
    }

    // FUNCTIONS

    // the name to call f by, emitting it on first use for this set of textures
    private string Specialize(HlslFunction f, List<SamplerRef> samplers)
    {
        string key = f.EmitName + "|" + string.Join("|", samplers.Select(s => s.Key));
        if (_emitted.TryGetValue(key, out var done))
        {
            _ctx?.Deps.Add(key);
            return done.Name;
        }
        string name = f.EmitName;
        if (samplers.Count > 0)
        {
            int n = _specialCount.TryGetValue(f, out var c) ? c + 1 : 1;
            _specialCount[f] = n;
            name = Unique(f.EmitName + "_t" + n, _globalNames);
        }
        var placeholder = new Emitted { Name = name };
        _emitted[key] = placeholder;

        var ctx = new FunctionContext { Function = f };
        ctx.Taken.UnionWith(_globalNames);
        int si = 0;
        foreach (var p in f.Params)
        {
            if (p.Type.Kind == HlslTypeKind.Sampler)
                ctx.Samplers[p] = samplers[si++];
        }
        Push(ctx);
        try
        {
            var sb = new StringBuilder();
            sb.Append(TypeText(f.ReturnType)).Append(' ').Append(name).Append('(');
            var parts = new List<string>();
            foreach (var p in f.Params)
            {
                if (p.Type.Kind is HlslTypeKind.Sampler or HlslTypeKind.SamplerState)
                    continue;
                var pname = Declare(p.Symbol!);
                string mode = p.Mode switch { ParamMode.Out => "out ", ParamMode.InOut => "inout ", _ => "" };
                parts.Add(mode + Declaration(p.Type, pname));
            }
            if (f.NeedsFrame)
                parts.Add("inout lm_Frame lm_f");
            sb.Append(string.Join(", ", parts)).Append(")\n{\n");
            foreach (var s in f.Body!.Statements)
                Statement(s, sb, 1);
            sb.Append("}\n");
            placeholder.Text = sb.ToString();
            placeholder.Deps = ctx.Deps;
        }
        finally
        {
            Pop();
        }
        if (_ctx != null)
            _ctx.Deps.Add(key);
        return name;
    }

    private void Push(FunctionContext ctx)
    {
        if (_ctx != null)
            _stack.Push(_ctx);
        _ctx = ctx;
    }

    private void Pop()
    {
        _ctx = _stack.Count > 0 ? _stack.Pop() : null!;
    }

    public string StageCall(HlslFunction f, List<string> args, List<SamplerRef>? samplers = null)
    {
        var name = Specialize(f, samplers ?? new List<SamplerRef>());
        var all = new List<string>(args);
        if (f.NeedsFrame)
            all.Add("lm_f");
        return name + "(" + string.Join(", ", all) + ")";
    }

    private string Temp(string name)
    {
        var n = name;
        for (int k = 1; !_ctx.Taken.Add(n); k++)
            n = name + "_" + k;
        return n;
    }

    // every emitted function, callees first
    public string Functions()
    {
        var sb = new StringBuilder();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string key)
        {
            if (done.Contains(key) || !_emitted.TryGetValue(key, out var e))
                return;
            if (!visiting.Add(key))
                throw new ShaderConversionException("functions call each other in a loop");
            foreach (var d in e.Deps)
                Visit(d);
            visiting.Remove(key);
            done.Add(key);
            sb.Append(e.Text).Append('\n');
        }
        foreach (var key in _emitted.Keys.ToList())
            Visit(key);
        return sb.ToString();
    }

    public IEnumerable<string> GlobalDeclarations()
    {
        foreach (var sym in Globals)
            if (_plans[sym].Declaration is { } d)
                yield return d;
    }

    private string Declare(HlslSymbol sym)
    {
        var name = sym.Name;
        if (Reserved.Contains(name) || name.StartsWith("gl_", StringComparison.Ordinal) || name.StartsWith("lm_", StringComparison.Ordinal)
            || name.StartsWith("__", StringComparison.Ordinal) || IsEngineName(name))
            name = "u_" + name.TrimStart('_');
        var n = name;
        for (int k = 1; !_ctx.Taken.Add(n); k++)
            n = name + "_" + k;
        _ctx.Names[sym] = n;
        return n;
    }

    private static bool IsEngineName(string name) => name.Length > 1 && name.All(c => char.IsUpper(c) || char.IsDigit(c) || c == '_') && name.Any(char.IsLetter);

    // TYPES

    public static string TypeText(HlslType t) => t.Kind == HlslTypeKind.Array ? t.Element!.Glsl + "[" + t.Length + "]" : t.Glsl;

    public static string Declaration(HlslType t, string name)
    {
        if (t.Kind != HlslTypeKind.Array)
            return t.Glsl + " " + name;
        var dims = new StringBuilder();
        var e = t;
        while (e.Kind == HlslTypeKind.Array)
        {
            dims.Append('[').Append(e.Length).Append(']');
            e = e.Element!;
        }
        return e.Glsl + " " + name + dims;
    }

    public static string FloatLit(double v)
    {
        if (double.IsNaN(v))
            return "0.0";
        if (double.IsInfinity(v))
            return v > 0 ? "1.0e30" : "-1.0e30";
        var s = ((float)v).ToString("R", CultureInfo.InvariantCulture);
        if (s.Contains('E'))
        {
            var parts = s.Split('E');
            var mantissa = parts[0].Contains('.') ? parts[0] : parts[0] + ".0";
            return mantissa + "e" + parts[1].TrimStart('+');
        }
        return s.Contains('.') ? s : s + ".0";
    }

    public static string Zero(HlslType t)
    {
        switch (t.Kind)
        {
            case HlslTypeKind.Scalar:
                return t.Scalar switch { HlslScalar.Bool => "false", HlslScalar.Int => "0", HlslScalar.UInt => "0u", _ => "0.0" };
            case HlslTypeKind.Vector:
                return t.Glsl + "(" + Zero(HlslType.OfScalar(t.Scalar)) + ")";
            case HlslTypeKind.Matrix:
                return t.Glsl + "(0.0)";
            case HlslTypeKind.Struct:
                return t.Struct!.EmitName + "(" + string.Join(", ", t.Struct.Fields.Select(f => Zero(f.Type))) + ")";
            case HlslTypeKind.Array:
                return TypeText(t) + "(" + string.Join(", ", Enumerable.Repeat(Zero(t.Element!), t.Length)) + ")";
            default:
                return "0.0";
        }
    }

    private static string Wrap(string text) => Simple.IsMatch(text) || IsCall(text) ? text : "(" + text + ")";

    private static bool IsCall(string text)
    {
        if (!text.EndsWith(")") || text.Length < 3 || !(char.IsLetter(text[0]) || text[0] == '_'))
            return false;
        int open = text.IndexOf('(');
        if (open < 0 || !Simple.IsMatch(text[..open]))
            return false;
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0)
                return i == text.Length - 1;
        }
        return false;
    }

    private static string ScalarName(HlslScalar s) => s switch { HlslScalar.Bool => "bool", HlslScalar.Int => "int", HlslScalar.UInt => "uint", _ => "float" };

    // CONVERSION

    public string Convert(string text, HlslExpr? e, HlslType from, HlslType to)
    {
        if (from.Equals(to))
            return text;
        if (!from.IsNumeric || !to.IsNumeric)
        {
            if (from.Kind == HlslTypeKind.Unknown)
                return text;
            throw new ShaderConversionException($"a {from} stands where a {to} belongs");
        }
        // whole number literals in a float spot are written as floats outright
        if (e != null && from.IsScalar && from.Scalar is HlslScalar.Int or HlslScalar.UInt && to.Scalar == HlslScalar.Float && _b.ConstInt(e) is { } whole)
        {
            var lit = FloatLit(whole);
            if (to.IsScalar)
                return lit;
            if (to.IsVector)
                return to.Glsl + "(" + lit + ")";
            return MatrixSplat(to, lit);
        }
        if (from.IsScalar)
        {
            string s = ScalarConvert(text, from.Scalar, to.Scalar == HlslScalar.None ? HlslScalar.Float : to.Scalar);
            if (to.IsScalar)
                return s;
            if (to.IsVector)
                return to.Glsl + "(" + s + ")";
            return MatrixSplat(to, s);
        }
        if (from.IsVector)
        {
            if (to.IsScalar)
                return ScalarConvert(Wrap(text) + ".x", from.Scalar, to.Scalar);
            if (to.IsVector)
            {
                var t = text;
                var shape = from;
                if (to.Rows < from.Rows)
                {
                    t = Wrap(text) + "." + "xyzw"[..to.Rows];
                    shape = HlslType.Vector(from.Scalar, to.Rows);
                }
                else if (to.Rows > from.Rows)
                {
                    var pad = string.Join(", ", Enumerable.Repeat(Zero(HlslType.OfScalar(from.Scalar)), to.Rows - from.Rows));
                    t = HlslType.Vector(from.Scalar, to.Rows).Glsl + "(" + text + ", " + pad + ")";
                    shape = HlslType.Vector(from.Scalar, to.Rows);
                }
                if (shape.Scalar == to.Scalar)
                    return t;
                if (to.Scalar == HlslScalar.Bool)
                    return "notEqual(" + t + ", " + Zero(shape) + ")";
                return to.Glsl + "(" + t + ")";
            }
            throw new ShaderConversionException($"a {from} stands where a {to} belongs");
        }
        if (from.IsMatrix && to.IsMatrix)
            return text == Zero(from) ? Zero(to) : to.Glsl + "(" + text + ")";
        throw new ShaderConversionException($"a {from} stands where a {to} belongs");
    }

    private static string MatrixSplat(HlslType to, string s)
    {
        var column = HlslType.Vector(HlslScalar.Float, to.Rows).Glsl + "(" + s + ")";
        return to.Glsl + "(" + string.Join(", ", Enumerable.Repeat(column, to.Cols)) + ")";
    }

    private static string ScalarConvert(string text, HlslScalar from, HlslScalar to)
    {
        if (from == to)
            return text;
        if (from == HlslScalar.Bool)
            return to switch
            {
                HlslScalar.Int => "(" + text + " ? 1 : 0)",
                HlslScalar.UInt => "(" + text + " ? 1u : 0u)",
                _ => "(" + text + " ? 1.0 : 0.0)",
            };
        if (to == HlslScalar.Bool)
            return "(" + text + " != " + Zero(HlslType.OfScalar(from)) + ")";
        return ScalarName(to) + "(" + text + ")";
    }

    public string E(HlslExpr e, HlslType? want = null)
    {
        var text = Natural(e, want);
        return want == null ? text : Convert(text, e, e.Type, want);
    }

    public string Cond(HlslExpr e)
    {
        var text = Natural(e, null);
        var t = e.Type;
        if (t.IsScalar)
            return t.Scalar == HlslScalar.Bool ? text : "(" + text + " != " + Zero(t) + ")";
        if (t.IsVector)
            return t.Scalar == HlslScalar.Bool ? "any(" + text + ")" : "any(notEqual(" + text + ", " + Zero(t) + "))";
        throw new ShaderConversionException($"a {t} is used as a condition");
    }

    private string Frame(string expr)
    {
        if (!FrameRead.IsMatch(expr))
            return expr;
        if (!_ctx.Stage && !_ctx.Function.NeedsFrame)
            throw new ShaderConversionException("a built-in value is read where the frame is not passed");
        return FrameRead.Replace(expr, "lm_f.");
    }

    private string Natural(HlslExpr e, HlslType? want)
    {
        switch (e)
        {
            case LiteralExpr l:
                return l.Scalar switch
                {
                    HlslScalar.Float => FloatLit(double.Parse(l.Text, NumberStyles.Float, CultureInfo.InvariantCulture)),
                    HlslScalar.UInt => (l.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? l.Text : l.Text.TrimEnd('u', 'U')) + "u",
                    HlslScalar.Bool => l.Text,
                    _ => l.Text,
                };
            case NameExpr n:
                return Name(n);
            case MemberExpr m:
                return Member(m);
            case IndexExpr ix:
                return Index(ix);
            case CallExpr c:
                return Call(c);
            case CastExpr cast:
            {
                if (e.Type.Kind == HlslTypeKind.Struct)
                    return cast.Operand.Type.Kind == HlslTypeKind.Struct ? E(cast.Operand) : Zero(e.Type);
                return E(cast.Operand, e.Type);
            }
            case UnaryExpr u:
                return Unary(u, want);
            case BinaryExpr b:
                return Binary(b, want);
            case AssignExpr a:
                return Assign(a);
            case TernaryExpr t:
            {
                if (t.Condition.Type.IsVector && e.Type.IsVector)
                {
                    var c = E(t.Condition, HlslType.Vector(HlslScalar.Bool, e.Type.Rows));
                    var ft = e.Type.WithScalar(HlslScalar.Float);
                    var mix = "mix(" + E(t.Else, ft) + ", " + E(t.Then, ft) + ", " + c + ")";
                    return e.Type.Scalar == HlslScalar.Float ? mix : e.Type.Glsl + "(" + mix + ")";
                }
                return "(" + Cond(t.Condition) + " ? " + E(t.Then, e.Type) + " : " + E(t.Else, e.Type) + ")";
            }
            case InitListExpr list:
                return InitList(list, e.Type);
            case CommaExpr:
                throw new ShaderConversionException("a comma expression stands inside another expression");
        }
        throw new ShaderConversionException("an expression of an unknown shape");
    }

    private string Name(NameExpr n)
    {
        var sym = n.Symbol!;
        switch (sym.Kind)
        {
            case SymbolKind.Local:
            case SymbolKind.Param:
                if (sym.Type.Kind == HlslTypeKind.Sampler)
                    throw new ShaderConversionException("a texture is used as a value");
                return _ctx.Names.TryGetValue(sym, out var local) ? local : throw new ShaderConversionException($"'{n.Name}' is read before it is declared");
            case SymbolKind.Global:
            {
                var plan = PlanOf(sym);
                if (plan.Sampler)
                    throw new ShaderConversionException("a texture is used as a value");
                return Frame(plan.Read);
            }
            case SymbolKind.Builtin:
            {
                var b = HlslBuiltinValue.Find(sym.Name)!;
                if (b.StandIn != null)
                    throw new ShaderConversionException("a built-in texture is used as a value");
                return Frame(b.Expr);
            }
        }
        throw new ShaderConversionException($"'{n.Name}' cannot be read");
    }

    // the time vectors read one lane at a time, written as that lane instead of a whole vector and a pick
    private static readonly Dictionary<string, string[]> Lanes = new(StringComparer.Ordinal)
    {
        ["_Time"] = new[] { "(F.time / 20.0)", "F.time", "(F.time * 2.0)", "(F.time * 3.0)" },
        ["_SinTime"] = new[] { "sin(F.time / 8.0)", "sin(F.time / 4.0)", "sin(F.time / 2.0)", "sin(F.time)" },
        ["_CosTime"] = new[] { "cos(F.time / 8.0)", "cos(F.time / 4.0)", "cos(F.time / 2.0)", "cos(F.time)" },
    };

    private string Member(MemberExpr m)
    {
        if (m.Swizzle && m.Target is NameExpr { Symbol.Kind: SymbolKind.Builtin } bn && Lanes.TryGetValue(bn.Name, out var lanes))
        {
            var picks = m.Member.Select(ch => Frame(lanes["xyzwrgba".IndexOf(ch) % 4])).ToList();
            return picks.Count == 1 ? picks[0] : "vec" + picks.Count + "(" + string.Join(", ", picks) + ")";
        }
        var target = E(m.Target);
        var tt = m.Target.Type;
        if (m.Field != null)
            return Wrap(target) + "." + m.Field.EmitName;
        if (tt.IsScalar)
            return m.Member.Length == 1 ? target : HlslType.Vector(tt.Scalar, m.Member.Length).Glsl + "(" + target + ")";
        if (tt.IsVector)
            return Wrap(target) + "." + m.Member;
        if (tt.IsMatrix)
        {
            var elements = new List<string>();
            var rx = new Regex(@"_m([0-3])([0-3])|_([1-4])([1-4])");
            foreach (Match mm in rx.Matches(m.Member))
            {
                int r = mm.Groups[1].Success ? mm.Groups[1].Value[0] - '0' : mm.Groups[3].Value[0] - '1';
                int c = mm.Groups[1].Success ? mm.Groups[2].Value[0] - '0' : mm.Groups[4].Value[0] - '1';
                elements.Add(Wrap(target) + "[" + c + "][" + r + "]");
            }
            return elements.Count == 1 ? elements[0] : HlslType.Vector(HlslScalar.Float, elements.Count).Glsl + "(" + string.Join(", ", elements) + ")";
        }
        throw new ShaderConversionException($"'.{m.Member}' is read from a {tt}");
    }

    private string Index(IndexExpr ix)
    {
        var target = E(ix.Target);
        var index = E(ix.Index, ix.Index.Type.Scalar == HlslScalar.UInt ? HlslType.UInt : HlslType.Int);
        if (ix.Target.Type.IsMatrix)
        {
            var m = ix.Target.Type;
            var parts = Enumerable.Range(0, m.Cols).Select(c => Wrap(target) + "[" + c + "][" + index + "]");
            return HlslType.Vector(HlslScalar.Float, m.Cols).Glsl + "(" + string.Join(", ", parts) + ")";
        }
        return Wrap(target) + "[" + index + "]";
    }

    private string Unary(UnaryExpr u, HlslType? want)
    {
        var t = u.Operand.Type;
        switch (u.Op)
        {
            case "-":
            case "+":
            {
                var target = want != null && want.IsNumeric && t.IsScalar && want.IsScalar && t.Scalar != HlslScalar.Bool ? want : u.Type;
                var inner = E(u.Operand, target.IsNumeric ? target : null);
                if (target != u.Type)
                    u.Type = target;
                return u.Op == "-" ? "(-" + inner + ")" : inner;
            }
            case "!":
                if (t.IsScalar)
                    return "(!" + Cond(u.Operand) + ")";
                if (t.IsVector)
                    return t.Scalar == HlslScalar.Bool ? "not(" + E(u.Operand) + ")" : "equal(" + E(u.Operand) + ", " + Zero(t) + ")";
                throw new ShaderConversionException("'!' is used on a matrix");
            case "~":
                return "(~" + E(u.Operand) + ")";
            case "++":
            case "--":
                return u.Postfix ? "(" + E(u.Operand) + u.Op + ")" : "(" + u.Op + E(u.Operand) + ")";
        }
        throw new ShaderConversionException($"the operator '{u.Op}'");
    }

    private string Side(HlslExpr side, HlslType operand)
    {
        if (side.Type.IsScalar && !operand.IsScalar)
            return E(side, HlslType.OfScalar(operand.Scalar));
        return E(side, operand);
    }

    private string Binary(BinaryExpr b, HlslType? want)
    {
        var o = b.Operand;
        switch (b.Op)
        {
            case "&&":
            case "||":
                if (b.Left.Type.IsVector || b.Right.Type.IsVector)
                {
                    var w = b.Type.Rows;
                    var l = E(b.Left, HlslType.Vector(HlslScalar.Float, w));
                    var r = E(b.Right, HlslType.Vector(HlslScalar.Float, w));
                    var vz = HlslType.Vector(HlslScalar.Float, w);
                    return b.Op == "&&"
                        ? "notEqual(" + l + " * " + r + ", " + Zero(vz) + ")"
                        : "notEqual(abs(" + l + ") + abs(" + r + "), " + Zero(vz) + ")";
                }
                return "(" + Cond(b.Left) + " " + b.Op + " " + Cond(b.Right) + ")";
            case "==":
            case "!=":
            case "<":
            case ">":
            case "<=":
            case ">=":
            {
                if (o.IsScalar)
                    return "(" + E(b.Left, o) + " " + b.Op + " " + E(b.Right, o) + ")";
                if (o.IsMatrix)
                    throw new ShaderConversionException("matrices are compared");
                string fn = b.Op switch
                {
                    "==" => "equal",
                    "!=" => "notEqual",
                    "<" => "lessThan",
                    ">" => "greaterThan",
                    "<=" => "lessThanEqual",
                    _ => "greaterThanEqual",
                };
                return fn + "(" + E(b.Left, o) + ", " + E(b.Right, o) + ")";
            }
        }
        // arithmetic and bits. a float literal spot inside a float sum stays a float literal
        if (want != null && want.IsNumeric && want.Scalar == HlslScalar.Float && o.Scalar is HlslScalar.Int or HlslScalar.UInt
            && b.Op is "+" or "-" or "*" && !want.IsMatrix && _b.ConstInt(b) == null)
        {
            var widened = o.IsScalar ? HlslType.Float : o.WithScalar(HlslScalar.Float);
            if (want.IsScalar == o.IsScalar)
            {
                b.Operand = widened;
                b.Type = widened;
                o = widened;
            }
        }
        if (b.Op == "%" && o.Scalar == HlslScalar.Float)
        {
            var a = Side(b.Left, o);
            var d = Side(b.Right, o);
            return "(" + a + " - " + d + " * trunc(" + a + " / " + d + "))";
        }
        if (b.Op == "*" && b.Left.Type.IsMatrix && b.Right.Type.IsMatrix)
            return "matrixCompMult(" + E(b.Left, o) + ", " + E(b.Right, o) + ")";
        if (b.Left.Type.IsMatrix != b.Right.Type.IsMatrix && !(b.Left.Type.IsScalar || b.Right.Type.IsScalar))
            throw new ShaderConversionException("a matrix and a vector meet under an operator other than mul");
        return "(" + Side(b.Left, o) + " " + b.Op + " " + Side(b.Right, o) + ")";
    }

    private string Assign(AssignExpr a)
    {
        var tt = a.Target.Type;
        if (a.Target is IndexExpr { Target.Type.IsMatrix: true })
            throw new ShaderConversionException("a matrix row is written");
        if (a.Target is MemberExpr { Swizzle: true, Target.Type.IsMatrix: true })
            throw new ShaderConversionException("matrix elements are written by name");
        var target = E(a.Target);
        if (a.Op == "=")
            return target + " = " + E(a.Value, tt);
        string op = a.Op[..^1];
        if (op == "*" && tt.IsMatrix && a.Value.Type.IsMatrix)
            return target + " = matrixCompMult(" + target + ", " + E(a.Value, tt) + ")";
        if (op == "%" && tt.Scalar == HlslScalar.Float)
        {
            var v = a.Value.Type.IsScalar && !tt.IsScalar ? E(a.Value, HlslType.OfScalar(tt.Scalar)) : E(a.Value, tt);
            return target + " = " + target + " - " + v + " * trunc(" + target + " / " + v + ")";
        }
        var value = a.Value.Type.IsScalar && !tt.IsScalar && op is "+" or "-" or "*" or "/" ? E(a.Value, HlslType.OfScalar(tt.Scalar)) : E(a.Value, tt);
        return target + " " + a.Op + " " + value;
    }

    private string InitList(InitListExpr list, HlslType type)
    {
        if (type.Kind == HlslTypeKind.Array)
            return TypeText(type) + "(" + string.Join(", ", list.Items.Select(i => E(i, type.Element))) + ")";
        if (type.Kind == HlslTypeKind.Struct)
        {
            var fields = type.Struct!.Fields;
            var parts = new List<string>();
            for (int i = 0; i < fields.Count; i++)
                parts.Add(i < list.Items.Count ? E(list.Items[i], fields[i].Type) : Zero(fields[i].Type));
            return type.Struct.EmitName + "(" + string.Join(", ", parts) + ")";
        }
        var scalar = HlslType.OfScalar(type.Scalar == HlslScalar.None ? HlslScalar.Float : type.Scalar);
        var items = list.Items.Select(i => E(i, i.Type.IsScalar ? scalar : null)).ToList();
        if (type.IsScalar)
            return items.Count > 0 ? items[0] : Zero(type);
        return Construct(type, list.Items, items);
    }

    // CALLS

    private string Call(CallExpr c)
    {
        switch (c.Kind)
        {
            case CallKind.Constructor:
                return Constructor(c);
            case CallKind.User:
                return UserCall(c);
            case CallKind.Intrinsic:
                return Intrinsic(c);
            case CallKind.Method:
                return Method(c);
        }
        throw new ShaderConversionException($"'{c.Name}' could not be resolved");
    }

    private string Constructor(CallExpr c)
    {
        var type = c.Constructed!;
        if (c.Args.Count == 1)
            return E(c.Args[0], type);
        var scalar = HlslType.OfScalar(type.Scalar == HlslScalar.None ? HlslScalar.Float : type.Scalar);
        var parts = new List<string>();
        foreach (var a in c.Args)
        {
            if (a.Type.IsScalar)
                parts.Add(E(a, scalar));
            else if (a.Type.IsVector)
                parts.Add(E(a, a.Type.WithScalar(scalar.Scalar)));
            else
                throw new ShaderConversionException("a matrix is spread into a constructor");
        }
        return Construct(type, c.Args, parts);
    }

    // package matrices are written row by row and ours fill columns, so a constructed one is transposed
    private static string Construct(HlslType type, List<HlslExpr> args, List<string> parts)
    {
        if (type.IsVector)
            return type.Glsl + "(" + string.Join(", ", parts) + ")";
        if (type.IsMatrix)
        {
            var built = HlslType.Matrix(type.Cols, type.Rows).Glsl;
            // our matrices take whole columns, so loose numbers are grouped into the package's rows first
            if (args.Count == type.Rows * type.Cols && args.All(a => a.Type.IsScalar))
            {
                var rows = new List<string>();
                var row = HlslType.Vector(HlslScalar.Float, type.Cols).Glsl;
                for (int r = 0; r < type.Rows; r++)
                    rows.Add(row + "(" + string.Join(", ", parts.Skip(r * type.Cols).Take(type.Cols)) + ")");
                parts = rows;
            }
            return "transpose(" + built + "(" + string.Join(", ", parts) + "))";
        }
        return string.Join(", ", parts);
    }

    private SamplerRef ResolveSampler(HlslExpr e)
    {
        if (e is not NameExpr n || n.Symbol == null)
            throw new ShaderConversionException("a texture is reached through an expression");
        var sym = n.Symbol;
        switch (sym.Kind)
        {
            case SymbolKind.Builtin:
            {
                var b = HlslBuiltinValue.Find(sym.Name)!;
                if (b.Note != null)
                    Notes.Add(b.Note);
                if (b.FrameTextureHint != null)
                    return FrameSampler!(b.Name, b.FrameTextureHint);
                return new SamplerRef(null, b.StandIn ?? "vec4(0.0)", b.Type.Shape);
            }
            case SymbolKind.Global:
            {
                var plan = PlanOf(sym);
                if (plan.StandIn != null)
                    return new SamplerRef(null, plan.StandIn, sym.Type.Shape);
                return new SamplerRef(plan.Read, null, sym.Type.Shape, plan.FrameTexture);
            }
            case SymbolKind.Param:
                if (sym.Param != null && _ctx.Samplers.TryGetValue(sym.Param, out var r))
                    return r;
                break;
        }
        throw new ShaderConversionException("a texture is passed in a way this converter cannot follow");
    }

    private string UserCall(CallExpr c)
    {
        var f = c.Function!;
        var args = new List<string>();
        var samplers = new List<SamplerRef>();
        for (int i = 0; i < f.Params.Count; i++)
        {
            var p = f.Params[i];
            HlslExpr? arg = i < c.Args.Count ? c.Args[i] : p.Default;
            if (arg == null)
                throw new ShaderConversionException($"'{c.Name}' is missing a value");
            if (p.Type.Kind == HlslTypeKind.Sampler)
            {
                samplers.Add(ResolveSampler(arg));
                continue;
            }
            if (p.Type.Kind == HlslTypeKind.SamplerState)
                continue;
            if (i >= c.Args.Count && arg.Type.Kind == HlslTypeKind.Unknown)
                _b.BindExpr(arg, p.Type);
            if (p.Mode == ParamMode.In)
            {
                args.Add(E(arg, p.Type));
                continue;
            }
            var text = E(arg);
            if (!arg.Type.Equals(p.Type))
            {
                if (arg.Type.IsVector && p.Type.IsVector && arg.Type.Scalar == p.Type.Scalar && arg.Type.Rows > p.Type.Rows)
                    text = Wrap(text) + "." + "xyzw"[..p.Type.Rows];
                else if (arg.Type.IsVector && p.Type.IsScalar && arg.Type.Scalar == p.Type.Scalar)
                    text = Wrap(text) + ".x";
                else
                    throw new ShaderConversionException($"'{c.Name}' writes back into a {arg.Type} through a {p.Type}");
            }
            args.Add(text);
        }
        var name = Specialize(f, samplers);
        if (f.NeedsFrame)
            args.Add("lm_f");
        return name + "(" + string.Join(", ", args) + ")";
    }

    // our built-ins take a single number only in some places: step's edge, smoothstep's edges, clamp's bounds, the
    // second of min and max. every other argument is brought to the full type
    private string Args(CallExpr c, HlslType type, params int[] single)
    {
        var parts = new List<string>();
        for (int i = 0; i < c.Args.Count; i++)
        {
            var a = c.Args[i];
            parts.Add(a.Type.IsScalar && !type.IsScalar && single.Contains(i) ? E(a, HlslType.OfScalar(type.Scalar)) : E(a, type));
        }
        return string.Join(", ", parts);
    }

    private string Intrinsic(CallExpr c)
    {
        var i = c.Intrinsic!;
        var t = c.Constructed;
        switch (c.Name)
        {
            case "saturate":
            {
                var x = E(c.Args[0], t);
                return "clamp(" + x + ", " + Zero(HlslType.OfScalar(t!.Scalar)) + ", 1.0)";
            }
            case "rcp":
                return "(1.0 / " + Wrap(E(c.Args[0], t)) + ")";
            case "log10":
                return "(log(" + E(c.Args[0], t) + ") * 0.4342945)";
            case "fmod":
            {
                var a = E(c.Args[0], t);
                var d = E(c.Args[1], t);
                return "(" + a + " - " + Wrap(d) + " * trunc(" + a + " / " + Wrap(d) + "))";
            }
            case "mad":
                return "(" + Wrap(E(c.Args[0], t)) + " * " + Wrap(E(c.Args[1], t)) + " + " + Wrap(E(c.Args[2], t)) + ")";
            case "isfinite":
            {
                var x = E(c.Args[0], t);
                if (t!.IsScalar)
                    return "(!isnan(" + x + ") && !isinf(" + x + "))";
                return "not(" + "isinf(" + x + "))";
            }
            case "lerp":
            {
                // the weight may stay a single number, our mix takes that
                var w = c.Args[2].Type.IsScalar ? E(c.Args[2], HlslType.Float) : E(c.Args[2], t);
                return "mix(" + E(c.Args[0], t) + ", " + E(c.Args[1], t) + ", " + w + ")";
            }
            case "step":
                return "step(" + Args(c, t!, 0) + ")";
            case "smoothstep":
                return "smoothstep(" + Args(c, t!, 0, 1) + ")";
            case "clamp":
                return "clamp(" + Args(c, t!, 1, 2) + ")";
            case "min":
            case "max":
                return c.Name + "(" + Args(c, t!, 1) + ")";
            case "length":
            case "normalize":
                if (c.Args[0].Type.IsScalar && c.Name == "normalize")
                    return "sign(" + E(c.Args[0], HlslType.Float) + ")";
                return c.Name + "(" + E(c.Args[0], t) + ")";
            case "dot":
                if (t!.IsScalar)
                    return "(" + E(c.Args[0], t) + " * " + E(c.Args[1], t) + ")";
                return "dot(" + E(c.Args[0], t) + ", " + E(c.Args[1], t) + ")";
            case "cross":
            {
                var v3 = HlslType.Vector(HlslScalar.Float, 3);
                return "cross(" + E(c.Args[0], v3) + ", " + E(c.Args[1], v3) + ")";
            }
            case "refract":
                return "refract(" + E(c.Args[0], t) + ", " + E(c.Args[1], t) + ", " + E(c.Args[2], HlslType.Float) + ")";
            case "any":
            case "all":
            {
                var a = c.Args[0];
                if (a.Type.IsScalar)
                    return Cond(a);
                var text = E(a);
                if (a.Type.Scalar == HlslScalar.Bool)
                    return c.Name + "(" + text + ")";
                return c.Name + "(notEqual(" + text + ", " + Zero(a.Type) + "))";
            }
            case "transpose":
            case "determinant":
                if (!c.Args[0].Type.IsMatrix)
                    return c.Name == "transpose" ? E(c.Args[0]) : E(c.Args[0], HlslType.Float);
                return c.Name + "(" + E(c.Args[0]) + ")";
            case "asfloat":
            {
                var a = c.Args[0];
                return a.Type.Scalar switch
                {
                    HlslScalar.Int => "intBitsToFloat(" + E(a) + ")",
                    HlslScalar.UInt => "uintBitsToFloat(" + E(a) + ")",
                    _ => E(a, c.Type),
                };
            }
            case "asint":
                return c.Args[0].Type.Scalar == HlslScalar.Float ? "floatBitsToInt(" + E(c.Args[0]) + ")" : E(c.Args[0], c.Type);
            case "asuint":
                return c.Args[0].Type.Scalar == HlslScalar.Float ? "floatBitsToUint(" + E(c.Args[0]) + ")" : E(c.Args[0], c.Type);
            case "countbits":
            case "firstbithigh":
            case "firstbitlow":
            case "reversebits":
            {
                var a = E(c.Args[0], c.Type);
                var r = i.Glsl + "(" + a + ")";
                return c.Name == "reversebits" ? r : Convert(r, null, c.Type.WithScalar(HlslScalar.Int), c.Type);
            }
            case "f16tof32":
                return "unpackHalf2x16(" + E(c.Args[0], HlslType.UInt) + ").x";
            case "f32tof16":
                return "packHalf2x16(vec2(" + E(c.Args[0], HlslType.Float) + ", 0.0))";
            case "modf":
            {
                var ft = c.Args[0].Type.WithScalar(HlslScalar.Float);
                return "modf(" + E(c.Args[0], ft) + ", " + E(c.Args[1]) + ")";
            }
            case "mul":
                return Mul(c);
            case "clip":
            case "sincos":
                throw new ShaderConversionException($"'{c.Name}' is used inside an expression");
        }
        if (c.Name.StartsWith("tex", StringComparison.Ordinal) && i.Return == IntrinsicReturn.Vec4 && i.Args == IntrinsicArgs.Special)
            return TextureCall(c);
        if (i.Args is IntrinsicArgs.Float or IntrinsicArgs.Numeric)
            return i.Glsl + "(" + string.Join(", ", c.Args.Select(a => E(a, t))) + ")";
        throw new ShaderConversionException($"it calls '{c.Name}', which has no counterpart here");
    }

    private string Mul(CallExpr c)
    {
        var a = c.Args[0];
        var b = c.Args[1];
        var at = a.Type;
        var bt = b.Type;
        if (at.IsScalar || bt.IsScalar)
        {
            var common = c.Type;
            return "(" + E(a, at.IsScalar ? HlslType.Float : common) + " * " + E(b, bt.IsScalar ? HlslType.Float : common) + ")";
        }
        if (at.IsMatrix && bt.IsMatrix)
            return "(" + E(a) + " * " + E(b) + ")";
        if (at.IsMatrix && bt.IsVector)
            return "(" + E(a) + " * " + E(b, HlslType.Vector(HlslScalar.Float, at.Cols)) + ")";
        if (at.IsVector && bt.IsMatrix)
            return "(" + E(a, HlslType.Vector(HlslScalar.Float, bt.Rows)) + " * " + E(b) + ")";
        var w = System.Math.Min(at.Rows, bt.Rows);
        var vt = HlslType.Vector(HlslScalar.Float, w);
        return "dot(" + E(a, vt) + ", " + E(b, vt) + ")";
    }

    private static readonly HlslType V2 = HlslType.Vector(HlslScalar.Float, 2);
    private static readonly HlslType V3 = HlslType.Vector(HlslScalar.Float, 3);
    private static readonly HlslType V4 = HlslType.Vector(HlslScalar.Float, 4);

    private string Uv(HlslExpr e, bool frameTexture = false)
    {
        if (frameTexture)
            return E(e, V2);
        UsesUv = true;
        return "lm_uv(" + E(e, V2) + ")";
    }

    private string UvText(string v2, bool frameTexture = false)
    {
        if (frameTexture)
            return v2;
        UsesUv = true;
        return "lm_uv(" + v2 + ")";
    }

    private string Dv(HlslExpr e, bool frameTexture = false)
    {
        if (frameTexture)
            return E(e, V2);
        UsesDv = true;
        return "lm_dv(" + E(e, V2) + ")";
    }

    private void RequestFrameMipmaps(SamplerRef sampler, string? level = null)
    {
        if (!sampler.FrameTexture || level != null && float.TryParse(level, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value == 0f)
            return;
        FrameMipmaps?.Invoke(sampler.Uniform!);
    }

    // mesh textures need the V flip, camera coordinates are already in our projection so they dont - xlinka
    private string TextureCall(CallExpr c)
    {
        var s = ResolveSampler(c.Args[0]);
        if (s.StandIn != null)
            return s.StandIn;
        var tex = s.Uniform!;
        switch (c.Name)
        {
            case "tex2D":
                if (c.Args.Count == 4)
                {
                    RequestFrameMipmaps(s);
                    return "textureGrad(" + tex + ", " + Uv(c.Args[1], s.FrameTexture) + ", " + Dv(c.Args[2], s.FrameTexture) + ", " + Dv(c.Args[3], s.FrameTexture) + ")";
                }
                return "texture(" + tex + ", " + Uv(c.Args[1], s.FrameTexture) + ")";
            case "tex1D":
                return "texture(" + tex + ", vec2(" + E(c.Args[1], HlslType.Float) + ", 0.5))";
            case "tex2Dlod":
            case "tex2Dbias":
            {
                var (uv, w) = SplitFour(c.Args[1]);
                RequestFrameMipmaps(s, w);
                return (c.Name == "tex2Dlod" ? "textureLod(" : "texture(") + tex + ", " + UvText(uv, s.FrameTexture) + ", " + w + ")";
            }
            case "tex1Dlod":
            {
                var (uv, w) = SplitFour(c.Args[1]);
                return "textureLod(" + tex + ", vec2(" + Wrap(uv) + ".x, 0.5), " + w + ")";
            }
            case "tex2Dgrad":
                RequestFrameMipmaps(s);
                return "textureGrad(" + tex + ", " + Uv(c.Args[1], s.FrameTexture) + ", " + Dv(c.Args[2], s.FrameTexture) + ", " + Dv(c.Args[3], s.FrameTexture) + ")";
            case "tex2Dproj":
            {
                var p = E(c.Args[1], c.Args[1].Type.IsVector && c.Args[1].Type.Rows == 3 ? V3 : V4);
                var w = c.Args[1].Type.Rows == 3 ? ".z" : ".w";
                return "texture(" + tex + ", " + UvText(Wrap(p) + ".xy / " + Wrap(p) + w, s.FrameTexture) + ")";
            }
            case "tex2Dfetch":
                return "texelFetch(" + tex + ", ivec2(" + E(c.Args[1], V4) + ".xy), 0)";
            case "tex3D":
            case "texCUBE":
                if (c.Args.Count == 4)
                    return "textureGrad(" + tex + ", " + E(c.Args[1], V3) + ", " + E(c.Args[2], V3) + ", " + E(c.Args[3], V3) + ")";
                return "texture(" + tex + ", " + E(c.Args[1], V3) + ")";
            case "tex3Dlod":
            case "texCUBElod":
            case "tex3Dbias":
            case "texCUBEbias":
            {
                var p = E(c.Args[1], V4);
                return (c.Name.EndsWith("lod", StringComparison.Ordinal) ? "textureLod(" : "texture(") + tex + ", " + Wrap(p) + ".xyz, " + Wrap(p) + ".w)";
            }
            case "tex3Dgrad":
            case "texCUBEgrad":
                return "textureGrad(" + tex + ", " + E(c.Args[1], V3) + ", " + E(c.Args[2], V3) + ", " + E(c.Args[3], V3) + ")";
        }
        throw new ShaderConversionException($"'{c.Name}' has no counterpart here");
    }

    // float4(uv, 0, lod) is the usual spelling, take its parts so nothing gets read twice
    private (string Uv, string W) SplitFour(HlslExpr e)
    {
        if (e is CallExpr { Kind: CallKind.Constructor } ctor && ctor.Constructed is { IsVector: true, Rows: 4 })
        {
            var parts = new List<(HlslExpr Expr, int Width)>();
            foreach (var a in ctor.Args)
                parts.Add((a, a.Type.Width));
            if (parts.Count == 3 && parts[0].Width == 2 && parts[1].Width == 1 && parts[2].Width == 1)
                return (E(parts[0].Expr, V2), E(parts[2].Expr, HlslType.Float));
            if (parts.Count == 4 && parts.All(p => p.Width == 1))
                return ("vec2(" + E(parts[0].Expr, HlslType.Float) + ", " + E(parts[1].Expr, HlslType.Float) + ")", E(parts[3].Expr, HlslType.Float));
        }
        var p = E(e, V4);
        return (Wrap(p) + ".xy", Wrap(p) + ".w");
    }

    private string Method(CallExpr c)
    {
        var s = ResolveSampler(c.Object!);
        if (s.StandIn != null)
            return s.StandIn;
        var tex = s.Uniform!;
        bool cube = s.Shape is SamplerShape.Cube;
        bool volume = s.Shape is SamplerShape.Tex3D;
        string Coord(HlslExpr e) => cube || volume ? E(e, V3) : Uv(e, s.FrameTexture);
        switch (c.Name)
        {
            case "Sample":
                return "texture(" + tex + ", " + Coord(c.Args[1]) + ")";
            case "SampleBias":
            case "SampleLevel":
            {
                var level = E(c.Args[2], HlslType.Float);
                RequestFrameMipmaps(s, level);
                return (c.Name == "SampleLevel" ? "textureLod(" : "texture(") + tex + ", " + Coord(c.Args[1]) + ", " + level + ")";
            }
            case "SampleGrad":
                RequestFrameMipmaps(s);
                if (cube || volume)
                    return "textureGrad(" + tex + ", " + E(c.Args[1], V3) + ", " + E(c.Args[2], V3) + ", " + E(c.Args[3], V3) + ")";
                return "textureGrad(" + tex + ", " + Uv(c.Args[1], s.FrameTexture) + ", " + Dv(c.Args[2], s.FrameTexture) + ", " + Dv(c.Args[3], s.FrameTexture) + ")";
            case "Load":
            {
                var iv3 = HlslType.Vector(HlslScalar.Int, 3);
                var p = E(c.Args[0], c.Args[0].Type.IsVector && c.Args[0].Type.Rows >= 3 ? iv3 : HlslType.Vector(HlslScalar.Int, 2));
                var mip = c.Args[0].Type.Rows >= 3 ? Wrap(p) + ".z" : "0";
                var y = s.FrameTexture ? Wrap(p) + ".y" : "textureSize(" + tex + ", " + mip + ").y - 1 - " + Wrap(p) + ".y";
                return "texelFetch(" + tex + ", ivec2(" + Wrap(p) + ".x, " + y + "), " + mip + ")";
            }
        }
        throw new ShaderConversionException($"textures here have no '.{c.Name}()'");
    }

    // STATEMENTS

    private static void Indent(StringBuilder sb, int depth) => sb.Append('\t', depth);

    public void Statement(HlslStmt s, StringBuilder sb, int depth)
    {
        switch (s)
        {
            case HlslBlock b:
                // a lone semicolon, often all that is left of a macro
                if (b.Statements.Count == 0)
                    return;
                Indent(sb, depth);
                sb.Append("{\n");
                foreach (var st in b.Statements)
                    Statement(st, sb, depth + 1);
                Indent(sb, depth);
                sb.Append("}\n");
                return;
            case DeclStmt d:
                foreach (var decl in d.Declarators)
                {
                    var sym = decl.Symbol!;
                    string init = decl.Init == null ? "" : " = " + (decl.Init is InitListExpr list && sym.Type.Kind == HlslTypeKind.Array
                        ? "{" + string.Join(", ", list.Items.Select(item => E(item, sym.Type.Element))) + "}"
                        : E(decl.Init, sym.Type));
                    var name = Declare(sym);
                    Indent(sb, depth);
                    sb.Append(Declaration(sym.Type, name)).Append(init).Append(";\n");
                }
                return;
            case ExprStmt e:
                ExpressionStatement(e.Expr, sb, depth);
                return;
            case IfStmt i:
                Indent(sb, depth);
                sb.Append("if (").Append(Cond(i.Condition)).Append(")\n");
                Body(i.Then, sb, depth);
                if (i.Else != null)
                {
                    Indent(sb, depth);
                    sb.Append("else\n");
                    Body(i.Else, sb, depth);
                }
                return;
            case ForStmt f:
                For(f, sb, depth);
                return;
            case WhileStmt w:
                While(w, sb, depth);
                return;
            case ReturnStmt r:
                Indent(sb, depth);
                if (r.Value == null || _ctx.Function == null || _ctx.Function.ReturnType.Kind == HlslTypeKind.Void)
                    sb.Append("return;\n");
                else
                    sb.Append("return ").Append(E(r.Value, _ctx.Function.ReturnType)).Append(";\n");
                return;
            case JumpStmt j:
                Indent(sb, depth);
                if (j.Word == "discard")
                {
                    sb.Append("lm_f.kill = true;\n");
                    Indent(sb, depth);
                    var rt = _ctx.Function?.ReturnType ?? HlslType.Void;
                    sb.Append(rt.Kind == HlslTypeKind.Void ? "return;\n" : "return " + Zero(rt) + ";\n");
                }
                else
                    sb.Append(j.Word).Append(";\n");
                return;
            case SwitchStmt sw:
                Indent(sb, depth);
                sb.Append("switch (").Append(E(sw.Value, sw.Value.Type.Scalar == HlslScalar.UInt ? HlslType.UInt : HlslType.Int)).Append(")\n");
                Indent(sb, depth);
                sb.Append("{\n");
                foreach (var c in sw.Cases)
                {
                    foreach (var label in c.Labels)
                    {
                        Indent(sb, depth);
                        if (label == null)
                            sb.Append("default:\n");
                        else
                            sb.Append("case ").Append(_b.ConstInt(label)?.ToString(CultureInfo.InvariantCulture)
                                ?? throw new ShaderConversionException("a switch case is not a constant")).Append(":\n");
                    }
                    Indent(sb, depth + 1);
                    sb.Append("{\n");
                    foreach (var st in c.Body)
                        Statement(st, sb, depth + 2);
                    Indent(sb, depth + 1);
                    sb.Append("}\n");
                }
                Indent(sb, depth);
                sb.Append("}\n");
                return;
        }
        throw new ShaderConversionException("a statement of an unknown shape");
    }

    private void Body(HlslStmt s, StringBuilder sb, int depth)
    {
        if (s is HlslBlock { Statements.Count: > 0 })
            Statement(s, sb, depth);
        else
        {
            Indent(sb, depth);
            sb.Append("{\n");
            Statement(s, sb, depth + 1);
            Indent(sb, depth);
            sb.Append("}\n");
        }
    }

    private void ExpressionStatement(HlslExpr e, StringBuilder sb, int depth)
    {
        if (e is CommaExpr comma)
        {
            foreach (var item in comma.Items)
                ExpressionStatement(item, sb, depth);
            return;
        }
        if (e is CallExpr { Kind: CallKind.Intrinsic } call)
        {
            if (call.Name == "clip")
            {
                var a = call.Args[0];
                Indent(sb, depth);
                if (a.Type.IsScalar)
                    sb.Append("if (").Append(E(a, HlslType.Float)).Append(" < 0.0)\n");
                else
                    sb.Append("if (any(lessThan(").Append(E(a, a.Type.WithScalar(HlslScalar.Float))).Append(", ").Append(Zero(a.Type.WithScalar(HlslScalar.Float))).Append(")))\n");
                Indent(sb, depth);
                sb.Append("{\n");
                Indent(sb, depth + 1);
                sb.Append("lm_f.kill = true;\n");
                Indent(sb, depth);
                sb.Append("}\n");
                return;
            }
            if (call.Name == "sincos")
            {
                var x = E(call.Args[0], call.Args[1].Type.WithScalar(HlslScalar.Float));
                Indent(sb, depth);
                sb.Append(E(call.Args[1])).Append(" = sin(").Append(x).Append(");\n");
                Indent(sb, depth);
                sb.Append(E(call.Args[2])).Append(" = cos(").Append(x).Append(");\n");
                return;
            }
        }
        if (e is CallExpr { Kind: CallKind.Method, Name: "GetDimensions" } dims)
        {
            var s = ResolveSampler(dims.Object!);
            var size = s.Uniform != null ? "textureSize(" + s.Uniform + ", 0)" : "ivec2(1)";
            var outs = dims.Args;
            int first = outs.Count >= 3 ? 1 : 0;
            if (first < outs.Count)
            {
                Indent(sb, depth);
                sb.Append(E(outs[first])).Append(" = ").Append(Convert(size + ".x", null, HlslType.Int, outs[first].Type)).Append(";\n");
            }
            if (first + 1 < outs.Count)
            {
                Indent(sb, depth);
                sb.Append(E(outs[first + 1])).Append(" = ").Append(Convert(size + ".y", null, HlslType.Int, outs[first + 1].Type)).Append(";\n");
            }
            if (outs.Count >= 4)
            {
                Indent(sb, depth);
                sb.Append(E(outs[3])).Append(" = ").Append(Convert("1", null, HlslType.Int, outs[3].Type)).Append(";\n");
            }
            return;
        }
        var text = E(e);
        Indent(sb, depth);
        sb.Append(text.StartsWith("(") && text.EndsWith(")") && (e is UnaryExpr) ? text[1..^1] : text).Append(";\n");
    }

    // LOOPS
    // the sandbox only takes a for loop with a literal bound like i < 64, bloody pain, so anything else gets rewritten
    // into that shape with a break and the cap noted - xlinka

    private static long? Bound(ForStmt f, HlslBinder b, out string? counter)
    {
        counter = null;
        if (f.Condition is not BinaryExpr { Op: "<" or "<=" } cmp || cmp.Left is not NameExpr n)
            return null;
        if (b.ConstInt(cmp.Right) is not { } bound)
            return null;
        if (f.Increments.Count != 1)
            return null;
        bool step = f.Increments[0] switch
        {
            UnaryExpr { Op: "++", Operand: NameExpr u } => u.Name == n.Name,
            AssignExpr { Op: "+=", Target: NameExpr t, Value: LiteralExpr { Text: "1" } } => t.Name == n.Name,
            _ => false,
        };
        if (!step)
            return null;
        if (f.Init is DeclStmt { Declarators.Count: 1 } d && d.Declarators[0].Name == n.Name && d.Declarators[0].Init != null
            && b.ConstInt(d.Declarators[0].Init!) is { } start && d.Declarators[0].Symbol?.Type.Scalar is HlslScalar.Int or HlslScalar.UInt)
        {
            if (Writes(f.Body, n.Name))
                return null;
            counter = n.Name;
            return cmp.Op == "<=" ? bound + 1 - start : bound - start;
        }
        return null;
    }

    private static bool Writes(HlslStmt s, string name)
    {
        bool found = false;
        void Visit(HlslExpr? e)
        {
            switch (e)
            {
                case AssignExpr { Target: NameExpr t } when t.Name == name:
                    found = true;
                    break;
                case UnaryExpr { Op: "++" or "--", Operand: NameExpr u } when u.Name == name:
                    found = true;
                    break;
            }
            if (e == null || found)
                return;
            foreach (var child in Children(e))
                Visit(child);
        }
        void Walk(HlslStmt st)
        {
            switch (st)
            {
                case HlslBlock b: foreach (var x in b.Statements) Walk(x); break;
                case ExprStmt es: Visit(es.Expr); break;
                case DeclStmt d: foreach (var x in d.Declarators) Visit(x.Init); break;
                case IfStmt i: Visit(i.Condition); Walk(i.Then); if (i.Else != null) Walk(i.Else); break;
                case ForStmt f: if (f.Init != null) Walk(f.Init); Visit(f.Condition); foreach (var x in f.Increments) Visit(x); Walk(f.Body); break;
                case WhileStmt w: Visit(w.Condition); Walk(w.Body); break;
                case ReturnStmt r: Visit(r.Value); break;
                case SwitchStmt sw: foreach (var c in sw.Cases) foreach (var x in c.Body) Walk(x); break;
            }
        }
        Walk(s);
        return found;
    }

    private static IEnumerable<HlslExpr> Children(HlslExpr e)
    {
        switch (e)
        {
            case MemberExpr m: yield return m.Target; break;
            case IndexExpr i: yield return i.Target; yield return i.Index; break;
            case CallExpr c: if (c.Object != null) yield return c.Object; foreach (var a in c.Args) yield return a; break;
            case CastExpr c: yield return c.Operand; break;
            case UnaryExpr u: yield return u.Operand; break;
            case BinaryExpr b: yield return b.Left; yield return b.Right; break;
            case AssignExpr a: yield return a.Target; yield return a.Value; break;
            case TernaryExpr t: yield return t.Condition; yield return t.Then; yield return t.Else; break;
            case InitListExpr l: foreach (var x in l.Items) yield return x; break;
            case CommaExpr c: foreach (var x in c.Items) yield return x; break;
        }
    }

    // how far a loop condition can run: a constant, or a material value with a slider
    private long? ConditionCap(HlslExpr? cond)
    {
        switch (cond)
        {
            case BinaryExpr { Op: "&&" } both:
            {
                var a = ConditionCap(both.Left);
                var b = ConditionCap(both.Right);
                return a == null ? b : b == null ? a : System.Math.Min(a.Value, b.Value);
            }
            case BinaryExpr { Op: "<" or "<=" } cmp:
            {
                long extra = cmp.Op == "<=" ? 1 : 0;
                if (_b.ConstInt(cmp.Right) is { } n)
                    return n + extra;
                var limit = cmp.Right is CastExpr cast ? cast.Operand : cmp.Right is CallExpr { Kind: CallKind.Constructor, Args.Count: 1 } c ? c.Args[0] : cmp.Right;
                if (limit is NameExpr { Symbol.Kind: SymbolKind.Global } name && RangeMax?.Invoke(name.Name) is { } max)
                    return (long)System.Math.Ceiling(max) + extra;
                return null;
            }
        }
        return null;
    }

    private long Cap(long wanted, long ceiling)
    {
        long room = System.Math.Max(1, ShaderSourceValidator.MaxNestedLoopProduct / _ctx.LoopProduct);
        return System.Math.Max(1, System.Math.Min(System.Math.Min(wanted, ceiling), System.Math.Min(room, ShaderSourceValidator.MaxLoopBound)));
    }

    private void For(ForStmt f, StringBuilder sb, int depth)
    {
        var bound = Bound(f, _b, out var counter);
        if (bound is { } n && counter != null)
        {
            long cap = Cap(n, ShaderSourceValidator.MaxLoopBound);
            if (cap < n)
                Notes.Add("a loop runs fewer times than it asks for, to fit the sandbox");
            var d = (DeclStmt)f.Init!;
            var decl = d.Declarators[0];
            var start = _b.ConstInt(decl.Init!)!.Value;
            Indent(sb, depth);
            sb.Append("{\n");
            var name = Declare(decl.Symbol!);
            Indent(sb, depth + 1);
            var scalar = decl.Symbol!.Type.Scalar == HlslScalar.UInt ? "uint" : "int";
            var startText = start.ToString(CultureInfo.InvariantCulture) + (scalar == "uint" ? "u" : "");
            var endText = (start + cap).ToString(CultureInfo.InvariantCulture) + (scalar == "uint" ? "u" : "");
            sb.Append("for (").Append(scalar).Append(' ').Append(name).Append(" = ").Append(startText).Append("; ")
                .Append(name).Append(" < ").Append(endText).Append("; ").Append(name).Append("++)\n");
            _ctx.LoopProduct *= cap;
            Body(f.Body, sb, depth + 1);
            _ctx.LoopProduct /= cap;
            Indent(sb, depth);
            sb.Append("}\n");
            return;
        }
        // the general shape: keep the program's own counter, add a literal-bound one that breaks out
        long general = Cap(ConditionCap(f.Condition) ?? 64, 256);
        Notes.Add("a loop without a fixed count is capped to fit the sandbox");
        Indent(sb, depth);
        sb.Append("{\n");
        if (f.Init != null)
            Statement(f.Init, sb, depth + 1);
        var guard = Temp("lm_k");
        Indent(sb, depth + 1);
        sb.Append("for (int ").Append(guard).Append(" = 0; ").Append(guard).Append(" < ").Append(general).Append("; ").Append(guard).Append("++)\n");
        Indent(sb, depth + 1);
        sb.Append("{\n");
        if (f.Increments.Count > 0)
        {
            Indent(sb, depth + 2);
            sb.Append("if (").Append(guard).Append(" > 0)\n");
            Indent(sb, depth + 2);
            sb.Append("{\n");
            foreach (var inc in f.Increments)
                ExpressionStatement(inc, sb, depth + 3);
            Indent(sb, depth + 2);
            sb.Append("}\n");
        }
        if (f.Condition != null)
        {
            Indent(sb, depth + 2);
            sb.Append("if (!").Append(Wrap(Cond(f.Condition))).Append(")\n");
            Indent(sb, depth + 2);
            sb.Append("{\n");
            Indent(sb, depth + 3);
            sb.Append("break;\n");
            Indent(sb, depth + 2);
            sb.Append("}\n");
        }
        _ctx.LoopProduct *= general;
        Statement(f.Body is HlslBlock ? f.Body : new HlslBlock { Statements = { f.Body } }, sb, depth + 2);
        _ctx.LoopProduct /= general;
        Indent(sb, depth + 1);
        sb.Append("}\n");
        Indent(sb, depth);
        sb.Append("}\n");
    }

    private void While(WhileStmt w, StringBuilder sb, int depth)
    {
        long cap = Cap(ConditionCap(w.Condition) ?? 128, 256);
        Notes.Add("a loop without a fixed count is capped to fit the sandbox");
        var guard = Temp("lm_k");
        Indent(sb, depth);
        sb.Append("for (int ").Append(guard).Append(" = 0; ").Append(guard).Append(" < ").Append(cap).Append("; ").Append(guard).Append("++)\n");
        Indent(sb, depth);
        sb.Append("{\n");
        if (!w.DoWhile)
        {
            Indent(sb, depth + 1);
            sb.Append("if (!").Append(Wrap(Cond(w.Condition))).Append(")\n");
            Indent(sb, depth + 1);
            sb.Append("{\n");
            Indent(sb, depth + 2);
            sb.Append("break;\n");
            Indent(sb, depth + 1);
            sb.Append("}\n");
        }
        _ctx.LoopProduct *= cap;
        Statement(w.Body is HlslBlock ? w.Body : new HlslBlock { Statements = { w.Body } }, sb, depth + 1);
        _ctx.LoopProduct /= cap;
        if (w.DoWhile)
        {
            Indent(sb, depth + 1);
            sb.Append("if (!").Append(Wrap(Cond(w.Condition))).Append(")\n");
            Indent(sb, depth + 1);
            sb.Append("{\n");
            Indent(sb, depth + 2);
            sb.Append("break;\n");
            Indent(sb, depth + 1);
            sb.Append("}\n");
        }
        Indent(sb, depth);
        sb.Append("}\n");
    }

    // a constant global: literals, constructors and other constants only, anything else is written out where read
    public bool IsConstant(HlslExpr e)
    {
        switch (e)
        {
            case LiteralExpr:
                return true;
            case UnaryExpr { Op: "-" or "+" } u:
                return IsConstant(u.Operand);
            case BinaryExpr b when b.Op is "+" or "-" or "*" or "/":
                return IsConstant(b.Left) && IsConstant(b.Right) && !(b.Left.Type.IsMatrix && b.Right.Type.IsMatrix);
            case CallExpr { Kind: CallKind.Constructor } c:
                return c.Args.All(IsConstant);
            case CastExpr c:
                return IsConstant(c.Operand);
            case InitListExpr l:
                return l.Items.All(IsConstant);
            case NameExpr { Symbol: { Kind: SymbolKind.Global, Const: true } } n:
                return n.Symbol.Global?.Init != null && IsConstant(n.Symbol.Global.Init);
        }
        return false;
    }

    // a constant's declaration, written outside any function
    public string ConstantDeclaration(HlslSymbol sym, string name)
    {
        var g = sym.Global!;
        var ctx = new FunctionContext { Stage = true };
        Push(ctx);
        try
        {
            string init = g.Init is InitListExpr list && sym.Type.Kind == HlslTypeKind.Array
                ? "{" + string.Join(", ", list.Items.Select(item => E(item, sym.Type.Element))) + "}"
                : E(g.Init!, sym.Type);
            return "const " + Declaration(sym.Type, name) + " = " + init + ";";
        }
        finally
        {
            Pop();
        }
    }

    // a constant that cannot stand at the top is written out at each read
    public string InlineConstant(HlslSymbol sym) => "(" + E(sym.Global!.Init!, sym.Type) + ")";
}
