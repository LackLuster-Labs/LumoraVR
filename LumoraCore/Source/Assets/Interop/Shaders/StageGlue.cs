// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Shaders;

internal sealed class StageGlue
{
    private readonly PackageShaderConverter _c;
    private readonly HlslBinder _b;
    private readonly ShaderMaterialInput _mat;
    private readonly ShaderConversion _result;
    private readonly HashSet<string> _grabTextures;
    private GodotShaderWriter _w = null!;
    private readonly List<string> _uniforms = new();
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _extraTiling = new(StringComparer.Ordinal);

    private static readonly HlslType V2 = HlslType.Vector(HlslScalar.Float, 2);
    private static readonly HlslType V3 = HlslType.Vector(HlslScalar.Float, 3);
    private static readonly HlslType V4 = HlslType.Vector(HlslScalar.Float, 4);

    public StageGlue(PackageShaderConverter converter, HlslBinder binder, ShaderMaterialInput mat, ShaderConversion result, IEnumerable<string> grabTextures)
    {
        _c = converter;
        _b = binder;
        _mat = mat;
        _result = result;
        _grabTextures = new HashSet<string>(grabTextures, StringComparer.Ordinal);
    }

    private readonly HashSet<string> _stageNames = new(StringComparer.Ordinal);

    // a stage function's own names, clear of every name declared at file scope
    private string Local(string name)
    {
        var n = name;
        for (int k = 1; _taken.Contains(n) || !_stageNames.Add(n); k++)
            n = name + "_" + k;
        return n;
    }

    private void CreateWriter()
    {
        foreach (var g in _b.UsedGlobals)
            _taken.Add(g.Name);
        _taken.UnionWith(new[] { "lm_Frame", "lm_f", "lm_uv", "lm_dv" });
        _w = new GodotShaderWriter(_b, Plan, _taken)
        {
            RangeMax = name => _c.Property(name) is { Kind: PackagePropertyKind.Range } p && p.Max > p.Min ? System.Math.Max(p.Max, _mat.Floats.TryGetValue(name, out var v) ? v : p.Max) : null,
            FrameSampler = FrameSampler,
            FrameMipmaps = RequireFrameMipmaps,
        };
    }

    // UNIFORMS

    private string UniformName(string name)
    {
        if (GodotShaderWriter.Reserved.Contains(name) || name.StartsWith("gl_", StringComparison.Ordinal) || name.StartsWith("lm_", StringComparison.Ordinal))
        {
            var n = GodotShaderWriter.Unique(name + "_p", _taken);
            return n;
        }
        _taken.Add(name);
        return name;
    }

    private GlobalPlan Plan(HlslSymbol sym)
    {
        var g = sym.Global!;
        var type = sym.Type;
        var name = sym.Name;
        if (type.Kind == HlslTypeKind.SamplerState)
            return new GlobalPlan { Read = "0" };
        if (g.Groupshared)
            throw new ShaderConversionException("it shares memory between threads like a compute program");
        if (g.Static || sym.Const)
        {
            if (sym.Written)
                throw new ShaderConversionException($"it keeps '{name}' as state between functions, which our language cannot");
            if (g.Init == null)
                return new GlobalPlan { Read = GodotShaderWriter.Zero(type) };
            if (_w.IsConstant(g.Init))
            {
                var cname = UniformName(name);
                return new GlobalPlan { Read = cname, Declaration = _w.ConstantDeclaration(sym, cname) };
            }
            if (type.Kind == HlslTypeKind.Array)
                throw new ShaderConversionException($"the list '{name}' is filled at run time");
            return new GlobalPlan { Read = _w.InlineConstant(sym) };
        }
        if (sym.Written)
            throw new ShaderConversionException($"it writes the material value '{name}'");
        var prop = _c.Property(name);
        if (type.Kind == HlslTypeKind.Sampler)
            return SamplerPlan(name, type, prop);
        if (name.EndsWith("_ST", StringComparison.Ordinal) && type.IsVector && type.Rows == 4)
        {
            var baseName = name[..^3];
            if (_c.Property(baseName) is { IsTexture: true } || _mat.Textures.ContainsKey(baseName) || _b.GlobalNamed(baseName) != null)
            {
                var u = UniformName(name);
                _uniforms.Add($"uniform vec4 {u} = vec4(1.0, 1.0, 0.0, 0.0);");
                _result.Uniforms.Add(new ConvertedUniform { Uniform = u, Property = baseName, TilingOf = true });
                return new GlobalPlan { Read = u };
            }
        }
        if (name.EndsWith("_TexelSize", StringComparison.Ordinal) && type.IsVector && type.Rows == 4)
        {
            var baseName = name[..^"_TexelSize".Length];
            var sampler = SamplerUniformFor(baseName);
            if (sampler != null)
                return new GlobalPlan { Read = $"vec4(1.0 / vec2(textureSize({sampler}, 0)), vec2(textureSize({sampler}, 0)))" };
            return new GlobalPlan { Read = "vec4(0.0009765625, 0.0009765625, 1024.0, 1024.0)" };
        }
        if (name.EndsWith("_HDR", StringComparison.Ordinal) && type.IsVector && type.Rows == 4)
            return new GlobalPlan { Read = "vec4(1.0, 1.0, 0.0, 0.0)" };
        if (type.Kind == HlslTypeKind.Array || type.IsMatrix || type.Kind == HlslTypeKind.Struct)
        {
            _result.Notes.Add($"'{name}' is filled by a script at run time and here it stays zero");
            if (type.Kind == HlslTypeKind.Array)
            {
                var cname = UniformName(name);
                var zeros = string.Join(", ", Enumerable.Repeat(GodotShaderWriter.Zero(type.Element!), type.Length));
                return new GlobalPlan { Read = cname, Declaration = "const " + GodotShaderWriter.Declaration(type, cname) + " = {" + zeros + "};" };
            }
            return new GlobalPlan { Read = GodotShaderWriter.Zero(type) };
        }
        bool saved = _mat.Floats.ContainsKey(name) || _mat.Colors.ContainsKey(name);
        if (prop == null && !saved)
        {
            // an unmasked canvas clips to everywhere, zero would clip the whole surface away
            if (name == "_ClipRect" && type.IsVector && type.Rows == 4)
                return new GlobalPlan { Read = "vec4(-32767.0, -32767.0, 32767.0, 32767.0)" };
            _result.Notes.Add($"'{name}' has no saved value, a script sets it at run time and here it stays zero");
            return new GlobalPlan { Read = GodotShaderWriter.Zero(type) };
        }
        return ValuePlan(name, type, prop);
    }

