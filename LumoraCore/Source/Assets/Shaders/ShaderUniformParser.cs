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
    // comments stripped first -xlinka
    private static readonly Regex UniformRegex = new(
        @"^\s*(?:instance\s+)?uniform\s+(?<type>\w+)\s+(?<name>\w+)\s*(?:\[[^\]]*\]\s*)?(?::\s*(?<hint>[^=;]+))?\s*(?:=\s*(?<default>[^;]+))?;",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex BlockCommentRegex = new(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex LineCommentRegex = new(@"//[^\r\n]*", RegexOptions.Compiled);

    public sealed class Definition
    {
        public string Name { get; set; } = string.Empty;
        public ShaderUniformType Type { get; set; }
        public float4 DefaultValue { get; set; }
        public bool HasDefault { get; set; }
        public bool IsColor { get; set; }
        public bool HasRange { get; set; }
        public float2 Range { get; set; }
    }

    public static List<Definition> Parse(string shaderCode)
    {
        var results = new List<Definition>();
        if (string.IsNullOrWhiteSpace(shaderCode))
        {
            return results;
        }

        // strip comments first, a block-commented "uniform float x;" on its own line matches the multiline regex and
        // mints a phantom parameter -xlinka
        shaderCode = BlockCommentRegex.Replace(shaderCode, " ");
        shaderCode = LineCommentRegex.Replace(shaderCode, " ");

        foreach (Match match in UniformRegex.Matches(shaderCode))
        {
            var typeText = match.Groups["type"].Value.Trim();
            var name = match.Groups["name"].Value.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (!TryMapType(typeText, out var uniformType))
            {
                Logging.Logger.Debug($"ShaderUniformParser: skipping uniform '{name}' (unsupported type '{typeText}')");
                continue;
            }

            var def = new Definition
            {
                Name = name,
                Type = uniformType
            };

            var hintText = match.Groups["hint"].Value;
            if (!string.IsNullOrEmpty(hintText))
            {
                ParseHints(hintText, def);
            }

            var defaultText = match.Groups["default"].Value;
            if (!string.IsNullOrEmpty(defaultText))
            {
                if (TryParseDefault(uniformType, defaultText, out var defaultValue))
                {
                    def.DefaultValue = defaultValue;
                    def.HasDefault = true;
                }
            }

            results.Add(def);
        }

        return results;
    }

    private static bool TryMapType(string typeText, out ShaderUniformType type)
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
            case "bool":
                type = ShaderUniformType.Bool;
                return true;
            case "sampler2D":
                type = ShaderUniformType.Texture2D;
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
                def.IsColor = true;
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

    private static bool TryParseDefault(ShaderUniformType type, string text, out float4 value)
    {
        value = default;
        text = text.Trim();

        switch (type)
        {
            case ShaderUniformType.Float:
                if (TryParseFloat(text, out var f))
                {
                    value = new float4(f, 0f, 0f, 0f);
                    return true;
                }
                return false;
            case ShaderUniformType.Int:
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
                {
                    value = new float4(i, 0f, 0f, 0f);
                    return true;
                }
                return false;
            case ShaderUniformType.Bool:
                if (bool.TryParse(text, out var b))
                {
                    value = new float4(b ? 1f : 0f, 0f, 0f, 0f);
                    return true;
                }
                return false;
            case ShaderUniformType.Vec2:
                return TryParseVector(text, 2, out value);
            case ShaderUniformType.Vec3:
                return TryParseVector(text, 3, out value);
            case ShaderUniformType.Vec4:
                return TryParseVector(text, 4, out value);
            default:
                return false;
        }
    }

    private static bool TryParseVector(string text, int components, out float4 value)
    {
        value = default;
        var start = text.IndexOf('(');
        var end = text.LastIndexOf(')');
        if (start < 0 || end <= start)
        {
            return false;
        }

        var inner = text.Substring(start + 1, end - start - 1);
        var parts = inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 1 && components > 1)
        {
            if (!TryParseFloat(parts[0], out var splat))
            {
                return false;
            }
            value = new float4(splat, splat, splat, components >= 4 ? splat : 0f);
            return true;
        }

        if (parts.Length < components)
        {
            return false;
        }

        var values = new float[4];
        for (int i = 0; i < components; i++)
        {
            if (!TryParseFloat(parts[i], out values[i]))
            {
                return false;
            }
        }

        value = new float4(values[0], values[1], values[2], values[3]);
        return true;
    }

    private static bool TryParseFloat(string text, out float value)
    {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
