// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

// preprocessing uses desktop player defines and removes editor-only blocks before parsing - xlinka
public sealed class PackageScriptLexer
{
    private static readonly HashSet<string> BuildDefines = new(StringComparer.Ordinal)
    {
        "COMPILER_UDONSHARP", "UDONSHARP", "UDON", "VRC_SDK_VRCSDK3", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN",
        "UNITY_64", "ENABLE_MONO", "NET_4_6", "NET_STANDARD_2_0", "CSHARP_7_3_OR_NEWER", "UNITY_POST_PROCESSING_STACK_V2",
    };

    private static readonly string[] Symbols =
    {
        "<<=", "??=", "...",
        "=>", "==", "!=", "<=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<", "??", "?.", "::",
        "{", "}", "(", ")", "[", "]", ";", ",", ".", ":", "?", "=", "<", ">", "+", "-", "*", "/", "%", "&", "|", "^", "!", "~",
    };

    private readonly string _text;
    private readonly HashSet<string> _defines;
    private int _at;
    private int _line = 1;
    private bool _glued;
    private readonly List<PackageScriptToken> _tokens = new();

    // each open #if: whether its own branch is on, whether one of its branches already was, and whether it sits
    // inside a dead region
    private readonly Stack<(bool On, bool Taken, bool Outer)> _conditions = new();

    public int DroppedLines { get; private set; }

    private PackageScriptLexer(string text, IEnumerable<string>? defines)
    {
        _text = text;
        _defines = new HashSet<string>(BuildDefines, StringComparer.Ordinal);
        if (defines != null)
            _defines.UnionWith(defines);
    }

    public static List<PackageScriptToken> Read(string text, out int droppedLines, IEnumerable<string>? defines = null)
    {
        var lexer = new PackageScriptLexer(text, defines);
        lexer.Run();
        droppedLines = lexer.DroppedLines;
        return lexer._tokens;
    }

    private bool Live => _conditions.Count == 0 || (_conditions.Peek().On && _conditions.Peek().Outer);

    private void Run()
    {
        bool lineStart = true;
        while (_at < _text.Length)
        {
            char c = _text[_at];
            if (c == '\n')
            {
                _at++;
                _line++;
                lineStart = true;
                _glued = false;
                if (!Live)
                    DroppedLines++;
                continue;
            }
            if (c is ' ' or '\t' or '\r' or '\f' or '\v' or '﻿')
            {
                _at++;
                _glued = false;
                continue;
            }
            if (c == '#' && lineStart)
            {
                Directive();
                continue;
            }
            lineStart = false;
            if (c == '/' && Next('/'))
            {
                while (_at < _text.Length && _text[_at] != '\n')
                    _at++;
                _glued = false;
                continue;
            }
            if (c == '/' && Next('*'))
            {
                _at += 2;
                while (_at < _text.Length && !(_text[_at] == '*' && Next('/')))
                {
                    if (_text[_at] == '\n')
                    {
                        _line++;
                        if (!Live)
                            DroppedLines++;
                    }
                    _at++;
                }
                _at = System.Math.Min(_text.Length, _at + 2);
                _glued = false;
                continue;
            }
            if (!Live)
            {
                SkipDeadToken();
                continue;
            }
            Token();
        }
        if (_conditions.Count > 0)
            throw new PackageScriptException(_line, "an #if is never closed");
        _tokens.Add(new PackageScriptToken(PackageScriptTokenKind.End, string.Empty, _line, false));
    }

    // strings in a dead region still have to be skipped whole, a quote in one would throw the rest off
    private void SkipDeadToken()
    {
        char c = _text[_at];
        if (c == '"' || c == '\'' || (c is '$' or '@' && _at + 1 < _text.Length && _text[_at + 1] is '"' or '$' or '@'))
        {
            try
            {
                Token();
                _tokens.RemoveAt(_tokens.Count - 1);
            }
            catch (PackageScriptException)
            {
                _at++;
            }
            return;
        }
        _at++;
    }

    private bool Next(char c) => _at + 1 < _text.Length && _text[_at + 1] == c;

    private void Add(PackageScriptTokenKind kind, string text)
    {
        _tokens.Add(new PackageScriptToken(kind, text, _line, _glued));
        _glued = true;
    }