    private GlobalPlan ValuePlan(string name, HlslType type, PackageShaderProperty? prop)
    {
        var u = UniformName(name);
        _result.Uniforms.Add(new ConvertedUniform { Uniform = u, Property = name });
        bool color = prop?.Kind == PackagePropertyKind.Color || prop == null && _mat.Colors.ContainsKey(name) && type.IsVector && type.Rows >= 3;
        var def = prop?.Default ?? new float[] { 0f, 0f, 0f, 0f };
        if (color && type.IsVector && type.Scalar == HlslScalar.Float)
        {
            _uniforms.Add($"uniform vec4 {u} : source_color = vec4({F(def[0])}, {F(def[1])}, {F(def[2])}, {F(def[3])});");
            return new GlobalPlan { Read = type.Rows == 4 ? u : u + "." + "xyzw"[..type.Rows] };
        }
        if (type.IsScalar)
        {
            string hint = prop is { Kind: PackagePropertyKind.Range } && prop.Max > prop.Min
                ? type.Scalar == HlslScalar.Int ? $" : hint_range({(int)prop.Min}, {(int)prop.Max})" : $" : hint_range({F(prop.Min)}, {F(prop.Max)})"
                : "";
            switch (type.Scalar)
            {
                case HlslScalar.Int:
                    _uniforms.Add($"uniform int {u}{hint} = {((int)def[0]).ToString(CultureInfo.InvariantCulture)};");
                    break;
                case HlslScalar.UInt:
                    // our material values have no unsigned kind, a whole number carries it
                    _uniforms.Add($"uniform int {u} = {((int)System.Math.Max(0f, def[0])).ToString(CultureInfo.InvariantCulture)};");
                    return new GlobalPlan { Read = "uint(" + u + ")" };
                case HlslScalar.Bool:
                    _uniforms.Add($"uniform bool {u} = {(def[0] >= 0.5f ? "true" : "false")};");
                    break;
                default:
                    _uniforms.Add($"uniform float {u}{hint} = {F(def[0])};");
                    break;
            }
            return new GlobalPlan { Read = u };
        }
        if (type.IsVector)
        {
            if (type.Scalar != HlslScalar.Float)
            {
                _uniforms.Add($"uniform {type.Glsl} {u};");
                return new GlobalPlan { Read = u };
            }
            var parts = string.Join(", ", def.Take(type.Rows).Select(F));
            _uniforms.Add($"uniform {type.Glsl} {u} = {type.Glsl}({parts});");
            return new GlobalPlan { Read = u };
        }
        throw new ShaderConversionException($"the material value '{name}' is a {type}");
    }

    private static string F(float v) => GodotShaderWriter.FloatLit(v);

    private string? SamplerUniformFor(string baseName)
    {
        if (HlslBuiltinValue.Find(baseName)?.FrameTextureHint is { } frameHint)
            return FrameSamplerPlan(baseName, frameHint).Read;
        if (_grabTextures.Contains(baseName))
            return FrameSamplerPlan(baseName, "hint_screen_texture").Read;
        var sym = _b.GlobalNamed(baseName);
        if (sym != null && sym.Global != null)
        {
            if (sym.Type.Kind == HlslTypeKind.Unknown)
                sym.Type = _b.Resolve(sym.Global.TypeRef, sym.Global.Dims);
            if (sym.Type.Kind == HlslTypeKind.Sampler)
            {
                var plan = _w.PlanOf(sym);
                return plan.StandIn == null ? plan.Read : null;
            }
        }
        if (_c.Property(baseName) is { Kind: PackagePropertyKind.Texture2D } prop)
            return SamplerPlan(baseName, HlslType.Sampler(SamplerShape.Tex2D), prop).Read;
        return null;
    }

    private readonly Dictionary<string, GlobalPlan> _samplerPlans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GlobalPlan> _frameSamplers = new(StringComparer.Ordinal);
    private bool _screenMipmaps;

    private void RequireFrameMipmaps(string uniform)
    {
        if (_frameSamplers.TryGetValue("hint_screen_texture", out var plan) && plan.Read == uniform)
            _screenMipmaps = true;
    }

    private SamplerRef FrameSampler(string name, string hint)
    {
        var plan = FrameSamplerPlan(name, hint);
        return new SamplerRef(plan.Read, null, SamplerShape.Tex2D, true);
    }

    private GlobalPlan FrameSamplerPlan(string name, string hint)
    {
        if (hint == "last_camera_depth")
            throw new ShaderConversionException("it reads the previous camera's depth, which is not available to this view");
        if (hint == "packed_depth_normals")
            throw new ShaderConversionException("it reads packed camera depth and normals, which have a different layout here");
        if (_frameSamplers.TryGetValue(hint, out var known))
            return known;
        var uniform = UniformName(hint == "hint_depth_texture" ? "lm_scene_depth" : "lm_scene_color");
        var plan = new GlobalPlan { Read = uniform, Sampler = true, FrameTexture = true };
        _frameSamplers.Add(hint, plan);
        _result.Notes.Add("scene textures contain the opaque scene; transparent surfaces draw afterward");
        return plan;
    }

    private GlobalPlan SamplerPlan(string name, HlslType type, PackageShaderProperty? prop)
    {
        if (_samplerPlans.TryGetValue(name, out var known))
            return known;
        if (HlslBuiltinValue.Find(name)?.FrameTextureHint is { } frameHint)
            return FrameSamplerPlan(name, frameHint);
        if (_grabTextures.Contains(name))
            return FrameSamplerPlan(name, "hint_screen_texture");
        GlobalPlan plan;
        if (type.Shape == SamplerShape.Cube || prop?.Kind == PackagePropertyKind.Cube)
        {
            _result.Notes.Add("cubemaps read a flat sky colour");
            plan = new GlobalPlan { StandIn = "vec4(0.32, 0.34, 0.37, 1.0)", Sampler = true };
        }
        else if (type.Shape == SamplerShape.Tex3D || prop?.Kind == PackagePropertyKind.Texture3D)
        {
            _result.Notes.Add("volume textures read a flat grey");
            plan = new GlobalPlan { StandIn = "vec4(0.5)", Sampler = true };
        }
        else if (type.Shape == SamplerShape.Tex2DArray || prop?.Kind == PackagePropertyKind.TextureArray)
            throw new ShaderConversionException("it reads texture arrays, which materials here cannot hold");
        else
        {
            var u = UniformName(name);
            var hints = new List<string>();
            _mat.Textures.TryGetValue(name, out var tex);
            bool normal = prop != null && (prop.Has("Normal") || prop.TextureDefault.Equals("bump", StringComparison.OrdinalIgnoreCase)) || tex is { Bound: true, Normal: true };
            if (normal)
                hints.Add("hint_normal");
            else
            {
                if (tex is not { Bound: true, Linear: true })
                    hints.Add("source_color");
                var def = prop?.TextureDefault.ToLowerInvariant() ?? "white";
                hints.Add(def switch { "black" => "hint_default_black", "" => "hint_default_white", _ => "hint_default_white" });
            }
            bool mips = tex?.Mipmaps ?? true;
            int filter = tex?.Filter ?? 1;
            hints.Add(filter == 0 ? mips ? "filter_nearest_mipmap" : "filter_nearest" : mips ? "filter_linear_mipmap" : "filter_linear");
            hints.Add(tex is { ClampU: true, ClampV: true } ? "repeat_disable" : "repeat_enable");
            _uniforms.Add($"uniform sampler2D {u} : {string.Join(", ", hints)};");
            _result.Uniforms.Add(new ConvertedUniform { Uniform = u, Property = name, Sampler = true });
            plan = new GlobalPlan { Read = u, Sampler = true };
        }
        _samplerPlans[name] = plan;
        return plan;
    }

