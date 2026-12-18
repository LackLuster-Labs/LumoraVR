// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Shaders;

// converted sources are shared only when keywords and render state match - xlinka
public sealed class PackageShaderConverter
{
    private static readonly Regex KeywordPragma = new(
        @"^[ \t]*#[ \t]*pragma[ \t]+(multi_compile|shader_feature|dynamic_branch)(?:_local)?(?:_vertex|_fragment|_hull|_domain|_geometry|_raytracing)?[ \t]+([^\r\n]+)",
        RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex IncludeLine = new(@"^[ \t]*#[ \t]*include[ \t]+[""<]([^"">]+)[>""]", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex StateProperty = new(@"\[([A-Za-z_]\w*)\]", RegexOptions.Compiled);

    private static readonly HashSet<string> DroppedPasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShadowCaster", "Meta", "ForwardAdd", "Deferred", "PrePassBase", "PrePassFinal", "ShadowCollector", "MotionVectors", "DepthOnly",
        "DepthNormals", "SceneSelectionPass", "Picking", "Vertex", "VertexLM", "VertexLMRGBM", "DepthForward",
    };

    private readonly PackageShaderFile _file;
    private readonly string? _path;
    private readonly Func<string, string?> _readPath;
    private readonly Func<string, string?> _pathByName;
    private readonly List<List<string>> _keywordSets = new();
    private readonly SortedSet<string> _stateProperties = new(StringComparer.Ordinal);

    public string Name => _file.Name;

    private PackageShaderConverter(PackageShaderFile file, string? path, Func<string, string?> readPath, Func<string, string?> pathByName)
    {
        _file = file;
        _path = path;
        _readPath = readPath;
        _pathByName = pathByName;
    }

    public static PackageShaderConverter Prepare(string text, string? path, Func<string, string?> readPath, Func<string, string?> pathByName)
    {
        var file = PackageShaderReader.Read(text);
        var c = new PackageShaderConverter(file, path, readPath, pathByName);
        c.Scan();
        return c;
    }

    // keyword sets and the properties render state reads, everything a material can change about the converted source
    private void Scan()
    {
        var texts = new List<string>();
        foreach (var inc in _file.Includes)
            texts.Add(inc.Text);
        foreach (var sub in _file.SubShaders)
        {
            foreach (var inc in sub.Includes)
                texts.Add(inc.Text);
            foreach (var p in sub.Programs)
                texts.Add(p.Text);
            foreach (var pass in sub.Passes)
            {
                if (pass.Program != null)
                    texts.Add(pass.Program.Text);
                foreach (var v in pass.State.Commands.Values.SelectMany(x => x).Concat(pass.State.Stencil.Values))
                    foreach (Match m in StateProperty.Matches(v))
                        _stateProperties.Add(m.Groups[1].Value);
            }
            foreach (var v in sub.State.Commands.Values.SelectMany(x => x).Concat(sub.State.Stencil.Values))
                foreach (Match m in StateProperty.Matches(v))
                    _stateProperties.Add(m.Groups[1].Value);
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Text, string? Path)>(texts.Select(t => (t, _path)));
        int files = 0;
        while (queue.Count > 0 && files < 200)
        {
            var (text, from) = queue.Dequeue();
            var clean = HlslLexer.Clean(text);
            foreach (Match m in KeywordPragma.Matches(clean))
            {
                if (m.Groups[1].Value == "dynamic_branch")
                    continue;
                var words = m.Groups[2].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (m.Groups[1].Value == "shader_feature" && words.Count == 1)
                    words.Insert(0, "_");
                if (words.Count > 0 && !_keywordSets.Any(s => s.SequenceEqual(words)))
                    _keywordSets.Add(words);
            }
            foreach (Match m in IncludeLine.Matches(clean))
            {
                var found = ResolvePackage(m.Groups[1].Value, from);
                if (found != null && seen.Add(found.Value.Path))
                {
                    files++;
                    queue.Enqueue((found.Value.Text, found.Value.Path));
                }
            }
        }
    }

    private List<string> ActiveKeywords(ShaderMaterialInput mat)
    {
        var active = new List<string>();
        foreach (var set in _keywordSets)
        {
            string? pick = set.FirstOrDefault(k => mat.Keywords.Contains(k));
            pick ??= set[0];
            if (pick.Trim('_').Length > 0 && !active.Contains(pick))
                active.Add(pick);
        }
        active.Sort(StringComparer.Ordinal);
        return active;
    }

    // materials with the same key get the same source
    public string Key(ShaderMaterialInput mat)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", ActiveKeywords(mat)));
        foreach (var p in _stateProperties)
            sb.Append('|').Append(p).Append('=').Append(Value(mat, p).ToString("R", CultureInfo.InvariantCulture));
        foreach (var prop in _file.Properties.Where(p => p.IsTexture))
        {
            sb.Append('|').Append(prop.Name).Append(':');
            if (mat.Textures.TryGetValue(prop.Name, out var t))
                sb.Append(t.Bound).Append(t.Linear).Append(t.Normal).Append(t.Filter).Append(t.Mipmaps).Append(t.ClampU).Append(t.ClampV);
        }
        return sb.ToString();
    }