    private void Token()
    {
        char c = _text[_at];
        int line = _line;
        if (char.IsLetter(c) || c == '_' || (c == '@' && _at + 1 < _text.Length && (char.IsLetter(_text[_at + 1]) || _text[_at + 1] == '_')))
        {
            if (c == '@')
                _at++;
            int start = _at;
            while (_at < _text.Length && (char.IsLetterOrDigit(_text[_at]) || _text[_at] == '_'))
                _at++;
            Add(PackageScriptTokenKind.Word, _text[start.._at]);
            return;
        }
        if (char.IsAsciiDigit(c) || (c == '.' && _at + 1 < _text.Length && char.IsAsciiDigit(_text[_at + 1])))
        {
            Number();
            return;
        }
        if (c == '"')
        {
            Add(PackageScriptTokenKind.String, QuotedString());
            return;
        }
        if (c == '@' && Next('"'))
        {
            _at++;
            Add(PackageScriptTokenKind.String, VerbatimString());
            return;
        }
        if (c == '$' && (Next('"') || Next('@')))
        {
            _at++;
            bool verbatim = false;
            if (_text[_at] == '@')
            {
                verbatim = true;
                _at++;
            }
            Add(PackageScriptTokenKind.Interpolated, InterpolatedBody(verbatim));
            return;
        }
        if (c == '@' && Next('$'))
        {
            _at += 2;
            Add(PackageScriptTokenKind.Interpolated, InterpolatedBody(verbatim: true));
            return;
        }
        if (c == '\'')
        {
            Add(PackageScriptTokenKind.Char, CharLiteral());
            return;
        }
        foreach (var symbol in Symbols)
        {
            if (string.CompareOrdinal(_text, _at, symbol, 0, symbol.Length) == 0)
            {
                _at += symbol.Length;
                Add(PackageScriptTokenKind.Symbol, symbol);
                return;
            }
        }
        throw new PackageScriptException(line, $"'{c}' has no meaning here");
    }