    // a texture slot's tiling the program never declares, the surface uv inputs still read it
    private string Tiling(string texture)
    {
        var sym = _b.GlobalNamed(texture + "_ST");
        if (sym?.Global != null)
        {
            if (sym.Type.Kind == HlslTypeKind.Unknown)
                sym.Type = _b.Resolve(sym.Global.TypeRef, sym.Global.Dims);
            if (sym.Type.IsVector && sym.Type.Rows == 4)
                return _w.PlanOf(sym).Read;
        }
        if (_extraTiling.TryGetValue(texture, out var known))
            return known;
        var u = UniformName(texture + "_ST");
        _uniforms.Add($"uniform vec4 {u} = vec4(1.0, 1.0, 0.0, 0.0);");
        _result.Uniforms.Add(new ConvertedUniform { Uniform = u, Property = texture, TilingOf = true });
        _extraTiling[texture] = u;
        return u;
    }

    // FRAME

    private bool NeedsFrame => _b.Bound.Any(f => f.NeedsFrame);

    private List<string> FrameMembers()
    {
        var used = new HashSet<string>(_b.FrameMembers, StringComparer.Ordinal);
        if (_b.Kills.Count > 0)
            used.Add("kill");
        return HlslBuiltinValue.Frame.Where(m => used.Contains(m.Name)).Select(m => m.Name).ToList();
    }

    private void FillFrame(StringBuilder sb, bool vertex)
    {
        if (!NeedsFrame)
            return;
        sb.Append("\tlm_Frame lm_f;\n");
        foreach (var name in FrameMembers())
        {
            var m = HlslBuiltinValue.Frame.First(x => x.Name == name);
            sb.Append("\tlm_f.").Append(name).Append(" = ").Append(vertex ? m.Vertex : m.Fragment).Append(";\n");
        }
    }

    private string FrameStruct()
    {
        if (!NeedsFrame)
            return "";
        var sb = new StringBuilder("struct lm_Frame\n{\n");
        var members = FrameMembers();
        if (members.Count == 0)
            members.Add("kill");
        foreach (var name in members)
        {
            var m = HlslBuiltinValue.Frame.First(x => x.Name == name);
            sb.Append('\t').Append(m.Type).Append(' ').Append(name).Append(";\n");
        }
        sb.Append("};\n");
        return sb.ToString();
    }

    // STRUCTS

    private string Structs()
    {
        var sb = new StringBuilder();
        var done = new HashSet<HlslStruct>();
        void Emit(HlslStruct s)
        {
            if (!done.Add(s))
                return;
            foreach (var f in s.Fields)
            {
                var t = f.Type;
                while (t.Kind == HlslTypeKind.Array)
                    t = t.Element!;
                if (t.Kind == HlslTypeKind.Struct)
                    Emit(t.Struct!);
            }
            sb.Append("struct ").Append(s.EmitName).Append("\n{\n");
            foreach (var f in s.Fields)
                sb.Append('\t').Append(GodotShaderWriter.Declaration(f.Type, f.EmitName)).Append(";\n");
            sb.Append("};\n");
        }
        foreach (var s in _b.Program.Structs)
            if (_b.UsedStructs.Contains(s))
                Emit(s);
        return sb.ToString();
    }

    // SEMANTICS

    private static string Key(string? semantic, string name)
    {
        if (string.IsNullOrEmpty(semantic))
            return "N_" + name;
        var s = semantic.ToUpperInvariant();
        if (s.StartsWith("SV_", StringComparison.Ordinal))
            s = s[3..];
        if (s is "POSITION0" or "POSITIONT")
            s = "POSITION";
        if (s == "TARGET")
            s = "TARGET0";
        if (s == "COLOR")
            s = "COLOR0";
        if (s == "TEXCOORD")
            s = "TEXCOORD0";
        if (s is "ISFRONTFACE")
            s = "VFACE";
        return s;
    }

    private (string Text, HlslType Type)? VertexInput(string key)
    {
        switch (key)
        {
            case "POSITION":
                return ("vec4(VERTEX, 1.0)", V4);
            case "NORMAL":
            case "NORMAL0":
                return ("NORMAL", V3);
            case "TANGENT":
            case "TANGENT0":
                return ("vec4(TANGENT, (dot(cross(NORMAL, TANGENT), BINORMAL) < 0.0 ? -1.0 : 1.0))", V4);
            case "BINORMAL":
            case "BINORMAL0":
                return ("BINORMAL", V3);
            case "TEXCOORD0":
                _w.UsesUv = true;
                return ("vec4(lm_uv(UV), 0.0, 0.0)", V4);
            case "TEXCOORD1":
                _w.UsesUv = true;
                return ("vec4(lm_uv(UV2), 0.0, 0.0)", V4);
            case "TEXCOORD2":
                _w.UsesUv = true;
                return ("vec4(lm_uv(CUSTOM1.xy), 0.0, 0.0)", V4);
            case "TEXCOORD3":
                _w.UsesUv = true;
                return ("vec4(lm_uv(CUSTOM1.zw), 0.0, 0.0)", V4);
            case "COLOR0":
                return ("COLOR", V4);
            case "VERTEXID":
                return ("VERTEX_ID", HlslType.Int);
            case "INSTANCEID":
                return ("INSTANCE_ID", HlslType.Int);
        }
        if (key.StartsWith("TEXCOORD", StringComparison.Ordinal))
            _result.Notes.Add("uv sets past the fourth read zero");
        return null;
    }

    private void FillInput(StringBuilder sb, string local, HlslType type, string? semantic, string name)
    {
        if (type.Kind == HlslTypeKind.Struct)
        {
            sb.Append('\t').Append(type.Glsl).Append(' ').Append(local).Append(" = ").Append(GodotShaderWriter.Zero(type)).Append(";\n");
            foreach (var f in type.Struct!.Fields)
            {
                if (VertexInput(Key(f.Semantic, f.Name)) is not { } input || !f.Type.IsNumeric)
                    continue;
                sb.Append('\t').Append(local).Append('.').Append(f.EmitName).Append(" = ").Append(_w.Convert(input.Text, null, input.Type, f.Type)).Append(";\n");
            }
            return;
        }
        var value = VertexInput(Key(semantic, name)) is { } v && type.IsNumeric ? _w.Convert(v.Text, null, v.Type, type) : GodotShaderWriter.Zero(type);
        sb.Append('\t').Append(GodotShaderWriter.Declaration(type, local)).Append(" = ").Append(value).Append(";\n");
    }

