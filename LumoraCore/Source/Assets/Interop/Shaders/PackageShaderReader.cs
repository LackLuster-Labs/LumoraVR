// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lumora.Core.Assets.Interop.Shaders;

// render commands end at the line boundary - xlinka
internal sealed class PackageShaderReader
{
    private readonly string _s;
    private int _i;

    private static readonly HashSet<string> StateCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cull", "ZWrite", "ZTest", "Blend", "BlendOp", "ColorMask", "Offset", "AlphaToMask", "Lighting", "ZClip", "Conservative",
        "AlphaTest", "SeparateSpecular", "ColorMaterial", "Fog",
    };

    private PackageShaderReader(string text)
    {
        _s = text;
    }

    public static PackageShaderFile Read(string text)
    {
        var r = new PackageShaderReader(text);
        return r.ReadFile();
    }

    private bool End => _i >= _s.Length;

    private char Ch => _i < _s.Length ? _s[_i] : '\0';

    // skips spaces and comments, true when a line ended on the way
    private bool SkipSpace()
    {
        bool newline = false;
        while (_i < _s.Length)
        {
            char c = _s[_i];
            if (c == '\n')
            {
                newline = true;
                _i++;
            }
            else if (char.IsWhiteSpace(c))
                _i++;
            else if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '/')
            {
                while (_i < _s.Length && _s[_i] != '\n')
                    _i++;
            }
            else if (c == '/' && _i + 1 < _s.Length && _s[_i + 1] == '*')
            {
                int end = _s.IndexOf("*/", _i + 2, StringComparison.Ordinal);
                int stop = end < 0 ? _s.Length : end + 2;
                for (int k = _i; k < stop; k++)
                    if (_s[k] == '\n')
                        newline = true;
                _i = stop;
            }
            else
                break;
        }
        return newline;
    }

    private int LineAt(int index)
    {
        int line = 1;
        for (int k = 0; k < index && k < _s.Length; k++)
            if (_s[k] == '\n')
                line++;
        return line;
    }

    private string Word()
    {
        SkipSpace();
        int start = _i;
        while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_' || _s[_i] == '.' || _s[_i] == '-' && _i == start))
            _i++;
        return _s[start.._i];
    }

    private string PeekWord()
    {
        int save = _i;
        var w = Word();
        _i = save;
        return w;
    }

    private string QuotedString()
    {
        SkipSpace();
        if (Ch != '"')
            return "";
        _i++;
        var sb = new StringBuilder();
        while (_i < _s.Length && _s[_i] != '"')
        {
            if (_s[_i] == '\\' && _i + 1 < _s.Length)
                _i++;
            sb.Append(_s[_i]);
            _i++;
        }
        _i++;
        return sb.ToString();
    }

    private bool Accept(char c)
    {
        SkipSpace();
        if (Ch != c)
            return false;
        _i++;
        return true;
    }

    private void SkipBlock()
    {
        SkipSpace();
        if (Ch != '{')
            return;
        int depth = 0;
        while (_i < _s.Length)
        {
            SkipSpace();
            if (End)
                break;
            char c = _s[_i];
            if (c == '"')
            {
                QuotedString();
                continue;
            }
            if (IsProgramStart())
            {
                ReadProgram();
                continue;
            }
            _i++;
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0)
                return;
        }
    }

    private bool IsProgramStart()
    {
        foreach (var marker in new[] { "CGPROGRAM", "CGINCLUDE", "HLSLPROGRAM", "HLSLINCLUDE", "GLSLPROGRAM", "GLSLINCLUDE" })
            if (string.CompareOrdinal(_s, _i, marker, 0, marker.Length) == 0
                && (_i + marker.Length >= _s.Length || !char.IsLetterOrDigit(_s[_i + marker.Length])))
                return true;
        return false;
    }

    private (PackageShaderProgram Program, bool Include) ReadProgram()
    {
        var w = Word();
        bool include = w.EndsWith("INCLUDE", StringComparison.Ordinal);
        var language = w.StartsWith("HLSL", StringComparison.Ordinal) ? ProgramLanguage.Hlsl
            : w.StartsWith("GLSL", StringComparison.Ordinal) ? ProgramLanguage.Glsl : ProgramLanguage.Cg;
        string endMarker = language switch { ProgramLanguage.Hlsl => "ENDHLSL", ProgramLanguage.Glsl => "ENDGLSL", _ => "ENDCG" };
        int start = _i;
        int end = start;
        while (true)
        {
            end = _s.IndexOf(endMarker, end, StringComparison.Ordinal);
            if (end < 0)
            {
                end = _s.Length;
                _i = end;
                break;
            }
            bool before = end == 0 || !char.IsLetterOrDigit(_s[end - 1]) && _s[end - 1] != '_';
            bool after = end + endMarker.Length >= _s.Length || !char.IsLetterOrDigit(_s[end + endMarker.Length]);
            if (before && after)
            {
                _i = end + endMarker.Length;
                break;
            }
            end += endMarker.Length;
        }
        return (new PackageShaderProgram { Language = language, Text = _s[start..end], Line = LineAt(start) }, include);
    }

    private PackageShaderFile ReadFile()
    {
        var file = new PackageShaderFile();
        while (!End)
        {
            SkipSpace();
            if (End)
                break;
            var w = Word();
            if (w.Equals("Shader", StringComparison.OrdinalIgnoreCase))
            {
                file.Name = QuotedString();
                if (Accept('{'))
                    ReadShaderBody(file, new PackageShaderState());
                break;
            }
            if (w.Length == 0)
                _i++;
        }
        if (file.SubShaders.Count == 0)
            throw new ShaderConversionException("the shader file holds no sub shader");
        return file;
    }

    private void ReadShaderBody(PackageShaderFile file, PackageShaderState outer)
    {
        while (!End)
        {
            SkipSpace();
            if (Accept('}'))
                return;
            if (IsProgramStart())
            {
                var (program, include) = ReadProgram();
                if (include)
                    file.Includes.Add(program);
                continue;
            }
            var w = Word();
            if (w.Length == 0)
            {
                _i++;
                continue;
            }
            switch (w.ToLowerInvariant())
            {
                case "properties":
                    if (Accept('{'))
                        ReadProperties(file);
                    break;
                case "subshader":
                    if (Accept('{'))
                    {
                        var sub = new PackageSubShader();
                        sub.State.Merge(outer);
                        ReadSubShader(sub, file);
                        file.SubShaders.Add(sub);
                    }
                    break;
                case "category":
                    if (Accept('{'))
                        ReadShaderBody(file, outer.Copy());
                    break;
                case "fallback":
                    {
                        SkipSpace();
                        file.Fallback = Ch == '"' ? QuotedString() : Word();
                        break;
                    }
                case "customeditor":
                case "customeditorforrenderpipeline":
                    QuotedString();
                    if (w.Length > "customeditor".Length)
                        QuotedString();
                    break;
                case "dependency":
                    QuotedString();
                    Accept('=');
                    QuotedString();
                    break;
                default:
                    if (StateCommands.Contains(w) || w.Equals("Stencil", StringComparison.OrdinalIgnoreCase))
                        ReadStateCommand(w, outer);
                    break;
            }
        }
    }

    private void ReadProperties(PackageShaderFile file)
    {
        while (!End)
        {
            SkipSpace();
            if (Accept('}'))
                return;
            var attributes = new List<string>();
            while (Ch == '[')
            {
                int depth = 0;
                int start = _i + 1;
                while (_i < _s.Length)
                {
                    if (_s[_i] == '[') depth++;
                    else if (_s[_i] == ']' && --depth == 0)
                        break;
                    _i++;
                }
                attributes.Add(_s[start.._i].Trim());
                _i++;
                SkipSpace();
            }
            var name = Word();
            if (name.Length == 0)
            {
                _i++;
                continue;
            }
            if (!Accept('('))
                continue;
            var p = new PackageShaderProperty { Name = name, Display = QuotedString() };
            p.Attributes.AddRange(attributes);
            Accept(',');
            SkipSpace();
            int typeStart = _i;
            int depth2 = 0;
            while (_i < _s.Length)
            {
                if (_s[_i] == '(') depth2++;
                else if (_s[_i] == ')')
                {
                    if (depth2 == 0)
                        break;
                    depth2--;
                }
                _i++;
            }
            var typeText = _s[typeStart.._i].Trim();
            _i++;
            SetKind(p, typeText);
            if (Accept('='))
            {
                SkipSpace();
                if (Ch == '(')
                {
                    _i++;
                    int start = _i;
                    while (_i < _s.Length && _s[_i] != ')')
                        _i++;
                    var parts = _s[start.._i].Split(',');
                    for (int k = 0; k < parts.Length && k < 4; k++)
                        p.Default[k] = Number(parts[k]);
                    _i++;
                }
                else if (Ch == '"')
                {
                    p.TextureDefault = QuotedString();
                    SkipSpace();
                    if (Ch == '{')
                        SkipBlock();
                }
                else
                {
                    int start = _i;
                    while (_i < _s.Length && !char.IsWhiteSpace(_s[_i]) && _s[_i] != '}' && _s[_i] != '[')
                        _i++;
                    p.Default[0] = Number(_s[start.._i]);
                }
            }
            file.Properties.Add(p);
        }
    }

    private static float Number(string text)
        => float.TryParse(text.Trim().TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;

    private static void SetKind(PackageShaderProperty p, string type)
    {
        var lower = type.ToLowerInvariant();
        if (lower.StartsWith("range", StringComparison.Ordinal))
        {
            p.Kind = PackagePropertyKind.Range;
            int open = type.IndexOf('(');
            int close = type.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                var parts = type[(open + 1)..close].Split(',');
                if (parts.Length >= 2)
                {
                    p.Min = Number(parts[0]);
                    p.Max = Number(parts[1]);
                }
            }
            return;
        }
        p.Kind = lower switch
        {
            "int" or "integer" => PackagePropertyKind.Int,
            "color" => PackagePropertyKind.Color,
            "vector" => PackagePropertyKind.Vector,
            "2d" or "any" or "rect" => PackagePropertyKind.Texture2D,
            "3d" => PackagePropertyKind.Texture3D,
            "cube" => PackagePropertyKind.Cube,
            "2darray" or "cubearray" => PackagePropertyKind.TextureArray,
            _ => PackagePropertyKind.Float,
        };
    }

    private void ReadTags(Dictionary<string, string> tags)
    {
        if (!Accept('{'))
            return;
        while (!End)
        {
            SkipSpace();
            if (Accept('}'))
                return;
            if (Ch != '"')
            {
                _i++;
                continue;
            }
            var key = QuotedString();
            Accept('=');
            var value = QuotedString();
            tags[key] = value;
        }
    }

    private void ReadSubShader(PackageSubShader sub, PackageShaderFile file)
    {
        while (!End)
        {
            SkipSpace();
            if (Accept('}'))
                return;
            if (IsProgramStart())
            {
                var (program, include) = ReadProgram();
                if (include)
                    sub.Includes.Add(program);
                else
                {
                    program.State = sub.State.Copy();
                    sub.Programs.Add(program);
                }
                continue;
            }
            var w = Word();
            if (w.Length == 0)
            {
                _i++;
                continue;
            }
            switch (w.ToLowerInvariant())
            {
                case "tags":
                    ReadTags(sub.Tags);
                    break;
                case "lod":
                    sub.Lod = (int)Number(Word());
                    break;
                case "pass":
                    if (Accept('{'))
                    {
                        var pass = new PackageShaderPass();
                        pass.State.Merge(sub.State);
                        ReadPass(pass);
                        sub.Passes.Add(pass);
                    }
                    break;
                case "usepass":
                    sub.Passes.Add(new PackageShaderPass { UsePass = QuotedString() });
                    break;
                case "grabpass":
                    {
                        var pass = new PackageShaderPass { Grab = true };
                        ReadGrabPass(pass);
                        sub.Passes.Add(pass);
                        break;
                    }
                case "name":
                    QuotedString();
                    break;
                default:
                    if (StateCommands.Contains(w) || w.Equals("Stencil", StringComparison.OrdinalIgnoreCase))
                        ReadStateCommand(w, sub.State);
                    break;
            }
        }
    }

    private void ReadGrabPass(PackageShaderPass pass)
    {
        if (!Accept('{'))
            return;
        while (!End && !Accept('}'))
        {
            if (Ch == '"')
            {
                pass.GrabTexture = QuotedString();
                continue;
            }
            var word = Word();
            if (word.Equals("Tags", StringComparison.OrdinalIgnoreCase))
                ReadTags(pass.Tags);
            else if (word.Equals("Name", StringComparison.OrdinalIgnoreCase))
                pass.Name = QuotedString();
            else if (Ch == '{')
                SkipBlock();
            else if (word.Length == 0)
                _i++;
        }
    }

    private void ReadPass(PackageShaderPass pass)
    {
        while (!End)
        {
            SkipSpace();
            if (Accept('}'))
                return;
            if (IsProgramStart())
            {
                var (program, include) = ReadProgram();
                if (!include)
                    pass.Program = program;
                continue;
            }
            var w = Word();
            if (w.Length == 0)
            {
                _i++;
                continue;
            }
            switch (w.ToLowerInvariant())
            {
                case "name":
                    pass.Name = QuotedString();
                    break;
                case "tags":
                    ReadTags(pass.Tags);
                    break;
                case "settexture":
                    pass.FixedFunction = true;
                    SkipLine();
                    SkipBlock();
                    break;
                case "material":
                case "bindchannels":
                    pass.FixedFunction = true;
                    SkipBlock();
                    break;
                case "combine":
                case "color":
                case "constantcolor":
                    pass.FixedFunction = true;
                    SkipLine();
                    break;
                default:
                    if (StateCommands.Contains(w) || w.Equals("Stencil", StringComparison.OrdinalIgnoreCase))
                        ReadStateCommand(w, pass.State);
                    break;
            }
        }
    }

    private void SkipLine()
    {
        while (_i < _s.Length && _s[_i] != '\n' && _s[_i] != '{' && _s[_i] != '}')
            _i++;
    }

    private void ReadStateCommand(string command, PackageShaderState state)
    {
        if (command.Equals("Stencil", StringComparison.OrdinalIgnoreCase))
        {
            if (!Accept('{'))
                return;
            while (!End)
            {
                SkipSpace();
                if (Accept('}'))
                    return;
                var key = Word();
                if (key.Length == 0)
                {
                    _i++;
                    continue;
                }
                state.Stencil[key] = Value();
            }
            return;
        }
        if (command.Equals("Fog", StringComparison.OrdinalIgnoreCase))
        {
            SkipBlock();
            return;
        }
        var args = new List<string>();
        while (!End)
        {
            int save = _i;
            if (SkipSpace())
            {
                _i = save;
                break;
            }
            if (Ch is '}' or '{')
                break;
            if (Ch == ',')
            {
                _i++;
                args.Add(",");
                continue;
            }
            var v = Value();
            if (v.Length == 0)
            {
                _i++;
                continue;
            }
            args.Add(v);
        }
        state.Commands[command] = args;
    }

    // a word, a number or [_Property]
    private string Value()
    {
        SkipSpace();
        if (Ch == '[')
        {
            int start = _i;
            while (_i < _s.Length && _s[_i] != ']')
                _i++;
            _i++;
            return _s[start.._i];
        }
        int s = _i;
        while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] is '_' or '.' or '-' or '+'))
            _i++;
        return _s[s.._i];
    }
}
