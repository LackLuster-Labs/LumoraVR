// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets;

// source syncs, so bloody validate it on every peer before compile in CustomShaderMaterial.UpdateMaterial, not just at import -xlinka
public static class ShaderSourceValidator
{
    public const int MaxSourceBytes = 64 * 1024;
    public const int MaxUniforms = 64;
    public const int MaxTextureSamples = 32;
    public const int MaxLoops = 8;
    public const int MaxLoopBound = 1024;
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
        internal string CompileSource = "";
    }

    private static readonly Regex ShaderTypeRegex = new(@"\bshader_type\s+(\w+)\s*;", RegexOptions.Compiled);
    private static readonly Regex TextureCallRegex = new(@"\b(?:texture|textureLod|texelFetch|textureGrad|textureProj)\s*\(", RegexOptions.Compiled);
    private static readonly Regex UniformRegex = new(@"\buniform\b", RegexOptions.Compiled);

    internal static string WithoutComments(string source)
    {
        var mask = ShaderRenderModes.CodeMask(source);
        var code = source.ToCharArray();
        for (int i = 0; i < code.Length; i++)
            if (!mask[i] && code[i] != '\n' && code[i] != '\r')
                code[i] = ' ';
        return new string(code);
    }

    public static Result Validate(string? source)
    {
        var result = new Result();
        if (string.IsNullOrWhiteSpace(source))
        {
            result.Errors.Add("empty shader source");
            return result;
        }

        result.SourceBytes = Encoding.UTF8.GetByteCount(source);
        if (result.SourceBytes > MaxSourceBytes)
        {
            result.Errors.Add($"source too large ({result.SourceBytes / 1024} KB, max {MaxSourceBytes / 1024} KB)");
            return result;
        }

        // a keyword can straddle a line continuation
        string code = WithoutComments(source.Replace("\\\r\n", "").Replace("\\\n", ""));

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
            result.Errors.Add(Regex.IsMatch(code, @"#\s*include\b")
                ? "unresolved #include. Import the shader with its include files or supply them in the shader bundle."
                : "only bundled #include directives are supported");

        if (Regex.IsMatch(code, @"\bglobal\s+uniform\b"))
            result.Errors.Add("global uniforms are not allowed");

        if (Regex.IsMatch(code, @"\bhint_normal_roughness_texture\b"))
            result.Errors.Add("normal/roughness buffers are not supported by all renderers");
        if (Regex.IsMatch(code, @"\bSCREEN_TEXTURE\b"))
            result.Errors.Add("declare a sampler2D with hint_screen_texture");
        bool depth = Regex.IsMatch(code, @"\bDEPTH_TEXTURE\b");
        if (result.ShaderType != "spatial" && (depth || Regex.IsMatch(code, @"\bhint_depth_texture\b")))
            result.Errors.Add("the depth texture requires a spatial shader");
        bool declareDepth = depth && !Regex.IsMatch(code, @"\buniform\s+(?:(?:lowp|mediump|highp)\s+)?sampler2D\s+DEPTH_TEXTURE\b");

        result.TextureSampleCount = TextureCallRegex.Matches(code).Count;
        if (result.TextureSampleCount > MaxTextureSamples)
            result.Errors.Add($"too many texture samples ({result.TextureSampleCount}, max {MaxTextureSamples})");
        else if (result.TextureSampleCount > MaxTextureSamples / 2)
            result.Warnings.Add($"heavy texture sampling ({result.TextureSampleCount} calls)");

        result.UniformCount = UniformRegex.Matches(code).Count + (declareDepth ? 1 : 0);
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

        if (!result.IsValid)
            return result;
        var prepared = ShaderLoopGuard.Prepare(code, result);
        if (result.IsValid)
            result.CompileSource = declareDepth
                ? prepared.Insert(typeMatch.Index + typeMatch.Length,
                    "\nuniform sampler2D DEPTH_TEXTURE : hint_depth_texture, repeat_disable, filter_nearest;\n")
                : prepared;
        return result;
    }
}