    private static void Outputs(HlslType type, string? semantic, string name, string access, List<(string Key, HlslType Type, string Text)> into)
    {
        if (type.Kind == HlslTypeKind.Struct)
        {
            foreach (var f in type.Struct!.Fields)
            {
                if (f.Type.Kind == HlslTypeKind.Struct)
                    throw new ShaderConversionException("a struct passed between stages holds another struct");
                into.Add((Key(f.Semantic, f.Name), f.Type, access + "." + f.EmitName));
            }
            return;
        }
        if (type.Kind != HlslTypeKind.Void)
            into.Add((Key(semantic, name), type, access));
    }

    private static string VaryingName(string key) => "lm_v_" + new string(key.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

    private static string VaryingType(HlslType t)
    {
        if (t.Kind == HlslTypeKind.Array || t.Kind == HlslTypeKind.Struct || t.Scalar == HlslScalar.Bool)
            throw new ShaderConversionException($"a {t} is passed between stages");
        return (t.Scalar is HlslScalar.Int or HlslScalar.UInt ? "flat " : "") + t.Glsl;
    }

    // VERTEX AND FRAGMENT

    public string VertexFragment(string vertName, string fragName, PackageShaderState state, string lightMode)
    {
        var vert = _b.Entry(vertName) ?? throw new ShaderConversionException($"its vertex function '{vertName}' is missing");
        var frag = _b.Entry(fragName) ?? throw new ShaderConversionException($"its fragment function '{fragName}' is missing");
        _b.BindFunction(vert);
        _b.BindFunction(frag);
        _b.Settle();
        if (_b.Reachable(vert).Any(f => _b.Derivatives.Contains(f)))
            throw new ShaderConversionException("its vertex stage reads screen derivatives");
        CreateWriter();
        var rs = _c.ResolveState(state, _mat, _result);

        // emit the fragment stage first to determine required vertex outputs - xlinka
        var fragOut = new StringBuilder();
        FillFrame(fragOut, vertex: false);
        var fragNeeds = new List<(string Key, HlslType Type, string Target)>();
        var fragArgs = new List<string>();
        var colorOut = (Text: (string?)null, Type: HlslType.Unknown);
        string? depthOut = null;
        var fragBody = new StringBuilder();
        foreach (var p in frag.Params)
        {
            if (p.Type.Kind is HlslTypeKind.Sampler or HlslTypeKind.SamplerState)
                throw new ShaderConversionException("its fragment function takes a texture as input");
            var local = Local("lm_" + (p.Mode == ParamMode.Out ? "out" : "in"));
            if (p.Mode == ParamMode.Out)
            {
                fragBody.Append('\t').Append(GodotShaderWriter.Declaration(p.Type, local)).Append(" = ").Append(GodotShaderWriter.Zero(p.Type)).Append(";\n");
                var outs = new List<(string Key, HlslType Type, string Text)>();
                Outputs(p.Type, p.Semantic, p.Name, local, outs);
                foreach (var o in outs)
                {
                    if (o.Key is "TARGET0" or "COLOR0" or "COLOR")
                        colorOut = (o.Text, o.Type);
                    else if (o.Key == "DEPTH")
                        depthOut = o.Text;
                }
                fragArgs.Add(local);
                continue;
            }
            if (p.Type.Kind == HlslTypeKind.Struct)
            {
                fragBody.Append('\t').Append(p.Type.Glsl).Append(' ').Append(local).Append(" = ").Append(GodotShaderWriter.Zero(p.Type)).Append(";\n");
                foreach (var f in p.Type.Struct!.Fields)
                    fragNeeds.Add((Key(f.Semantic, f.Name), f.Type, local + "." + f.EmitName));
            }
            else
            {
                fragBody.Append('\t').Append(GodotShaderWriter.Declaration(p.Type, local)).Append(" = ").Append(GodotShaderWriter.Zero(p.Type)).Append(";\n");
                fragNeeds.Add((Key(p.Semantic, p.Name), p.Type, local));
            }
            fragArgs.Add(local);
        }

        // vertex: inputs by semantic, then the package's function, then its outputs
        var vtx = new StringBuilder();
        var vertexOutputs = new List<(string Key, HlslType Type, string Text)>();
        var vertArgs = new List<string>();
        var vertBody = new StringBuilder();
        var fragCall = _w.StageCall(frag, fragArgs);
        FillFrame(vtx, vertex: true);
        foreach (var p in vert.Params)
        {
            if (p.Type.Kind is HlslTypeKind.Sampler or HlslTypeKind.SamplerState)
                throw new ShaderConversionException("its vertex function takes a texture as input");
            var local = Local("lm_" + (p.Mode == ParamMode.Out ? "out" : "in"));
            if (p.Mode == ParamMode.Out)
            {
                vertBody.Append('\t').Append(GodotShaderWriter.Declaration(p.Type, local)).Append(" = ").Append(GodotShaderWriter.Zero(p.Type)).Append(";\n");
                Outputs(p.Type, p.Semantic, p.Name, local, vertexOutputs);
            }
            else
                FillInput(vertBody, local, p.Type, p.Semantic, p.Name);
            vertArgs.Add(local);
        }
        var vertCall = _w.StageCall(vert, vertArgs);
        if (vert.ReturnType.Kind != HlslTypeKind.Void)
        {
            var ret = Local("lm_o");
            vertBody.Append('\t').Append(GodotShaderWriter.Declaration(vert.ReturnType, ret)).Append(" = ").Append(vertCall).Append(";\n");
            Outputs(vert.ReturnType, vert.Semantic, "return", ret, vertexOutputs);
        }
        else
            vertBody.Append('\t').Append(vertCall).Append(";\n");

        var position = vertexOutputs.FirstOrDefault(o => o.Key == "POSITION");
        if (position.Text == null)
            throw new ShaderConversionException("its vertex stage writes no position");
        vertBody.Append("\tPOSITION = ").Append(_w.Convert(position.Text, null, position.Type, V4)).Append(";\n");

        var varyings = new List<string>();
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var need in fragNeeds)
        {
            string value;
            switch (need.Key)
            {
                case "POSITION":
                case "VPOS":
                    value = _w.Convert("FRAGCOORD", null, V4, need.Type);
                    break;
                case "VFACE":
                    value = need.Type.Scalar == HlslScalar.Bool ? "FRONT_FACING" : _w.Convert("(FRONT_FACING ? 1.0 : -1.0)", null, HlslType.Float, need.Type);
                    break;
                case "PRIMITIVEID":
                case "SAMPLEINDEX":
                case "COVERAGE":
                    value = GodotShaderWriter.Zero(need.Type);
                    break;
                default:
                    {
                        var source = vertexOutputs.FirstOrDefault(o => o.Key == need.Key);
                        if (source.Text == null)
                        {
                            _result.Notes.Add("the fragment stage reads a value the vertex stage never writes");
                            value = GodotShaderWriter.Zero(need.Type);
                            break;
                        }
                        var vname = VaryingName(need.Key);
                        if (written.Add(vname))
                        {
                            varyings.Add("varying " + VaryingType(source.Type) + " " + vname + ";");
                            vertBody.Append('\t').Append(vname).Append(" = ").Append(source.Text).Append(";\n");
                        }
                        value = _w.Convert(vname, null, source.Type, need.Type);
                        break;
                    }
            }
            fragBody.Append('\t').Append(need.Target).Append(" = ").Append(value).Append(";\n");
        }
        if (varyings.Count > 16)
            throw new ShaderConversionException("it passes more values between stages than our renderer has room for");

        if (frag.ReturnType.Kind != HlslTypeKind.Void)
        {
            var ret = Local("lm_c");
            fragBody.Append('\t').Append(GodotShaderWriter.Declaration(frag.ReturnType, ret)).Append(" = ").Append(fragCall).Append(";\n");
            var outs = new List<(string Key, HlslType Type, string Text)>();
            Outputs(frag.ReturnType, frag.Semantic, "return", ret, outs);
            foreach (var o in outs)
            {
                if (o.Key is "TARGET0" or "COLOR0" or "N_return" && colorOut.Text == null)
                    colorOut = (o.Text, o.Type);
                else if (o.Key == "DEPTH")
                    depthOut = o.Text;
            }
        }
        else
            fragBody.Append('\t').Append(fragCall).Append(";\n");
        if (colorOut.Text == null)
        {
            throw new ShaderConversionException(depthOut != null
                ? "it writes only depth, which needs an opaque colour-masked pass"
                : "its fragment stage writes no colour or depth");
        }

        if (_b.Kills.Count > 0)
            fragBody.Append("\tif (lm_f.kill)\n\t{\n\t\tdiscard;\n\t}\n");
        var color = _w.Convert(colorOut.Text, null, colorOut.Type, V4);
        WriteColor(fragBody, rs, color);
        if (depthOut != null)
            fragBody.Append("\tDEPTH = ").Append(depthOut).Append(";\n");

        if (_b.Notes.Count > 0 || _w.Notes.Count > 0)
            foreach (var n in _b.Notes.Concat(_w.Notes))
                _result.Notes.Add(n);
        if (lightMode.Equals("ForwardBase", StringComparison.OrdinalIgnoreCase) && _b.Notes.Contains("the main light is a fixed light from above"))
            _result.Notes.Add("its own lighting is drawn without our lights");

        rs.ReadsScene = _frameSamplers.Count > 0;
        var modes = PackageShaderConverter.RenderModes(rs, unshaded: true, Array.Empty<string>());
        return Assemble(modes, rs, varyings, vtx.Append(vertBody).ToString(), fragOut.Append(fragBody).ToString());
    }