    private float Value(ShaderMaterialInput mat, string property)
    {
        if (mat.Floats.TryGetValue(property, out var v))
            return v;
        return _file.Property(property)?.Default[0] ?? 0f;
    }

    // INCLUDES

    private (string Path, string Text)? ResolvePackage(string name, string? from)
    {
        var n = name.Replace('\\', '/');
        var dir = from != null && !from.StartsWith("builtin:", StringComparison.Ordinal) ? DirectoryOf(from) : DirectoryOf(_path);
        if (dir != null)
        {
            var rel = Normalize(dir + "/" + n);
            if (rel != null && _readPath(rel) is { } t)
                return (rel, t);
        }
        if (n.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
        {
            if (Normalize(n) is { } abs && _readPath(abs) is { } t)
                return (abs, t);
        }
        if (BuiltinIncludes.Has(n))
            return null;
        var file = n.Contains('/') ? n[(n.LastIndexOf('/') + 1)..] : n;
        if (_pathByName(file) is { } p && _readPath(p) is { } text)
            return (p, text);
        return null;
    }

    private (string Path, string Text)? Resolve(string name, string? from)
    {
        if (ResolvePackage(name, from) is { } found)
            return found;
        var builtin = BuiltinIncludes.Find(name);
        return builtin == null ? null : ("builtin:" + name, builtin);
    }

    private static string? DirectoryOf(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        int slash = path.Replace('\\', '/').LastIndexOf('/');
        return slash > 0 ? path[..slash] : "";
    }

    private static string? Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part.Length == 0 || part == ".")
                continue;
            if (part == "..")
            {
                if (parts.Count == 0)
                    return null;
                parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(part);
        }
        return string.Join("/", parts);
    }

    // CONVERSION

    public ShaderConversion Convert(ShaderMaterialInput mat)
    {
        string? first = null;
        foreach (var sub in _file.SubShaders)
        {
            try
            {
                var result = ConvertSub(sub, mat);
                result.ShaderName = _file.Name;
                return result;
            }
            catch (ShaderConversionException ex)
            {
                first ??= ex.Message;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                first ??= "the converter tripped over it (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }
        return ShaderConversion.Failed(_file.Name, first ?? "no sub shader draws it");
    }

    private sealed class Selection
    {
        public PackageShaderProgram Program = null!;
        public PackageShaderState State = null!;
        public bool Surface;
        public string LightMode = "";
    }

    // every program that draws in the order it draws, and the one the material cannot do without. surface programs
    // draw where they stand among the passes, the last one is the body when an outline program comes first
    private static (List<Selection> Passes, int Principal) Select(PackageSubShader sub)
    {
        var picks = new List<Selection>();
        var surfaces = sub.Programs.Where(p => Regex.IsMatch(HlslLexer.Clean(p.Text), @"#\s*pragma\s+surface\b")).ToList();
        // a lone surface program keeps the whole sub shaders state, several each take the state written before them
        foreach (var program in surfaces)
            picks.Add(new Selection { Program = program, State = surfaces.Count > 1 && program.State != null ? program.State : sub.State, Surface = true });
        foreach (var pass in sub.Passes)
        {
            if (pass.Program != null && !DroppedPasses.Contains(pass.LightMode))
                picks.Add(new Selection { Program = pass.Program, State = pass.State, LightMode = pass.LightMode });
        }
        if (picks.Count == 0)
        {
            if (sub.Passes.Any(p => p.UsePass != null))
                throw new ShaderConversionException("its passes come from another shader");
            if (sub.Passes.Any(p => p.FixedFunction))
                throw new ShaderConversionException("it is made of fixed-function texture stages");
            throw new ShaderConversionException("none of its passes draws the surface");
        }
        var principal = surfaces.Count > 0
            ? picks[surfaces.Count - 1]
            : picks.FirstOrDefault(p => p.LightMode.Equals("ForwardBase", StringComparison.OrdinalIgnoreCase)) ?? picks[0];
        var ordered = picks.OrderBy(p => p.Program.Line).ToList();
        return (ordered, ordered.IndexOf(principal));
    }

    private string ProgramText(PackageSubShader sub, Selection sel)
    {
        if (sel.Program.Language == ProgramLanguage.Glsl)
            throw new ShaderConversionException("it is written for one graphics interface only");
        var sb = new StringBuilder();
        if (sel.Program.Language == ProgramLanguage.Cg)
            sb.Append("#include \"HLSLSupport.cginc\"\n#include \"UnityShaderVariables.cginc\"\n");
        if (sel.Surface)
            sb.Append("#include \"UnityCG.cginc\"\n#include \"Lighting.cginc\"\n#include \"UnityPBSLighting.cginc\"\n#include \"AutoLight.cginc\"\n")
                .Append(SurfacePrelude);
        foreach (var inc in _file.Includes.Concat(sub.Includes))
            if (inc.Language == sel.Program.Language)
                sb.Append(inc.Text).Append('\n');
        sb.Append(sel.Program.Text);
        return sb.ToString();
    }

    private const string SurfacePrelude = @"
#define INTERNAL_DATA
#define WorldNormalVector(data, normal) SurfaceTangentToWorld(normal)
#define WorldReflectionVector(data, normal) reflect(-_lmViewDirW, SurfaceTangentToWorld(normal))
float3 SurfaceTangentToWorld(float3 n) { return normalize(_lmTangentW * n.x + _lmBinormalW * n.y + _lmNormalW * n.z); }
";

    // every drawing pass converted on its own, in draw order. the principal one has to make it or the material falls
    // back, any other that cant is left out with a note and the rest close up behind it -xlinka
    private ShaderConversion ConvertSub(PackageSubShader sub, ShaderMaterialInput mat)
    {
        var (picks, principal) = Select(sub);
        var passes = new ShaderConversion?[picks.Count];
        var failures = new string?[picks.Count];
        passes[principal] = ConvertPass(sub, picks[principal], mat);
        for (int i = 0; i < picks.Count; i++)
        {
            if (i == principal)
                continue;
            try
            {
                passes[i] = ConvertPass(sub, picks[i], mat);
            }
            catch (ShaderConversionException ex)
            {
                failures[i] = ex.Message;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failures[i] = "the converter tripped over it (" + ex.GetType().Name + ": " + ex.Message + ")";
            }
        }

        // one value per name serves every pass so the uniform cap counts the union, the principal claims its own first
        var union = new HashSet<string>(StringComparer.Ordinal);
        foreach (var def in ShaderUniformParser.Parse(passes[principal]!.Source))
            union.Add(def.Name);
        var keep = new bool[picks.Count];
        keep[principal] = true;
        int extra = 0;
        for (int i = 0; i < picks.Count; i++)
        {
            if (i == principal || passes[i] == null)
                continue;
            if (extra >= ShaderSourceValidator.MaxExtraPasses)
            {
                failures[i] = $"it is past the {ShaderSourceValidator.MaxExtraPasses + 1} passes a material draws";
                continue;
            }
            var names = ShaderUniformParser.Parse(passes[i]!.Source).Select(d => d.Name).Where(n => !union.Contains(n)).Distinct().ToList();
            if (union.Count + names.Count > ShaderSourceValidator.MaxUniforms)
            {
                failures[i] = $"with the passes before it the material holds too many uniforms ({union.Count + names.Count}, max {ShaderSourceValidator.MaxUniforms})";
                continue;
            }
            union.UnionWith(names);
            keep[i] = true;
            extra++;
        }

        var result = new ShaderConversion();
        if (sub.Passes.Any(p => p.Grab))
            result.Notes.Add("screen grabs use the opaque scene copy; earlier transparent passes are not included");
        bool first = true;
        for (int i = 0; i < picks.Count; i++)
        {
            if (!keep[i])
            {
                if (failures[i] != null)
                    result.Notes.Add($"pass {i + 1} of {picks.Count} is left out: {failures[i]}");
                continue;
            }
            var pass = passes[i]!;
            result.Notes.AddRange(pass.Notes);
            if (first)
            {
                result.Source = pass.Source;
                result.Uniforms.AddRange(pass.Uniforms);
                first = false;
                continue;
            }
            var converted = new ConvertedPass { Source = pass.Source };
            converted.Uniforms.AddRange(pass.Uniforms);
            result.Passes.Add(converted);
        }
        result.Converted = true;
        var distinct = result.Notes.Distinct().ToList();
        result.Notes.Clear();
        result.Notes.AddRange(distinct);
        result.RenderQueue = mat.RenderQueue >= 0 ? mat.RenderQueue : QueueOf(sub);
        return result;
    }

    private ShaderConversion ConvertPass(PackageSubShader sub, Selection sel, ShaderMaterialInput mat)
    {
        var result = new ShaderConversion();
        var pre = new HlslPreprocessor(Resolve);
        foreach (var (k, v) in new[]
        {
            ("SHADER_API_D3D11", "1"), ("SHADER_TARGET", "50"), ("UNITY_VERSION", "202231"), ("UNITY_REVERSED_Z", "1"),
            ("UNITY_UV_STARTS_AT_TOP", "1"), ("UNITY_COMPILER_HLSL", "1"), ("UNITY_PASS_FORWARDBASE", "1"), ("DIRECTIONAL", "1"),
            ("UNITY_NO_DXT5nm", "1"), ("UNITY_HARDWARE_TIER3", "1"), ("SHADER_API_DESKTOP", "1"),
        })
            pre.Define(k, v);
        foreach (var kw in ActiveKeywords(mat))
            pre.Define(kw);
        var tokens = pre.Run(ProgramText(sub, sel), _path);
        if (pre.Errors.Count > 0)
            throw new ShaderConversionException(pre.Errors[0].StartsWith("include not found: ", StringComparison.Ordinal)
                ? "it needs " + pre.Errors[0]["include not found: ".Length..] + ", which is neither in the package nor ours"
                : "its program stops itself (" + pre.Errors[0] + ")");
        string? vertexName = null, fragmentName = null, surfaceLine = null;
        foreach (var pragma in pre.Pragmas)
        {
            var words = pragma.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                continue;
            switch (words[0])
            {
                case "vertex" when words.Length > 1:
                    vertexName = words[1];
                    break;
                case "fragment" when words.Length > 1:
                    fragmentName = words[1];
                    break;
                case "surface" when words.Length > 1:
                    surfaceLine = pragma.Text;
                    break;
                case "geometry":
                    throw new ShaderConversionException("it builds geometry on the graphics card, which our language has no stage for");
                case "hull":
                case "domain":
                    throw new ShaderConversionException("it tessellates on the graphics card, which our language has no stage for");
                case "kernel":
                    throw new ShaderConversionException("it is a compute program");
            }
        }

        var program = HlslParser.Parse(tokens);
        var binder = new HlslBinder(program);
        var glue = new StageGlue(this, binder, mat, result, sub.Passes.Where(pass => pass.Grab).Select(pass => pass.GrabTexture));
        string source;
        if (sel.Surface)
        {
            if (surfaceLine == null)
                throw new ShaderConversionException("its surface program names no surface function");
            source = glue.Surface(surfaceLine, sel.State);
        }
        else
        {
            if (vertexName == null || fragmentName == null)
                throw new ShaderConversionException("its pass names no vertex or fragment function");
            source = glue.VertexFragment(vertexName, fragmentName, sel.State, sel.LightMode);
        }

        var verdict = ShaderSourceValidator.Validate(source);
        if (!verdict.IsValid)
            throw new ShaderConversionException("the converted source breaks the sandbox (" + verdict.Errors[0] + ")");
        result.Converted = true;
        result.Source = source;
        return result;
    }

    private static int QueueOf(PackageSubShader sub)
    {
        if (!sub.Tags.TryGetValue("Queue", out var q) || string.IsNullOrWhiteSpace(q))
            return -1;
        var m = Regex.Match(q.Trim(), @"^(\w+)\s*([+-]\s*\d+)?$");
        if (!m.Success)
            return -1;
        int baseQueue = m.Groups[1].Value.ToLowerInvariant() switch
        {
            "background" => 1000,
            "geometry" => 2000,
            "alphatest" => 2450,
            "geometrylast" => 2500,
            "transparent" => 3000,
            "overlay" => 4000,
            _ => int.TryParse(m.Groups[1].Value, out var n) ? n : 2000,
        };
        int offset = m.Groups[2].Success ? int.Parse(m.Groups[2].Value.Replace(" ", ""), CultureInfo.InvariantCulture) : 0;
        return baseQueue + offset;
    }

    // RENDER STATE

    internal enum Blending
    {
        Opaque,
        Mix,
        Premultiplied,
        Add,
        AddWhole,
        Multiply,
        Multiply2X,
    }

    internal sealed class RenderState
    {
        public Blending Blend;
        public int Cull = 2;
        public bool? ZWrite;
        public int ZTest = 4;
        public bool ColorOff;
        public bool ReadsScene;
        public bool AlphaToMask;
        public string? Stencil;
        public bool StencilRead;
    }

    private float StateValue(ShaderMaterialInput mat, string token, Func<string, float?> named)
    {
        if (token.StartsWith("[", StringComparison.Ordinal))
            return Value(mat, token.Trim('[', ']'));
        if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
            return f;
        return named(token) ?? 0f;
    }

    private static float? BlendFactor(string name) => name.ToLowerInvariant() switch
    {
        "zero" => 0,
        "one" => 1,
        "dstcolor" => 2,
        "srccolor" => 3,
        "oneminusdstcolor" => 4,
        "srcalpha" => 5,
        "oneminussrccolor" => 6,
        "dstalpha" => 7,
        "oneminusdstalpha" => 8,
        "srcalphasaturate" => 9,
        "oneminussrcalpha" => 10,
        _ => null,
    };

    private static float? Compare(string name) => name.ToLowerInvariant() switch
    {
        "never" => 1,
        "less" => 2,
        "equal" => 3,
        "lequal" or "lessequal" => 4,
        "greater" => 5,
        "notequal" => 6,
        "gequal" or "greaterequal" => 7,
        "always" => 8,
        "off" or "disabled" => 0,
        _ => null,
    };

    private static float? StencilOp(string name) => name.ToLowerInvariant() switch
    {
        "keep" => 0,
        "zero" => 1,
        "replace" => 2,
        "incrsat" => 3,
        "decrsat" => 4,
        "invert" => 5,
        "incrwrap" => 6,
        "decrwrap" => 7,
        _ => null,
    };

    internal RenderState ResolveState(PackageShaderState state, ShaderMaterialInput mat, ShaderConversion result)
    {
        var rs = new RenderState();
        if (state.Commands.TryGetValue("Blend", out var blend) && blend.Count > 0)
        {
            var args = blend.TakeWhile(a => a != ",").ToList();
            // a render target index comes first in some
            if (args.Count == 3 && int.TryParse(args[0], out _))
                args.RemoveAt(0);
            if (args.Count == 1 && args[0].Equals("Off", StringComparison.OrdinalIgnoreCase))
                rs.Blend = Blending.Opaque;
            else if (args.Count >= 2)
            {
                int src = (int)StateValue(mat, args[0], BlendFactor);
                int dst = (int)StateValue(mat, args[1], BlendFactor);
                rs.Blend = (src, dst) switch
                {
                    (1, 0) => Blending.Opaque,
                    (1, 10) => Blending.Premultiplied,
                    (5, 10) => Blending.Mix,
                    (5, 1) => Blending.Add,
                    (1, 1) or (4, 1) or (6, 1) or (10, 1) => Blending.AddWhole,
                    (2, 0) or (0, 3) => Blending.Multiply,
                    (2, 3) or (3, 2) => Blending.Multiply2X,
                    (0, 1) => Blending.Mix,
                    _ => Blending.Mix,
                };
                if ((src, dst) is (0, 1))
                    rs.ColorOff = true;
                if ((src, dst) is not ((1, 0) or (1, 10) or (5, 10) or (5, 1) or (1, 1) or (4, 1) or (6, 1) or (10, 1) or (2, 0) or (0, 3) or (2, 3) or (3, 2) or (0, 1)))
                    result.Notes.Add("its blending is drawn as plain see-through mixing");
            }
        }
        if (state.Commands.TryGetValue("Cull", out var cull) && cull.Count > 0)
            rs.Cull = (int)StateValue(mat, cull[0], n => n.ToLowerInvariant() switch { "off" => 0, "front" => 1, "back" => 2, _ => null });
        if (state.Commands.TryGetValue("ZWrite", out var zw) && zw.Count > 0)
            rs.ZWrite = StateValue(mat, zw[0], n => n.ToLowerInvariant() switch { "off" => 0, "on" => 1, _ => null }) != 0f;
        if (state.Commands.TryGetValue("ZTest", out var zt) && zt.Count > 0)
            rs.ZTest = (int)StateValue(mat, zt[0], Compare);
        if (rs.ZTest is 3 or 6)
            throw new ShaderConversionException($"its ZTest {(rs.ZTest == 3 ? "Equal" : "NotEqual")} has no exact render mode here");
        if (rs.ZTest == 2)
            result.Notes.Add("its strict less depth test also accepts equal depth");
        else if (rs.ZTest == 7)
            result.Notes.Add("its greater-or-equal depth test uses strict greater depth");
        if (state.Commands.TryGetValue("ColorMask", out var cm) && cm.Count > 0 && StateValue(mat, cm[0], n => n == "0" ? 0 : 1) == 0f)
            rs.ColorOff = true;
        if (rs.ColorOff && rs.ZWrite != false)
            throw new ShaderConversionException("its depth-only colour mask needs an opaque colour-masked pass");
        if (state.Commands.TryGetValue("AlphaToMask", out var atm) && atm.Count > 0)
            rs.AlphaToMask = StateValue(mat, atm[0], n => n.ToLowerInvariant() == "on" ? 1 : 0) != 0f;
        if (state.Commands.ContainsKey("Offset"))
            result.Notes.Add("its depth offset is left out");

        if (state.Stencil.Count > 0)
        {
            string Get(string k, string fallback) => state.Stencil.TryGetValue(k, out var v) ? v : fallback;
            int compare = (int)StateValue(mat, Get("Comp", "Always"), Compare);
            int pass = (int)StateValue(mat, Get("Pass", "Keep"), StencilOp);
            int zfail = (int)StateValue(mat, Get("ZFail", "Keep"), StencilOp);
            // godot has no compare_never and fails to compile it, 0 greater than whats stored never passes or stores - xlinka
            int reference = compare == 1 ? 0 : System.Math.Clamp((int)StateValue(mat, Get("Ref", "0"), _ => 0), 0, 255);
            bool read = compare is >= 1 and <= 7;
            bool write = compare >= 2 && pass == 2;
            bool writeFail = compare >= 2 && zfail == 2;
            if (read || write || writeFail)
            {
                var flags = new List<string>();
                if (read) flags.Add("read");
                if (write) flags.Add("write");
                if (writeFail) flags.Add("write_depth_fail");
                string cmp = compare switch
                {
                    1 => "compare_greater",
                    2 => "compare_less",
                    3 => "compare_equal",
                    4 => "compare_less_or_equal",
                    5 => "compare_greater",
                    6 => "compare_not_equal",
                    7 => "compare_greater_or_equal",
                    _ => "compare_always",
                };
                rs.Stencil = "stencil_mode " + string.Join(", ", flags) + ", " + cmp + ", " + reference.ToString(CultureInfo.InvariantCulture) + ";";
                rs.StencilRead = read;
                if (pass is not (0 or 2) || zfail is not (0 or 2))
                    result.Notes.Add("its stencil counting is drawn as plain replacing");
            }
        }
        return rs;
    }

    internal static List<string> RenderModes(RenderState rs, bool unshaded, IEnumerable<string> extra)
    {
        var modes = new List<string>();
        bool blended = rs.Blend != Blending.Opaque || rs.ColorOff;
        switch (rs.Blend)
        {
            case Blending.Mix:
                modes.Add("blend_mix");
                break;
            case Blending.Premultiplied:
                modes.Add("blend_premul_alpha");
                break;
            case Blending.Add:
            case Blending.AddWhole:
                modes.Add("blend_add");
                break;
            case Blending.Multiply:
            case Blending.Multiply2X:
                modes.Add("blend_mul");
                break;
            default:
                if (rs.ColorOff)
                    modes.Add("blend_mix");
                break;
        }
        bool zwrite = rs.ZWrite ?? true;
        if (!zwrite)
            modes.Add("depth_draw_never");
        else if (blended || rs.StencilRead || rs.ReadsScene)
            modes.Add("depth_draw_always");
        if (rs.Cull == 0)
            modes.Add("cull_disabled");
        else if (rs.Cull == 1)
            modes.Add("cull_front");
        if (rs.ZTest is 0 or 8)
            modes.Add("depth_test_disabled");
        else if (rs.ZTest is 5 or 7)
            modes.Add("depth_test_inverted");
        if (rs.AlphaToMask)
            modes.Add("alpha_to_coverage");
        if (unshaded)
            modes.Add("unshaded");
        modes.AddRange(extra);
        return modes;
    }

    // GLOBALS

    internal PackageShaderProperty? Property(string name) => _file.Property(name);

}
