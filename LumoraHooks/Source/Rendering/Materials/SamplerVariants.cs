// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

internal static class SamplerVariants
{
    private static readonly Regex Include = new(@"^[ \t]*#include[ \t]+""([^""]+)""[^\r\n]*", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex Sampler = new(@"uniform\s+(?:(?:lowp|mediump|highp)\s+)?sampler2D\s+(\w+)\s*(?::\s*([^;]*))?;", RegexOptions.Compiled);

    private sealed class Parsed
    {
        public string Flat = string.Empty;
        // declared filter_ and repeat_ hints per sampler, null where none
        public readonly Dictionary<string, (string? Filter, string? Repeat)> Declared = new(StringComparer.Ordinal);
        // samplers sharing a function argument, see SamplerCalls. null = unread, any sampler passed anywhere stays put
        public Lazy<List<string[]>?> Shared = null!;
    }

    private static readonly ConditionalWeakTable<Shader, Parsed> ParsedShaders = new();

    // U and V stay Slot unless an axis needs its coordinate worked out in the shader, a sampler hint wraps both axes the
    // same way and has no mirror
    public readonly record struct Wanted(string? Filter, string? Repeat, TextureWrapMode U = TextureWrapMode.Slot, TextureWrapMode V = TextureWrapMode.Slot)
    {
        public bool Remaps => U != TextureWrapMode.Slot || V != TextureWrapMode.Slot;
    }

    public static Wanted Ask(TextureFilter filter, (TextureWrapMode U, TextureWrapMode V)? wrap, string? declaredFilter, string? declaredRepeat = null)
    {
        bool mips = declaredFilter == null || declaredFilter.Contains("mipmap", StringComparison.Ordinal);
        string? hint = filter switch
        {
            TextureFilter.Point => mips ? "filter_nearest_mipmap" : "filter_nearest",
            TextureFilter.Linear => mips ? "filter_linear_mipmap" : "filter_linear",
            TextureFilter.Anisotropic => "filter_linear_mipmap_anisotropic",
            _ => null,
        };
        if (wrap is not { } w)
            return new Wanted(hint, null);
        bool slotClamps = declaredRepeat == "repeat_disable";
        var u = Resolve(w.U, slotClamps);
        var v = Resolve(w.V, slotClamps);
        if (u == v && u is TextureWrapMode.Repeat or TextureWrapMode.Clamp)
            return new Wanted(hint, u == TextureWrapMode.Repeat ? "repeat_enable" : "repeat_disable");
        return new Wanted(hint, u == TextureWrapMode.Repeat || v == TextureWrapMode.Repeat ? "repeat_enable" : "repeat_disable", u, v);
    }

    // Slot axis takes the sampler's own wrap, border draws as clamp
    private static TextureWrapMode Resolve(TextureWrapMode mode, bool slotClamps) => mode switch
    {
        TextureWrapMode.Slot => slotClamps ? TextureWrapMode.Clamp : TextureWrapMode.Repeat,
        TextureWrapMode.ClampToBorder => TextureWrapMode.Clamp,
        _ => mode,
    };

    private static readonly Regex Lookup = new(@"\b(texture|textureLod|textureGrad)\s*\(\s*(\w+)\s*,", RegexOptions.Compiled);

    // one axis of the coordinate, wrapped. under a repeating sampler a clamped or mirrored axis stays half a texel in from
    // the edge, which is where the hardware clamp would stop filtering
    private static string Axis(TextureWrapMode mode, string c, string inset, bool repeats)
    {
        string folded = mode switch
        {
            TextureWrapMode.Mirror => $"(1.0 - abs(mod({c}, 2.0) - 1.0))",
            TextureWrapMode.MirrorOnce => $"abs({c})",
            _ => c,
        };
        return mode == TextureWrapMode.Repeat || !repeats ? folded : $"clamp({folded}, {inset}, 1.0 - {inset})";
    }

    private static string Helper(string name, Wanted want, bool repeats)
    {
        var text = new StringBuilder();
        text.Append("\nvec2 lumora_wrap_").Append(name).Append("(vec2 uv) {\n");
        if (repeats)
            text.Append("\tvec2 inset = 0.5 / vec2(textureSize(").Append(name).Append(", 0));\n");
        text.Append("\treturn vec2(").Append(Axis(want.U, "uv.x", "inset.x", repeats)).Append(", ")
            .Append(Axis(want.V, "uv.y", "inset.y", repeats)).Append(");\n}");
        return text.ToString();
    }

    private static string Remap(string code, IReadOnlyDictionary<string, Wanted> wanted)
    {
        var text = new StringBuilder(code.Length + 256);
        int at = 0;
        foreach (Match match in Lookup.Matches(code))
        {
            string name = match.Groups[2].Value;
            if (match.Index < at || !wanted.TryGetValue(name, out var want) || !want.Remaps)
                continue;
            int start = match.Index + match.Length;
            int end = ArgumentEnd(code, start);
            if (end < 0)
                continue;
            text.Append(code, at, start - at).Append(" lumora_wrap_").Append(name).Append('(')
                .Append(code, start, end - start).Append(')');
            at = end;
        }
        text.Append(code, at, code.Length - at);
        return text.ToString();
    }

    private static int ArgumentEnd(string code, int start)
    {
        int depth = 0;
        for (int i = start; i < code.Length; i++)
        {
            char c = code[i];
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']')
            {
                if (depth == 0)
                    return i;
                depth--;
            }
            else if (c == ',' && depth == 0)
                return i;
            else if (c == ';')
                return -1;
        }
        return -1;
    }

    // false when the shader has no such sampler2D
    public static bool TryDeclared(Shader shader, string uniform, out (string? Filter, string? Repeat) declared)
        => Parse(shader).Declared.TryGetValue(uniform, out declared);