    private void WriteColor(StringBuilder sb, PackageShaderConverter.RenderState rs, string color)
    {
        var c = Local("lm_rgba");
        sb.Append("\tvec4 ").Append(c).Append(" = ").Append(color).Append(";\n");
        if (rs.ColorOff)
        {
            sb.Append("\tALBEDO = vec3(0.0);\n\tALPHA = 0.0;\n");
            _result.Notes.Add("it only draws into depth, so it shows nothing");
            return;
        }
        switch (rs.Blend)
        {
            case PackageShaderConverter.Blending.Multiply2X:
                sb.Append("\tALBEDO = ").Append(c).Append(".rgb * 2.0;\n\tALPHA = 1.0;\n");
                break;
            case PackageShaderConverter.Blending.Multiply:
            case PackageShaderConverter.Blending.AddWhole:
                sb.Append("\tALBEDO = ").Append(c).Append(".rgb;\n\tALPHA = 1.0;\n");
                break;
            case PackageShaderConverter.Blending.Opaque:
                sb.Append("\tALBEDO = ").Append(c).Append(".rgb;\n");
                // a stencil read only gets tested in the alpha pass, writing ALPHA is what puts it there
                if (rs.StencilRead)
                    sb.Append("\tALPHA = 1.0;\n");
                break;
            default:
                sb.Append("\tALBEDO = ").Append(c).Append(".rgb;\n\tALPHA = ").Append(c).Append(".a;\n");
                break;
        }
    }

    private string Assemble(List<string> modes, PackageShaderConverter.RenderState rs, List<string> varyings, string vertex, string fragment)
    {
        var functions = _w.Functions();
        var sb = new StringBuilder();
        sb.Append("shader_type spatial;\n");
        if (modes.Count > 0)
            sb.Append("render_mode ").Append(string.Join(", ", modes)).Append(";\n");
        if (rs.Stencil != null)
            sb.Append(rs.Stencil).Append('\n');
        sb.Append('\n');
        foreach (var (hint, plan) in _frameSamplers)
        {
            var filter = hint == "hint_depth_texture" ? "filter_nearest" : _screenMipmaps ? "filter_linear_mipmap" : "filter_linear";
            sb.Append("uniform sampler2D ").Append(plan.Read).Append(" : ").Append(hint).Append(", ").Append(filter).Append(", repeat_disable;\n");
        }
        foreach (var u in _uniforms)
            sb.Append(u).Append('\n');
        var consts = _w.GlobalDeclarations().ToList();
        if (consts.Count > 0)
        {
            sb.Append('\n');
            foreach (var c in consts)
                sb.Append(c).Append('\n');
        }
        sb.Append('\n').Append(FrameStruct()).Append(Structs());
        if (varyings.Count > 0)
        {
            sb.Append('\n');
            foreach (var v in varyings)
                sb.Append(v).Append('\n');
        }
        sb.Append('\n');
        if (_w.UsesUv)
            sb.Append("vec2 lm_uv(vec2 uv)\n{\n\treturn vec2(uv.x, 1.0 - uv.y);\n}\n\n");
        if (_w.UsesDv)
            sb.Append("vec2 lm_dv(vec2 d)\n{\n\treturn vec2(d.x, -d.y);\n}\n\n");
        sb.Append(functions);
        sb.Append("void vertex()\n{\n").Append(vertex).Append("}\n\n");
        sb.Append("void fragment()\n{\n");
        if (rs.ZTest == 1)
            sb.Append("\tdiscard;\n");
        sb.Append(fragment).Append("}\n");
        return sb.ToString();
    }

    // SURFACE PROGRAMS

    private static bool WritesMember(HlslBinder b, HlslFunction root, string member)
    {
        foreach (var f in b.Reachable(root))
            if (f.Body != null && Walk(f.Body, member))
                return true;
        return false;
    }

