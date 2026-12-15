// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public static class ShaderUniformParser
{
    // "instance" prefix accepted, still per-material params. "global" not matched, project scope
    // comments stripped first. the array size can sit on the type (float[4] x) or the name (float x[4]) and a
    // precision word can sit in front of the type, without skipping it highp got read as the type and float as the
    // name -xlinka
    private static readonly Regex UniformRegex = new(
        @"^[ \t]*(?:instance\s+)?uniform\s+(?:(?:lowp|mediump|highp)\s+)?(?<type>\w+)(?:\s*\[\s*(?<typesize>[^\]]*)\])?\s+(?<name>\w+)\s*(?:\[\s*(?<size>[^\]]*)\]\s*)?(?::\s*(?<hint>[^=;]+))?\s*(?:=\s*(?<default>[^;]+))?;",
        RegexOptions.Multiline | RegexOptions.Compiled);

    public sealed class Definition
    {
        public string Name { get; set; } = string.Empty;
        public ShaderUniformType Type { get; set; }
        // 0 for a single value
        public int ArraySize { get; set; }
        public float4 DefaultValue { get; set; }
        public bool HasDefault { get; set; }
        // Mat3/Mat4 columns, then array entries in order, laid out like ShaderUniformParam.Elements
        public List<float4>? DefaultElements { get; set; }
        public bool IsColor { get; set; }
        public bool HasRange { get; set; }
        public float2 Range { get; set; }
    }

    // a declared uniform nothing here can hold, shown on the material so it isnt dropped without a word
    public readonly record struct Skipped(string Name, string TypeText, string Reason);

    public static List<Definition> Parse(string shaderCode) => Parse(shaderCode, null);

    public static List<Definition> Parse(string shaderCode, List<Skipped>? skipped)
    {
        var results = new List<Definition>();
        // over the source limit it never draws anyway, dont scan a hundred megabytes of it for names
        if (string.IsNullOrWhiteSpace(shaderCode) || shaderCode.Length > ShaderSourceValidator.MaxSourceBytes)
        {
            return results;
        }

        // strip comments first, a block-commented "uniform float x;" on its own line matches the multiline regex and
        // mints a phantom parameter -xlinka
        shaderCode = ShaderSourceValidator.WithoutComments(shaderCode);

        foreach (Match match in UniformRegex.Matches(shaderCode))
        {
            var typeText = match.Groups["type"].Value.Trim();
            var name = match.Groups["name"].Value.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var hintText = match.Groups["hint"].Value;
            // Godot binds these per viewport and eye, they arent editable material textures. - xlinka
            if (IsFrameTexture(hintText))
                continue;

            if (!TryMapType(typeText, out var uniformType))
            {
                skipped?.Add(new Skipped(name, typeText, "type"));
                continue;
            }

            int arraySize = 0;
            var sizeGroup = match.Groups["size"].Success ? match.Groups["size"] : match.Groups["typesize"];
            if (sizeGroup.Success)
            {
                if (!int.TryParse(sizeGroup.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out arraySize) || arraySize < 1)
                {
                    skipped?.Add(new Skipped(name, typeText + "[" + sizeGroup.Value.Trim() + "]", "size"));
                    continue;
                }
                if (uniformType == ShaderUniformType.TextureCube)
                {
                    skipped?.Add(new Skipped(name, typeText + "[" + arraySize + "]", "type"));
                    continue;
                }
            }

            var def = new Definition
            {
                Name = name,
                Type = uniformType,
                ArraySize = arraySize
            };

            if (!string.IsNullOrEmpty(hintText))
            {
                ParseHints(hintText, def);
            }

            var defaultText = match.Groups["default"].Value;
            if (!string.IsNullOrWhiteSpace(defaultText))
            {
                ParseDefault(def, defaultText.Trim());
            }

            results.Add(def);
        }

        return results;
    }

    private static bool IsFrameTexture(string hints)
    {
        foreach (var hint in SplitHints(hints))
        {
            if (hint is "hint_screen_texture" or "hint_depth_texture" or "hint_normal_roughness_texture")
                return true;
        }
        return false;
    }

    public static bool TryMapType(string typeText, out ShaderUniformType type)
    {
        switch (typeText)
        {
            case "float":
                type = ShaderUniformType.Float;
                return true;
            case "vec2":
                type = ShaderUniformType.Vec2;
                return true;
            case "vec3":
                type = ShaderUniformType.Vec3;
                return true;
            case "vec4":
                type = ShaderUniformType.Vec4;
                return true;
            case "int":
                type = ShaderUniformType.Int;
                return true;
            case "ivec2":
                type = ShaderUniformType.Int2;
                return true;
            case "ivec3":
                type = ShaderUniformType.Int3;
                return true;
            case "ivec4":
                type = ShaderUniformType.Int4;
                return true;
            case "uint":
                type = ShaderUniformType.UInt;
                return true;
            case "uvec2":
                type = ShaderUniformType.UInt2;
                return true;
            case "uvec3":
                type = ShaderUniformType.UInt3;
                return true;
            case "uvec4":
                type = ShaderUniformType.UInt4;
                return true;
            case "bool":
                type = ShaderUniformType.Bool;
                return true;
            case "bvec2":
                type = ShaderUniformType.Bool2;
                return true;
            case "bvec3":
                type = ShaderUniformType.Bool3;
                return true;
            case "bvec4":
                type = ShaderUniformType.Bool4;
                return true;
            case "mat2":
                type = ShaderUniformType.Mat2;
                return true;
            case "mat3":
                type = ShaderUniformType.Mat3;
                return true;
            case "mat4":
                type = ShaderUniformType.Mat4;
                return true;
            // the integer samplers take a picture like any other, what the shader reads from it is up to the shader
            case "sampler2D":
            case "isampler2D":
            case "usampler2D":
                type = ShaderUniformType.Texture2D;
                return true;
            case "samplerCube":
                type = ShaderUniformType.TextureCube;
                return true;
            default:
                type = default;
                return false;
        }
    }

    private static void ParseHints(string hintText, Definition def)
    {
        foreach (var hint in SplitHints(hintText))
        {
            if (hint.StartsWith("hint_range", StringComparison.OrdinalIgnoreCase))
            {
                var range = ParseRange(hint);
                if (range.HasValue)
                {
                    def.HasRange = true;
                    def.Range = range.Value;
                }
            }
            else if (hint.Equals("source_color", StringComparison.OrdinalIgnoreCase) ||
                     hint.Equals("hint_color", StringComparison.OrdinalIgnoreCase))
            {
                def.IsColor = def.Type is ShaderUniformType.Vec3 or ShaderUniformType.Vec4;
            }
        }
    }

    private static List<string> SplitHints(string hintText)
    {
        var hints = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i <= hintText.Length; i++)
        {
            char c = i < hintText.Length ? hintText[i] : ',';
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth = System.Math.Max(0, depth - 1);
            }
            else if (c == ',' && (depth == 0 || i == hintText.Length))
            {
                var hint = hintText[start..i].Trim();
                if (hint.Length > 0)
                    hints.Add(hint);
                start = i + 1;
            }
        }
        return hints;
    }

    private static float2? ParseRange(string hint)
    {
        var start = hint.IndexOf('(');
        var end = hint.IndexOf(')');
        if (start < 0 || end <= start)
        {
            return null;
        }

        var inner = hint.Substring(start + 1, end - start - 1);
        var parts = inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        if (TryParseFloat(parts[0], out var min) && TryParseFloat(parts[1], out var max))
        {
            return new float2(min, max);
        }

        return null;
    }

    // a default the parser cant read leaves the param at zero, same as Godot does for a uniform without one
    private static void ParseDefault(Definition def, string text)
    {
        if (def.ArraySize > 0)
        {
            // past the cap the shader is refused anyway, and filling out a size of two billion here takes
            // the whole bloody game with it - xlinka
            if (def.Type.IsTexture() || def.ArraySize > ShaderSourceValidator.MaxArraySlots)
                return;
            var entries = ArrayEntries(text);
            if (entries == null || entries.Count == 0)
                return;
            var elements = new List<float4>();
            for (int i = 0; i < def.ArraySize; i++)
            {
                if (i < entries.Count && TryParseEntry(def.Type, entries[i], out var value, out var columns))
                {
                    if (columns != null)
                        elements.AddRange(columns);
                    else
                        elements.Add(value);
                }
                else
                {
                    for (int c = System.Math.Max(1, def.Type.Columns()); c > 0; c--)
                        elements.Add(float4.Zero);
                }
            }
            def.DefaultElements = elements;
            def.HasDefault = true;
            return;
        }

        if (TryParseEntry(def.Type, text, out var single, out var singleColumns))
        {
            def.DefaultValue = single;
            def.DefaultElements = singleColumns;
            def.HasDefault = true;
        }
    }

    // { a, b } or float[](a, b) or float[2](a, b), the entries split at the top level
    private static List<string>? ArrayEntries(string text)
    {
        int open = text.IndexOf('{');
        int close = text.LastIndexOf('}');
        if (open < 0 || close <= open)
        {
            open = text.IndexOf("](", StringComparison.Ordinal);
            if (open < 0)
                return null;
            open++;
            close = text.LastIndexOf(')');
            if (close <= open)
                return null;
        }
        return SplitTop(text.Substring(open + 1, close - open - 1));
    }

    private static List<string> SplitTop(string inner)
    {
        var parts = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < inner.Length; i++)
        {
            char c = inner[i];
            if (c is '(' or '{' or '[')
                depth++;
            else if (c is ')' or '}' or ']')
                depth = System.Math.Max(0, depth - 1);
            else if (c == ',' && depth == 0)
            {
                parts.Add(inner[start..i].Trim());
                start = i + 1;
            }
        }
        var last = inner[start..].Trim();
        if (last.Length > 0)
            parts.Add(last);
        return parts;
    }

    // one entry, a scalar, a vector or a matrix. matrices come back as their columns
    private static bool TryParseEntry(ShaderUniformType type, string text, out float4 value, out List<float4>? columns)
    {
        value = default;
        columns = null;
        int size = type.MatrixSize();
        if (size > 0)
        {
            if (!TryMatrix(text, size, out var matrix))
                return false;
            if (type == ShaderUniformType.Mat2)
            {
                value = new float4(matrix[0], matrix[1], matrix[4], matrix[5]);
                return true;
            }
            columns = new List<float4>(size);
            for (int c = 0; c < size; c++)
                columns.Add(new float4(matrix[c * 4], matrix[c * 4 + 1], matrix[c * 4 + 2], matrix[c * 4 + 3]));
            return true;
        }

        int lanes = type.Lanes();
        if (lanes == 1)
        {
            if (!TryScalar(type, text, out var x))
                return false;
            value = new float4(x, 0f, 0f, 0f);
            return true;
        }
        return lanes > 1 && TryVector(type, text, lanes, out value);
    }

    private static bool TryScalar(ShaderUniformType type, string text, out float value)
    {
        text = text.Trim();
        if (type.IsBool())
        {
            if (bool.TryParse(text, out var b))
            {
                value = b ? 1f : 0f;
                return true;
            }
            value = 0f;
            return false;
        }
        if (type.IsInteger())
        {
            var digits = text.TrimEnd('u', 'U');
            if (long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
            {
                value = whole;
                return true;
            }
            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(digits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out whole))
            {
                value = whole;
                return true;
            }
            value = 0f;
            return false;
        }
        return TryParseFloat(text.TrimEnd('f', 'F'), out value);
    }

    // vecN(a, b, ..) or vecN(a) splat, numbers for ints and flags too
    private static bool TryVector(ShaderUniformType type, string text, int components, out float4 value)
    {
        value = default;
        var start = text.IndexOf('(');
        var end = text.LastIndexOf(')');
        if (start < 0 || end <= start)
        {
            return false;
        }

        var parts = SplitTop(text.Substring(start + 1, end - start - 1));
        var scalarType = type.IsBool() ? ShaderUniformType.Bool : type.IsInteger() ? ShaderUniformType.Int : ShaderUniformType.Float;

        if (parts.Count == 1 && components > 1)
        {
            if (!TryScalar(scalarType, parts[0], out var splat))
            {
                return false;
            }
            value = new float4(splat, splat, components >= 3 ? splat : 0f, components >= 4 ? splat : 0f);
            return true;
        }

        if (parts.Count < components)
        {
            return false;
        }

        var values = new float[4];
        for (int i = 0; i < components; i++)
        {
            if (!TryScalar(scalarType, parts[i], out values[i]))
            {
                return false;
            }
        }

        value = new float4(values[0], values[1], values[2], values[3]);
        return true;
    }

    // matN(d) is d down the diagonal, otherwise the numbers fill it column by column. comes back as 16 numbers,
    // column c starting at c * 4
    private static bool TryMatrix(string text, int size, out float[] matrix)
    {
        matrix = new float[16];
        var start = text.IndexOf('(');
        var end = text.LastIndexOf(')');
        if (start < 0 || end <= start)
            return false;
        var parts = SplitTop(text.Substring(start + 1, end - start - 1));
        if (parts.Count == 1 && parts[0].IndexOf('(') < 0)
        {
            if (!TryParseFloat(parts[0], out var diagonal))
                return false;
            for (int i = 0; i < size; i++)
                matrix[i * 4 + i] = diagonal;
            return true;
        }

        var numbers = new List<float>(size * size);
        foreach (var part in parts)
        {
            int open = part.IndexOf('(');
            if (open >= 0)
            {
                int close = part.LastIndexOf(')');
                if (close <= open)
                    return false;
                foreach (var inner in SplitTop(part.Substring(open + 1, close - open - 1)))
                {
                    if (!TryParseFloat(inner, out var n))
                        return false;
                    numbers.Add(n);
                }
            }
            else if (TryParseFloat(part, out var n))
                numbers.Add(n);
            else
                return false;
        }
        if (numbers.Count != size * size)
            return false;
        for (int c = 0; c < size; c++)
        {
            for (int r = 0; r < size; r++)
                matrix[c * 4 + r] = numbers[c * size + r];
        }
        return true;
    }

    private static bool TryParseFloat(string text, out float value)
    {
        return float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