    private void Number()
    {
        int start = _at;
        bool real = false;
        if (_text[_at] == '0' && _at + 1 < _text.Length && _text[_at + 1] is 'x' or 'X' or 'b' or 'B')
        {
            _at += 2;
            while (_at < _text.Length && (char.IsAsciiHexDigit(_text[_at]) || _text[_at] == '_'))
                _at++;
        }
        else
        {
            while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] == '_'))
                _at++;
            if (_at + 1 < _text.Length && _text[_at] == '.' && char.IsAsciiDigit(_text[_at + 1]))
            {
                real = true;
                _at++;
                while (_at < _text.Length && (char.IsAsciiDigit(_text[_at]) || _text[_at] == '_'))
                    _at++;
            }
            if (_at < _text.Length && _text[_at] is 'e' or 'E')
            {
                real = true;
                _at++;
                if (_at < _text.Length && _text[_at] is '+' or '-')
                    _at++;
                while (_at < _text.Length && char.IsAsciiDigit(_text[_at]))
                    _at++;
            }
        }
        while (_at < _text.Length && _text[_at] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M' or 'u' or 'U' or 'l' or 'L')
        {
            if (_text[_at] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M')
                real = true;
            _at++;
        }
        Add(real ? PackageScriptTokenKind.Real : PackageScriptTokenKind.Integer, _text[start.._at].Replace("_", string.Empty));
    }

    private string QuotedString()
    {
        int line = _line;
        _at++;
        var text = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length || _text[_at] == '\n')
                throw new PackageScriptException(line, "a string has no closing quote");
            char c = _text[_at++];
            if (c == '"')
                return text.ToString();
            if (c == '\\')
                text.Append(Escape(line));
            else
                text.Append(c);
        }
    }

    private string VerbatimString()
    {
        int line = _line;
        _at++;
        var text = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length)
                throw new PackageScriptException(line, "a string has no closing quote");
            char c = _text[_at++];
            if (c == '\n')
                _line++;
            if (c == '"')
            {
                if (_at < _text.Length && _text[_at] == '"')
                {
                    _at++;
                    text.Append('"');
                    continue;
                }
                return text.ToString();
            }
            text.Append(c);
        }
    }

    // the raw text between the quotes, escapes left as written so the parser can still find each hole's braces
    private string InterpolatedBody(bool verbatim)
    {
        int line = _line;
        _at++;
        int start = _at;
        int depth = 0;
        while (true)
        {
            if (_at >= _text.Length)
                throw new PackageScriptException(line, "an interpolated string has no closing quote");
            char c = _text[_at];
            if (c == '\n')
            {
                if (!verbatim && depth == 0)
                    throw new PackageScriptException(line, "an interpolated string has no closing quote");
                _line++;
            }
            if (depth == 0)
            {
                if (c == '"')
                {
                    if (verbatim && _at + 1 < _text.Length && _text[_at + 1] == '"')
                    {
                        _at += 2;
                        continue;
                    }
                    var body = _text[start.._at];
                    _at++;
                    return (verbatim ? "@" : "") + body;
                }
                if (c == '\\' && !verbatim)
                {
                    _at += 2;
                    continue;
                }
                if (c == '{')
                {
                    if (_at + 1 < _text.Length && _text[_at + 1] == '{')
                    {
                        _at += 2;
                        continue;
                    }
                    depth = 1;
                }
                _at++;
                continue;
            }
            if (c == '{')
                depth++;
            else if (c == '}')
                depth--;
            else if (c == '"')
            {
                // a string inside a hole
                QuotedString();
                continue;
            }
            _at++;
        }
    }

    private string CharLiteral()
    {
        int line = _line;
        _at++;
        if (_at >= _text.Length)
            throw new PackageScriptException(line, "a character has no closing quote");
        char c = _text[_at++];
        string value = c == '\\' ? Escape(line) : c.ToString();
        if (_at >= _text.Length || _text[_at] != '\'')
            throw new PackageScriptException(line, "a character has no closing quote");
        _at++;
        return value;
    }

    private string Escape(int line)
    {
        if (_at >= _text.Length)
            throw new PackageScriptException(line, "an escape runs off the end");
        char e = _text[_at++];
        switch (e)
        {
            case 'n': return "\n";
            case 'r': return "\r";
            case 't': return "\t";
            case '0': return "\0";
            case 'a': return "\a";
            case 'b': return "\b";
            case 'f': return "\f";
            case 'v': return "\v";
            case '\\': return "\\";
            case '"': return "\"";
            case '\'': return "'";
            case 'u':
            case 'x':
                {
                    int start = _at;
                    while (_at < _text.Length && _at - start < 4 && char.IsAsciiHexDigit(_text[_at]))
                        _at++;
                    if (_at == start)
                        throw new PackageScriptException(line, "an escape needs hex digits");
                    return ((char)int.Parse(_text[start.._at], NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
                }
            default:
                throw new PackageScriptException(line, $"'\\{e}' is not an escape");
        }
    }

    // ---------------------------------------------------------------- # lines

    private void Directive()
    {
        int start = _at;
        while (_at < _text.Length && _text[_at] != '\n')
            _at++;
        var line = _text[(start + 1).._at].Trim();
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0)
            line = line[..comment].Trim();
        int space = 0;
        while (space < line.Length && char.IsLetter(line[space]))
            space++;
        var word = line[..space];
        var rest = line[space..].Trim();
        switch (word)
        {
            case "if":
                {
                    bool outer = Live;
                    bool on = outer && Condition(rest);
                    _conditions.Push((on, on, outer));
                    break;
                }
            case "elif":
                {
                    if (_conditions.Count == 0)
                        throw new PackageScriptException(_line, "#elif with no #if");
                    var (_, taken, outer) = _conditions.Pop();
                    bool on = outer && !taken && Condition(rest);
                    _conditions.Push((on, taken || on, outer));
                    break;
                }
            case "else":
                {
                    if (_conditions.Count == 0)
                        throw new PackageScriptException(_line, "#else with no #if");
                    var (_, taken, outer) = _conditions.Pop();
                    _conditions.Push((outer && !taken, true, outer));
                    break;
                }
            case "endif":
                if (_conditions.Count == 0)
                    throw new PackageScriptException(_line, "#endif with no #if");
                _conditions.Pop();
                break;
            case "define":
                if (Live)
                    _defines.Add(rest);
                break;
            case "undef":
                if (Live)
                    _defines.Remove(rest);
                break;
        }
    }

    // ! && || == != and parentheses over define names, true and false
    private bool Condition(string text)
    {
        int at = 0;
        bool value = Or(text, ref at);
        return value;
    }

    private bool Or(string text, ref int at)
    {
        bool value = And(text, ref at);
        while (Skip(text, ref at, "||"))
            value = And(text, ref at) | value;
        return value;
    }

    private bool And(string text, ref int at)
    {
        bool value = Equality(text, ref at);
        while (Skip(text, ref at, "&&"))
            value = Equality(text, ref at) & value;
        return value;
    }

    private bool Equality(string text, ref int at)
    {
        bool value = Unary(text, ref at);
        while (true)
        {
            if (Skip(text, ref at, "=="))
                value = value == Unary(text, ref at);
            else if (Skip(text, ref at, "!="))
                value = value != Unary(text, ref at);
            else
                return value;
        }
    }

    private bool Unary(string text, ref int at)
    {
        if (Skip(text, ref at, "!"))
            return !Unary(text, ref at);
        if (Skip(text, ref at, "("))
        {
            bool inner = Or(text, ref at);
            Skip(text, ref at, ")");
            return inner;
        }
        SkipSpace(text, ref at);
        int start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_'))
            at++;
        var name = text[start..at];
        return name switch
        {
            "true" => true,
            "false" => false,
            _ => IsDefined(name),
        };
    }

    private bool IsDefined(string name)
    {
        if (_defines.Contains(name))
            return true;
        // the version symbols, 2019_4_OR_NEWER and friends, hold up to the 2022.3 player
        const string prefix = "UNITY_", suffix = "_OR_NEWER";
        if (name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(suffix, StringComparison.Ordinal))
        {
            var parts = name[prefix.Length..^suffix.Length].Split('_');
            if (parts.Length >= 1 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major))
            {
                int minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? m : 0;
                return major < 2022 || (major == 2022 && minor <= 3);
            }
        }
        return false;
    }

    private static bool Skip(string text, ref int at, string what)
    {
        SkipSpace(text, ref at);
        if (string.CompareOrdinal(text, at, what, 0, what.Length) != 0)
            return false;
        at += what.Length;
        return true;
    }

    private static void SkipSpace(string text, ref int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
            at++;
    }
}