    private static bool Walk(HlslStmt s, string member)
    {
        switch (s)
        {
            case HlslBlock b:
                return b.Statements.Any(x => Walk(x, member));
            case ExprStmt e:
                return Expr(e.Expr, member);
            case DeclStmt d:
                return d.Declarators.Any(x => x.Init != null && Expr(x.Init, member));
            case IfStmt i:
                return Expr(i.Condition, member) || Walk(i.Then, member) || (i.Else != null && Walk(i.Else, member));
            case ForStmt f:
                return (f.Init != null && Walk(f.Init, member)) || Walk(f.Body, member);
            case WhileStmt w:
                return Walk(w.Body, member);
            case SwitchStmt sw:
                return sw.Cases.Any(c => c.Body.Any(x => Walk(x, member)));
        }
        return false;
    }

    private static bool Expr(HlslExpr e, string member)
    {
        switch (e)
        {
            case AssignExpr a:
                return (a.Target is MemberExpr { Member: var m } && m == member) || Expr(a.Value, member);
            case CommaExpr c:
                return c.Items.Any(x => Expr(x, member));
            case TernaryExpr t:
                return Expr(t.Then, member) || Expr(t.Else, member);
        }
        return false;
    }

    public string Surface(string pragma, PackageShaderState state)
    {
        // the pragma comes back as tokens, "vertex : vert" goes back to one word
        var words = pragma.Replace(" : ", ":").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var surfName = words[1];
        var model = words.Length > 2 ? words[2] : "Lambert";
        var options = words.Skip(3).ToList();
        string? Option(string prefix) => options.FirstOrDefault(o => o.StartsWith(prefix, StringComparison.Ordinal)) is { } o ? o[prefix.Length..] : null;

        var surf = _b.Entry(surfName) ?? throw new ShaderConversionException($"its surface function '{surfName}' is missing");
        _b.BindFunction(surf);
        HlslFunction? vert = null;
        if (Option("vertex:") is { } vertName)
        {
            vert = _b.Entry(vertName) ?? throw new ShaderConversionException($"its vertex function '{vertName}' is missing");
            _b.BindFunction(vert);
        }
        if (Option("finalcolor:") != null)
            _result.Notes.Add("its final colour step is left out");
        if (Option("tessellate:") != null || options.Contains("tessphong"))
            _result.Notes.Add("its tessellation is left out, the surface keeps its own shape");
        if (surf.Params.Count < 2 || surf.Params[0].Type.Kind != HlslTypeKind.Struct || surf.Params[1].Type.Kind != HlslTypeKind.Struct)
            throw new ShaderConversionException("its surface function does not take an input and an output");
        var inputType = surf.Params[0].Type;
        var outputType = surf.Params[1].Type;

        bool builtinModel = model is "Standard" or "StandardSpecular" or "Lambert" or "BlinnPhong";
        HlslFunction? lighting = null;
        if (!builtinModel)
        {
            var candidates = _b.Overloads("Lighting" + model).Where(f => f.Body != null).ToList();
            lighting = candidates.FirstOrDefault(f => f.Params.Count > 0 && f.Params[0].TypeRef.Name == outputType.Struct!.Name) ?? candidates.FirstOrDefault();
            if (lighting == null)
                throw new ShaderConversionException($"it lights with 'Lighting{model}', which is not in the program");
            _b.BindFunction(lighting);
        }
        _b.Settle();
        if (vert != null && _b.Reachable(vert).Any(f => _b.Derivatives.Contains(f)))
            throw new ShaderConversionException("its vertex function reads screen derivatives");
        CreateWriter();

        var rs = _c.ResolveState(state, _mat, _result);
        bool blended = false, cutout = false;
        string? cutoffProperty = Option("alphatest:");
        if (!state.Commands.ContainsKey("Blend"))
        {
            if (options.Any(o => o == "alpha" || o.StartsWith("alpha:", StringComparison.Ordinal)))
            {
                rs.Blend = Option("alpha:") == "premul" ? PackageShaderConverter.Blending.Premultiplied : PackageShaderConverter.Blending.Mix;
                if (!state.Commands.ContainsKey("ZWrite"))
                    rs.ZWrite = false;
            }
            if (Option("decal:") is { } decal)
            {
                rs.Blend = decal == "add" ? PackageShaderConverter.Blending.AddWhole : PackageShaderConverter.Blending.Mix;
                rs.ZWrite = false;
            }
        }
        blended = rs.Blend != PackageShaderConverter.Blending.Opaque;
        cutout = cutoffProperty != null && !blended;
        bool writesNormal = WritesMember(_b, surf, "Normal");
        bool unshaded = lighting != null;
        var extra = new List<string>();
        if (model is "Lambert" or "BlinnPhong")
            extra.Add("diffuse_lambert");
        if (model == "Lambert")
            extra.Add("specular_disabled");
        if (options.Contains("nofog"))
            extra.Add("fog_disabled");
        if (model == "StandardSpecular")
            _result.Notes.Add("its specular colour is drawn with our metal and shine");
        if (model == "BlinnPhong")
            _result.Notes.Add("its highlights are drawn with our shine");
        if (lighting != null)
            _result.Notes.Add("its own lighting runs under a fixed light");

        // which input members are filled how
        var varyings = new List<string>();
        var vertBody = new StringBuilder();
        var fragBody = new StringBuilder();
        var vtx = new StringBuilder();
        var frg = new StringBuilder();
        FillFrame(vtx, vertex: true);
        string? appdata = null;
        string? vertOut = null;
        if (vert != null)
        {
            var p0 = vert.Params[0];
            appdata = Local("lm_v");
            FillInput(vertBody, appdata, p0.Type, p0.Semantic, p0.Name);
            var args = new List<string> { appdata };
            if (vert.Params.Count > 1)
            {
                vertOut = Local("lm_o");
                vertBody.Append('\t').Append(vert.Params[1].Type.Glsl).Append(' ').Append(vertOut).Append(" = ").Append(GodotShaderWriter.Zero(vert.Params[1].Type)).Append(";\n");
                args.Add(vertOut);
            }
            vertBody.Append('\t').Append(_w.StageCall(vert, args)).Append(";\n");
            if (p0.Type.Kind == HlslTypeKind.Struct)
            {
                foreach (var f in p0.Type.Struct!.Fields)
                {
                    var k = Key(f.Semantic, f.Name);
                    var access = appdata + "." + f.EmitName;
                    if (k == "POSITION")
                        vertBody.Append("\tVERTEX = ").Append(_w.Convert(access, null, f.Type, V3)).Append(";\n");
                    else if (k is "NORMAL" or "NORMAL0")
                        vertBody.Append("\tNORMAL = ").Append(_w.Convert(access, null, f.Type, V3)).Append(";\n");
                    else if (k is "TANGENT" or "TANGENT0")
                        vertBody.Append("\tTANGENT = ").Append(_w.Convert(access, null, f.Type, V3)).Append(";\n");
                    else if (k == "COLOR0")
                        vertBody.Append("\tCOLOR = ").Append(_w.Convert(access, null, f.Type, V4)).Append(";\n");
                }
            }
        }
        string TexcoordSet(int set)
        {
            if (appdata != null && vert!.Params[0].Type.Kind == HlslTypeKind.Struct)
            {
                var f = vert.Params[0].Type.Struct!.Fields.FirstOrDefault(x => Key(x.Semantic, x.Name) == "TEXCOORD" + set);
                if (f != null)
                    return _w.Convert(appdata + "." + f.EmitName, null, f.Type, V2);
            }
            _w.UsesUv = true;
            return set switch { 0 => "lm_uv(UV)", 1 => "lm_uv(UV2)", 2 => "lm_uv(CUSTOM1.xy)", _ => "lm_uv(CUSTOM1.zw)" };
        }
        FillFrame(frg, vertex: false);
        var input = Local("lm_in");
        var output = Local("lm_s");
        fragBody.Append('\t').Append(inputType.Glsl).Append(' ').Append(input).Append(" = ").Append(GodotShaderWriter.Zero(inputType)).Append(";\n");
        const string worldPos = "(INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz";
        const string worldNormal = "normalize(mat3(INV_VIEW_MATRIX) * NORMAL)";
        const string viewWorld = "normalize(CAMERA_POSITION_WORLD - (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz)";
        foreach (var f in inputType.Struct!.Fields)
        {
            var target = input + "." + f.EmitName;
            string? value = null;
            var name = f.Name;
            int set = name.StartsWith("uv_", StringComparison.Ordinal) ? 0
                : name.StartsWith("uv2_", StringComparison.Ordinal) ? 1
                : name.StartsWith("uv3_", StringComparison.Ordinal) ? 2
                : name.StartsWith("uv4_", StringComparison.Ordinal) ? 3 : -1;
            if (set >= 0 && f.Type.IsNumeric)
            {
                var texture = name[(set == 0 ? 2 : 3)..];
                var tiling = Tiling(texture);
                var vname = VaryingName("uv_" + set + "_" + texture);
                varyings.Add("varying vec2 " + vname + ";");
                vertBody.Append('\t').Append(vname).Append(" = ").Append(TexcoordSet(set)).Append(" * ").Append(tiling).Append(".xy + ").Append(tiling).Append(".zw;\n");
                value = _w.Convert(vname, null, V2, f.Type);
            }
            else if (Key(f.Semantic, f.Name) == "COLOR0" && f.Semantic != null)
                value = _w.Convert("COLOR", null, V4, f.Type);
            else if (Key(f.Semantic, f.Name) == "VFACE")
                value = _w.Convert("(FRONT_FACING ? 1.0 : -1.0)", null, HlslType.Float, f.Type);
            else
            {
                switch (name)
                {
                    case "worldPos":
                        value = _w.Convert(worldPos, null, V3, f.Type);
                        break;
                    case "worldNormal":
                        value = _w.Convert(worldNormal, null, V3, f.Type);
                        break;
                    case "worldRefl":
                        value = _w.Convert("reflect(-" + viewWorld + ", " + worldNormal + ")", null, V3, f.Type);
                        break;
                    case "viewDir":
                        value = writesNormal
                            ? _w.Convert("(vec3(dot(" + viewWorld + ", mat3(INV_VIEW_MATRIX) * TANGENT), dot(" + viewWorld + ", mat3(INV_VIEW_MATRIX) * BINORMAL), dot(" + viewWorld + ", " + worldNormal + ")))", null, V3, f.Type)
                            : _w.Convert(viewWorld, null, V3, f.Type);
                        break;
                    case "screenPos":
                        {
                            var clip = Local("lm_screen_clip");
                            fragBody.Append("\tvec4 ").Append(clip).Append(" = PROJECTION_MATRIX * vec4(VERTEX, 1.0);\n");
                            value = _w.Convert("vec4(SCREEN_UV * " + clip + ".w, " + clip + ".zw)", null, V4, f.Type);
                            break;
                        }
                    default:
                        if (vertOut != null && f.Type.IsNumeric)
                        {
                            var vname = VaryingName("in_" + f.Name);
                            varyings.Add("varying " + VaryingType(f.Type) + " " + vname + ";");
                            vertBody.Append('\t').Append(vname).Append(" = ").Append(vertOut).Append('.').Append(f.EmitName).Append(";\n");
                            value = vname;
                        }
                        break;
                }
            }
            if (value != null)
                fragBody.Append('\t').Append(target).Append(" = ").Append(value).Append(";\n");
        }
        if (varyings.Count > 16)
            throw new ShaderConversionException("it passes more values between stages than our renderer has room for");

        fragBody.Append('\t').Append(outputType.Glsl).Append(' ').Append(output).Append(" = ").Append(GodotShaderWriter.Zero(outputType)).Append(";\n");
        var o = outputType.Struct!;
        string? Field(string n) => o.Field(n) is { } f ? output + "." + f.EmitName : null;
        if (Field("Normal") is { } normalField)
            fragBody.Append('\t').Append(normalField).Append(" = ").Append(writesNormal ? "vec3(0.0, 0.0, 1.0)" : worldNormal).Append(";\n");
        if (Field("Occlusion") is { } occlusionField)
            fragBody.Append('\t').Append(occlusionField).Append(" = 1.0;\n");
        fragBody.Append('\t').Append(_w.StageCall(surf, new List<string> { input, output })).Append(";\n");
        if (_b.Kills.Count > 0)
            fragBody.Append("\tif (lm_f.kill)\n\t{\n\t\tdiscard;\n\t}\n");

        string? alpha = Field("Alpha");
        if (lighting != null)
            LightWithOwnFunction(fragBody, lighting, output, outputType, writesNormal, blended, cutout, cutoffProperty, alpha, viewWorld, worldNormal);
        else
        {
            if (Field("Albedo") is { } albedo)
                fragBody.Append("\tALBEDO = ").Append(albedo).Append(";\n");
            if (Field("Emission") is { } emission)
                fragBody.Append("\tEMISSION = ").Append(emission).Append(";\n");
            switch (model)
            {
                case "Standard":
                    if (Field("Metallic") is { } metallic)
                        fragBody.Append("\tMETALLIC = ").Append(metallic).Append(";\n");
                    if (Field("Smoothness") is { } smooth)
                        fragBody.Append("\tROUGHNESS = clamp(1.0 - ").Append(smooth).Append(", 0.0, 1.0);\n");
                    break;
                case "StandardSpecular":
                    fragBody.Append("\tMETALLIC = 0.0;\n");
                    if (Field("Specular") is { } spec && o.Field("Specular")!.Type.IsVector)
                        fragBody.Append("\tSPECULAR = clamp(max(max(").Append(spec).Append(".r, ").Append(spec).Append(".g), ").Append(spec).Append(".b) / 0.08, 0.0, 1.0);\n");
                    if (Field("Smoothness") is { } smooth2)
                        fragBody.Append("\tROUGHNESS = clamp(1.0 - ").Append(smooth2).Append(", 0.0, 1.0);\n");
                    break;
                case "Lambert":
                    fragBody.Append("\tROUGHNESS = 1.0;\n");
                    break;
                case "BlinnPhong":
                    if (Field("Specular") is { } shine && o.Field("Specular")!.Type.IsScalar)
                        fragBody.Append("\tROUGHNESS = clamp(sqrt(2.0 / (").Append(shine).Append(" * 128.0 + 2.0)), 0.0, 1.0);\n");
                    if (Field("Gloss") is { } gloss && o.Field("Gloss")!.Type.IsScalar)
                        fragBody.Append("\tSPECULAR = clamp(").Append(gloss).Append(", 0.0, 1.0) * 0.5;\n");
                    break;
            }
            if (Field("Occlusion") is { } occlusion)
                fragBody.Append("\tAO = ").Append(occlusion).Append(";\n");
            if (writesNormal && Field("Normal") is { } normal)
                fragBody.Append("\tNORMAL_MAP = normalize(").Append(normal).Append(") * 0.5 + 0.5;\n");
            if (alpha != null && (blended || cutout))
                fragBody.Append("\tALPHA = ").Append(alpha).Append(";\n");
            if (cutout)
                fragBody.Append("\tALPHA_SCISSOR_THRESHOLD = ").Append(Cutoff(cutoffProperty!)).Append(";\n");
        }
        // a stencil read only gets tested in the alpha pass, writing ALPHA is what puts an opaque pass there - xlinka
        if (rs.StencilRead && !blended && !cutout)
            fragBody.Append("\tALPHA = 1.0;\n");

        foreach (var n in _b.Notes.Concat(_w.Notes))
            _result.Notes.Add(n);
        rs.ReadsScene = _frameSamplers.Count > 0;
        var modes = PackageShaderConverter.RenderModes(rs, unshaded, extra);
        return Assemble(modes, rs, varyings, vtx.Append(vertBody).ToString(), frg.Append(fragBody).ToString());
    }

