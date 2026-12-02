// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets;

// source syncs, so bloody validate it on every peer before compile in CustomShaderMaterial.UpdateMaterial, not just at import -xlinka
public static class ShaderSourceValidator
{
    public const int MaxSourceBytes = 64 * 1024;
    public const int MaxUniforms = 64;
    public const int MaxTextureSamples = 32;
    public const int MaxLoops = 8;
    public const int MaxLoopBound = 256;
    public const int MaxNestedLoopProduct = 1024;
    // a material past its main pass, every one is another compile on every machine and another draw of the mesh
    public const int MaxExtraPasses = 31;
    // every array entry is a float4 slot in the materials uniform block (a matrix one per column) and a synced value
    // on the material, 1024 of them is the 16 KB block every renderer is sure to have
    public const int MaxArraySlots = 1024;
    // pictures bound through uniform arrays, each one is another texture binding on every machine
    public const int MaxArrayTextures = 32;

    public sealed class Result
    {
        public bool IsValid => Errors.Count == 0;
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();
        public int LoopCount;
        public int MaxLoopBoundSeen;
        public int TextureSampleCount;
        public int UniformCount;
        public int ArraySlots;
        public int ArrayTextures;
        public int SourceBytes;
        public string ShaderType = "";
    }

    private static readonly Regex BlockComment = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex LineComment = new(@"//[^\r\n]*", RegexOptions.Compiled);
    private static readonly Regex ShaderTypeRegex = new(@"shader_type\s+(\w+)\s*;", RegexOptions.Compiled);
    // only literal-bound counted loops are accepted because dynamic bounds cannot be checked before GPU execution - xlinka
    private static readonly Regex ForRegex = new(@"\bfor\s*\([^;{}]*;\s*\w+\s*(?:<|<=)\s*(?<bound>\d+)[^)]*\)", RegexOptions.Compiled);
    private static readonly Regex AnyForRegex = new(@"\bfor\s*\(", RegexOptions.Compiled);
    private static readonly Regex WhileRegex = new(@"\b(?:while|do)\b", RegexOptions.Compiled);
    private static readonly Regex TextureCallRegex = new(@"\b(?:texture|textureLod|texelFetch|textureGrad|textureProj)\s*\(", RegexOptions.Compiled);
    private static readonly Regex UniformRegex = new(@"^\s*(?:instance\s+)?uniform\b", RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly string[] ForbiddenTokens =
    {
        "hint_normal_roughness_texture",
        "SCREEN_TEXTURE",
        "DEPTH_TEXTURE",
    };

    public static Result Validate(string? source)
    {
        var result = new Result();
        if (string.IsNullOrWhiteSpace(source))
        {
            result.Errors.Add("empty shader source");
            return result;
        }

        result.SourceBytes = source.Length;
        if (source.Length > MaxSourceBytes)
        {
            result.Errors.Add($"source too large ({source.Length / 1024} KB, max {MaxSourceBytes / 1024} KB)");
            return result;
        }

        string code = LineComment.Replace(BlockComment.Replace(source, " "), " ");

        var typeMatch = ShaderTypeRegex.Match(code);
        result.ShaderType = typeMatch.Success ? typeMatch.Groups[1].Value : "";
        if (result.ShaderType != "spatial" && result.ShaderType != "canvas_item")
        {
            // sky/fog run fullscreen every frame whatever the scene, particles is its own dispatch pipeline. neither
            // belongs in a droppable world material
            result.Errors.Add(typeMatch.Success
                ? $"shader_type '{result.ShaderType}' is not allowed (spatial or canvas_item only)"
                : "missing shader_type declaration");
        }

        if (code.Contains('#'))
            result.Errors.Add("preprocessor directives (#include etc.) are not allowed");

        if (Regex.IsMatch(code, @"\bglobal\s+uniform\b"))
            result.Errors.Add("global uniforms are not allowed");

        foreach (var token in ForbiddenTokens)
        {
            if (code.Contains(token, StringComparison.Ordinal))
                result.Errors.Add(token == "hint_normal_roughness_texture"
                    ? "normal/roughness buffers are not supported by all renderers"
                    : $"'{token}' was removed; declare a sampler2D with hint_screen_texture or hint_depth_texture");
        }

        if (WhileRegex.IsMatch(code))
            result.Errors.Add("while/do loops are not allowed (unbounded on the GPU)");

        ValidateLoops(code, result);

        result.TextureSampleCount = TextureCallRegex.Matches(code).Count;
        if (result.TextureSampleCount > MaxTextureSamples)
            result.Errors.Add($"too many texture samples ({result.TextureSampleCount}, max {MaxTextureSamples})");
        else if (result.TextureSampleCount > MaxTextureSamples / 2)
            result.Warnings.Add($"heavy texture sampling ({result.TextureSampleCount} calls)");

        result.UniformCount = UniformRegex.Matches(code).Count;
        if (result.UniformCount > MaxUniforms)
            result.Errors.Add($"too many uniforms ({result.UniformCount}, max {MaxUniforms})");

        foreach (var def in ShaderUniformParser.Parse(code))
        {
            if (def.ArraySize <= 0)
                continue;
            if (def.Type.IsTexture())
                result.ArrayTextures += def.ArraySize;
            else
                result.ArraySlots += def.Type.Std140Slots(def.ArraySize);
        }
        if (result.ArraySlots > MaxArraySlots)
            result.Errors.Add($"uniform arrays too large ({result.ArraySlots} slots, max {MaxArraySlots})");
        if (result.ArrayTextures > MaxArrayTextures)
            result.Errors.Add($"too many textures in uniform arrays ({result.ArrayTextures}, max {MaxArrayTextures})");

        return result;
    }

    // after a closing brace pop loops whose stored outer depth is at least the current depth
    // braceless bodies over-count conservatively - xlinka
    private static void ValidateLoops(string code, Result result)
    {
        var literalLoops = new List<(int index, int bound)>();
        foreach (Match m in ForRegex.Matches(code))
            literalLoops.Add((m.Index, int.Parse(m.Groups["bound"].Value)));

        int allLoops = AnyForRegex.Matches(code).Count;
        result.LoopCount = allLoops;
        if (allLoops > literalLoops.Count)
        {
            result.Errors.Add("every for loop must use a literal integer bound (i < 64 style)");
            return;
        }
        if (allLoops > MaxLoops)
        {
            result.Errors.Add($"too many loops ({allLoops}, max {MaxLoops})");
            return;
        }

        var open = new Stack<(int depth, int bound)>();
        int loopIdx = 0;
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                while (open.Count > 0 && open.Peek().depth >= depth)
                    open.Pop();
            }

            if (loopIdx < literalLoops.Count && literalLoops[loopIdx].index == i)
            {
                int bound = literalLoops[loopIdx].bound;
                loopIdx++;
                if (bound > result.MaxLoopBoundSeen)
                    result.MaxLoopBoundSeen = bound;
                if (bound > MaxLoopBound)
                {
                    result.Errors.Add($"loop bound {bound} exceeds max {MaxLoopBound}");
                    return;
                }
                long product = bound;
                foreach (var (_, b) in open)
                    product *= b;
                if (product > MaxNestedLoopProduct)
                {
                    result.Errors.Add($"nested loops multiply to {product} iterations (max {MaxNestedLoopProduct})");
                    return;
                }
                open.Push((depth, bound));
            }
        }
    }
}