    // godot flat out refuses one function argument called with samplers that sample differently, ffs. samplers sharing
    // one keep the hints they were declared with unless they all land on the same ones, the lookups inside still wrap
    // as declared
    // a shader that cant be read pins every sampler handed to anything call shaped
    private static readonly Regex Passed = new(@"\b(\w+)\s*\(\s*(\w+)\s*[,)]", RegexOptions.Compiled);

    public static string Build(Shader shader, IReadOnlyDictionary<string, Wanted> wanted)
    {
        var parsed = Parse(shader);
        var shared = parsed.Shared.Value;
        var pinned = shared != null ? Clashing(parsed, shared, wanted) : PassedAnywhere(parsed, wanted);
        bool remaps = false;
        foreach (var (_, want) in wanted)
            remaps |= want.Remaps;
        var code = remaps ? Remap(parsed.Flat, wanted) : parsed.Flat;
        return Sampler.Replace(code, match =>
        {
            string name = match.Groups[1].Value;
            if (!wanted.TryGetValue(name, out var want))
                return match.Value;
            if (pinned != null && pinned.Contains(name))
                want = want with { Filter = null, Repeat = null };
            var hints = new List<string>();
            string? filter = null, repeat = null;
            if (match.Groups[2].Success)
            {
                foreach (var raw in match.Groups[2].Value.Split(','))
                {
                    string hint = raw.Trim();
                    if (hint.Length == 0)
                        continue;
                    if (hint.StartsWith("filter_", StringComparison.Ordinal))
                        filter = hint;
                    else if (hint.StartsWith("repeat_", StringComparison.Ordinal))
                        repeat = hint;
                    else
                        hints.Add(hint);
                }
            }
            filter = want.Filter ?? filter;
            repeat = want.Repeat ?? repeat;
            if (filter != null)
                hints.Add(filter);
            if (repeat != null)
                hints.Add(repeat);
            var text = new StringBuilder("uniform sampler2D ").Append(name);
            if (hints.Count > 0)
                text.Append(" : ").Append(string.Join(", ", hints));
            text.Append(';');
            if (want.Remaps)
                text.Append(Helper(name, want, repeat != "repeat_disable"));
            return text.ToString();
        });
    }

    // a renderer buffer in the group never takes hints, so nothing beside it may change either
    private static HashSet<string>? Clashing(Parsed parsed, List<string[]> shared, IReadOnlyDictionary<string, Wanted> wanted)
    {
        HashSet<string>? pinned = null;
        foreach (var group in shared)
        {
            (string? Filter, string? Repeat)? first = null;
            bool clash = false;
            foreach (var name in group)
            {
                if (!parsed.Declared.TryGetValue(name, out var hints))
                {
                    clash = true;
                    break;
                }
                if (wanted.TryGetValue(name, out var want))
                    hints = (want.Filter ?? hints.Filter, want.Repeat ?? hints.Repeat);
                clash |= first != null && first.Value != hints;
                first = hints;
            }
            if (!clash)
                continue;
            foreach (var name in group)
            {
                if (wanted.ContainsKey(name))
                    (pinned ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
            }
        }
        return pinned;
    }

    private static HashSet<string>? PassedAnywhere(Parsed parsed, IReadOnlyDictionary<string, Wanted> wanted)
    {
        HashSet<string>? pinned = null;
        foreach (Match match in Passed.Matches(parsed.Flat))
        {
            string function = match.Groups[1].Value;
            if (wanted.ContainsKey(match.Groups[2].Value) && !function.StartsWith("texture", StringComparison.Ordinal)
                && !function.StartsWith("texel", StringComparison.Ordinal))
                (pinned ??= new HashSet<string>(StringComparer.Ordinal)).Add(match.Groups[2].Value);
        }
        return pinned;
    }

    private static Parsed Parse(Shader shader)
    {
        if (ParsedShaders.TryGetValue(shader, out var known))
            return known;
        var parsed = new Parsed { Flat = Flatten(shader.Code ?? string.Empty, 0) };
        var samplers = new List<string>();
        foreach (Match match in Sampler.Matches(parsed.Flat))
        {
            samplers.Add(match.Groups[1].Value);
            string? filter = null, repeat = null;
            bool bound = true;
            if (match.Groups[2].Success)
            {
                foreach (var raw in match.Groups[2].Value.Split(','))
                {
                    string hint = raw.Trim();
                    if (hint.StartsWith("filter_", StringComparison.Ordinal))
                        filter = hint;
                    else if (hint.StartsWith("repeat_", StringComparison.Ordinal))
                        repeat = hint;
                    // screen, depth and normal-roughness hints are renderer buffers, never a bound texture
                    else if (hint.StartsWith("hint_screen", StringComparison.Ordinal) || hint.StartsWith("hint_depth", StringComparison.Ordinal)
                             || hint.StartsWith("hint_normal_roughness", StringComparison.Ordinal))
                        bound = false;
                }
            }
            if (bound)
                parsed.Declared.TryAdd(match.Groups[1].Value, (filter, repeat));
        }
        string flat = parsed.Flat;
        parsed.Shared = new Lazy<List<string[]>?>(() => SamplerCalls.Shared(flat, samplers));
        ParsedShaders.AddOrUpdate(shader, parsed);
        return parsed;
    }

    // inlines every include in place, their own guards still stop a second copy
    private static string Flatten(string code, int depth)
    {
        if (depth > 16)
            return code;
        return Include.Replace(code, match =>
        {
            var include = ResourceLoader.Load<ShaderInclude>(match.Groups[1].Value);
            return include == null ? match.Value : Flatten(include.Code ?? string.Empty, depth + 1);
        });
    }
}