    private string Cutoff(string property)
    {
        var sym = _b.GlobalNamed(property);
        if (sym?.Global != null)
        {
            if (sym.Type.Kind == HlslTypeKind.Unknown)
                sym.Type = _b.Resolve(sym.Global.TypeRef, sym.Global.Dims);
            if (sym.Type.IsScalar)
                return _w.Convert(_w.PlanOf(sym).Read, null, sym.Type, HlslType.Float);
        }
        if (_c.Property(property) is { } prop)
            return ValuePlan(property, HlslType.Float, prop).Read;
        return "0.5";
    }

    // a lighting function of the package's own, run once against the fixed light and drawn as it comes out
    private void LightWithOwnFunction(StringBuilder sb, HlslFunction lighting, string output, HlslType outputType, bool writesNormal, bool blended,
        bool cutout, string? cutoffProperty, string? alpha, string viewWorld, string worldNormal)
    {
        var o = outputType.Struct!;
        if (writesNormal && o.Field("Normal") is { } nf)
        {
            var n = output + "." + nf.EmitName;
            sb.Append('\t').Append(n).Append(" = normalize(mat3(INV_VIEW_MATRIX) * TANGENT * ").Append(n).Append(".x + mat3(INV_VIEW_MATRIX) * BINORMAL * ")
                .Append(n).Append(".y + mat3(INV_VIEW_MATRIX) * NORMAL * ").Append(n).Append(".z);\n");
        }
        var args = new List<string> { output };
        bool hasGi = lighting.Params.Skip(1).Any(p => p.Type.Kind == HlslTypeKind.Struct);
        int vectors = 0;
        foreach (var p in lighting.Params.Skip(1))
        {
            if (p.Type.Kind == HlslTypeKind.Struct)
            {
                args.Add(Gi(sb, p.Type));
                continue;
            }
            if (p.Type.IsVector)
            {
                bool view = p.Name.Contains("view", StringComparison.OrdinalIgnoreCase) || hasGi
                    || (!p.Name.Contains("light", StringComparison.OrdinalIgnoreCase) && vectors > 0);
                vectors++;
                args.Add(_w.Convert(view ? viewWorld : HlslBuiltinValue.LightDirection, null, V3, p.Type));
                continue;
            }
            args.Add(_w.Convert("1.0", null, HlslType.Float, p.Type));
        }
        var c = Local("lm_lit");
        sb.Append('\t').Append(GodotShaderWriter.Declaration(lighting.ReturnType, c)).Append(" = ").Append(_w.StageCall(lighting, args)).Append(";\n");
        var rgba = _w.Convert(c, null, lighting.ReturnType, V4);
        var emission = o.Field("Emission") is { } ef ? " + " + _w.Convert(output + "." + ef.EmitName, null, ef.Type, V3) : "";
        sb.Append("\tALBEDO = ").Append(rgba).Append(".rgb").Append(emission).Append(";\n");
        if (blended)
            sb.Append("\tALPHA = ").Append(rgba).Append(".a;\n");
        if (cutout && alpha != null)
        {
            sb.Append("\tALPHA = ").Append(alpha).Append(";\n");
            sb.Append("\tALPHA_SCISSOR_THRESHOLD = ").Append(Cutoff(cutoffProperty!)).Append(";\n");
        }
    }

    // the fixed light and flat ambient in the package's own light record
    private string Gi(StringBuilder sb, HlslType type)
    {
        var s = type.Struct!;
        var gi = Local("lm_gi");
        sb.Append('\t').Append(type.Glsl).Append(' ').Append(gi).Append(" = ").Append(GodotShaderWriter.Zero(type)).Append(";\n");
        if (s.Field("light") is { Type.Kind: HlslTypeKind.Struct } light)
        {
            var l = light.Type.Struct!;
            if (l.Field("color") is { } lc)
                sb.Append('\t').Append(gi).Append('.').Append(light.EmitName).Append('.').Append(lc.EmitName).Append(" = ")
                    .Append(_w.Convert(HlslBuiltinValue.LightColor + ".rgb", null, V3, lc.Type)).Append(";\n");
            if (l.Field("dir") is { } ld)
                sb.Append('\t').Append(gi).Append('.').Append(light.EmitName).Append('.').Append(ld.EmitName).Append(" = ")
                    .Append(_w.Convert(HlslBuiltinValue.LightDirection, null, V3, ld.Type)).Append(";\n");
        }
        if (s.Field("indirect") is { Type.Kind: HlslTypeKind.Struct } indirect)
        {
            var ind = indirect.Type.Struct!;
            if (ind.Field("diffuse") is { } d)
                sb.Append('\t').Append(gi).Append('.').Append(indirect.EmitName).Append('.').Append(d.EmitName).Append(" = ")
                    .Append(_w.Convert(HlslBuiltinValue.Ambient, null, V3, d.Type)).Append(";\n");
            if (ind.Field("specular") is { } sp)
                sb.Append('\t').Append(gi).Append('.').Append(indirect.EmitName).Append('.').Append(sp.EmitName).Append(" = ")
                    .Append(_w.Convert(HlslBuiltinValue.Ambient, null, V3, sp.Type)).Append(";\n");
        }
        return gi;
    }
}
