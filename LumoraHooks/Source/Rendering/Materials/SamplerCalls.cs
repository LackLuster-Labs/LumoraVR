// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Godot.Hooks;

// sampler uniforms that land in the same argument of one of the shaders own functions. godot gives that argument one
// filter and repeat for every call and refuses the compile when two calls differ, so those uniforms move together or
// not at all
// a macro is only text and passes its arguments on, a function argument is what holds the setting
// a branch it cant decide counts both ways, null when the shader cant be read for sure -xlinka
internal static class SamplerCalls
{
    private static readonly string[] RendererLabels = { "RENDERER_COMPATIBILITY", "RENDERER_MOBILE", "RENDERER_FORWARD_PLUS" };

    // a sampler typed name followed by what only an argument list has, a uniform ends on a colon or semicolon. or a
    // macro that could write one
    private static readonly Regex SamplerArgument = new(@"\b[iu]?sampler(?:2D|3D|Cube|External)\w*\s+\w+\s*[,)\[]|^[ \t]*#[ \t]*define\b[^\n]*sampler",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static List<string[]>? Shared(string flat, IEnumerable<string> samplers)
    {
        // no function takes a sampler, nothing to share. skips the full read of a huge avatar shader
        if (!SamplerArgument.IsMatch(flat))
            return new List<string[]>();
        var lines = ShaderDeclarations.Lines(flat);
        if (lines == null)
            return null;
        var reader = new Reader(samplers);
        return reader.Preprocess(lines) && reader.Calls() ? reader.Groups() : null;
    }

    private struct Branch
    {
        public bool? Outer;
        public bool? Taken;
        public bool? Active;
        public bool SawElse;
    }

    private sealed record Macro(string[] Params, List<string> Body);

    private sealed class Reader
    {
        private readonly HashSet<string> _samplers;
        // true for sure, null when only a branch that may not be taken defined it
        private readonly Dictionary<string, bool?> _defined = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Macro>> _macros = new(StringComparer.Ordinal);
        // function, its sampler arguments by name
        private readonly Dictionary<string, Dictionary<string, int>> _functions = new(StringComparer.Ordinal);
        private readonly HashSet<string> _argumentNames = new(StringComparer.Ordinal);
        // u: uniform, f: function argument, m: macro argument, each to where it passes the sampler on
        private readonly Dictionary<string, HashSet<string>> _edges = new(StringComparer.Ordinal);
        private readonly StringBuilder _code = new();

        public Reader(IEnumerable<string> samplers) => _samplers = new HashSet<string>(samplers, StringComparer.Ordinal);

        public bool Preprocess(string[] lines)
        {
            // the renderer the compiler runs under isnt known here, so its comparisons stay undecided
            _defined["CURRENT_RENDERER"] = true;
            for (int i = 0; i < RendererLabels.Length; i++)
            {
                _defined[RendererLabels[i]] = true;
                _values[RendererLabels[i]] = i.ToString(CultureInfo.InvariantCulture);
            }
            var branches = new List<Branch>();
            foreach (var line in lines)
            {
                bool? active = branches.Count == 0 ? true : branches[^1].Active;
                var text = line.TrimStart(' ', '\t');
                if (text.StartsWith('#'))
                {
                    if (!Directive(text.Substring(1).TrimStart(' ', '\t'), branches, active))
                        return false;
                    continue;
                }
                if (active != false)
                    _code.Append(line).Append('\n');
            }
            return branches.Count == 0;
        }

        private bool Directive(string text, List<Branch> branches, bool? active)
        {
            int at = 0;
            while (at < text.Length && Word(text[at], at == 0))
                at++;
            string name = text.Substring(0, at);
            string rest = text.Substring(at).Trim();
            switch (name)
            {
                case "if":
                case "ifdef":
                case "ifndef":
                {
                    bool? value = active == false ? false : name == "if" ? Condition(rest) : name == "ifdef" ? Defined(rest) : Not(Defined(rest));
                    branches.Add(new Branch { Outer = active, Taken = value, Active = And(active, value) });
                    return true;
                }
                case "elif":
                {
                    if (branches.Count == 0 || branches[^1].SawElse)
                        return false;
                    var top = branches[^1];
                    bool? value = top.Outer == false ? false : Condition(rest);
                    top.Active = And(top.Outer, And(Not(top.Taken), value));
                    top.Taken = Or(top.Taken, value);
                    branches[^1] = top;
                    return true;
                }
                case "else":
                {
                    if (branches.Count == 0 || branches[^1].SawElse)
                        return false;
                    var top = branches[^1];
                    top.Active = And(top.Outer, Not(top.Taken));
                    top.Taken = true;
                    top.SawElse = true;
                    branches[^1] = top;
                    return true;
                }
                case "endif":
                    if (branches.Count == 0)
                        return false;
                    branches.RemoveAt(branches.Count - 1);
                    return true;
            }
            if (active == false)
                return true;
            switch (name)
            {
                case "define":
                    return Define(rest, active);
                case "undef":
                    if (_macros.ContainsKey(rest))
                        return false;
                    if (active == true)
                    {
                        _defined.Remove(rest);
                        _values.Remove(rest);
                    }
                    else if (_defined.ContainsKey(rest))
                    {
                        _defined[rest] = null;
                    }
                    return true;
                default:
                    // an include left unread, a pragma that turns the preprocessor off, an error
                    return false;
            }
        }

        private bool Define(string rest, bool? active)
        {
            int at = 0;
            while (at < rest.Length && Word(rest[at], at == 0))
                at++;
            if (at == 0)
                return false;
            string label = rest.Substring(0, at);
            _defined[label] = active == true || (_defined.TryGetValue(label, out var was) && was == true) ? true : null;
            if (at < rest.Length && rest[at] == '(')
            {
                int close = rest.IndexOf(')', at);
                var body = close < 0 ? null : Tokens(rest.Substring(close + 1));
                if (body == null)
                    return false;
                var names = rest.Substring(at + 1, close - at - 1).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (!_macros.TryGetValue(label, out var list))
                    _macros[label] = list = new List<Macro>();
                list.Add(new Macro(names, body));
                return true;
            }
            _values[label] = rest.Substring(at).Trim();
            return true;
        }

        private bool? Defined(string label) => _defined.TryGetValue(label, out var known) ? known : false;

        public bool Calls()
        {
            var tokens = Tokens(_code.ToString());
            if (tokens == null)
                return false;
            var bodies = new List<(string Name, int Start, int End)>();
            int depth = 0;
            for (int i = 0; i < tokens.Count; i++)
            {
                string token = tokens[i];
                if (token == "{")
                    depth++;
                else if (token == "}" && --depth < 0)
                    return false;
                if (depth != 0 || !IsWord(token) || i + 1 >= tokens.Count || tokens[i + 1] != "(")
                    continue;
                int close = Close(tokens, i + 1);
                if (close < 0)
                    return false;
                if (close + 1 < tokens.Count && tokens[close + 1] == "{")
                {
                    int end = Close(tokens, close + 1);
                    if (end < 0)
                        return false;
                    if (!_functions.TryGetValue(token, out var own))
                        _functions[token] = own = new Dictionary<string, int>(StringComparer.Ordinal);
                    if (!SamplerArguments(tokens, i + 2, close, own))
                        return false;
                    bodies.Add((token, close + 2, end));
                    i = end;
                    continue;
                }
                i = close;
            }
            if (depth != 0)
                return false;
            foreach (var (name, list) in _macros)
            {
                foreach (var macro in list)
                {
                    if (!Body(macro.Body, 0, macro.Body.Count, name, macro.Params))
                        return false;
                }
            }
            foreach (var (name, start, end) in bodies)
            {
                if (!Body(tokens, start, end, name, null))
                    return false;
            }
            return true;
        }

        // false when a macro in an argument could make it a sampler
        private bool SamplerArguments(List<string> t, int from, int to, Dictionary<string, int> into)
        {
            int index = 0;
            foreach (var (start, end) in Split(t, from, to))
            {
                bool sampler = false;
                string? name = null;
                for (int i = start; i < end && t[i] != "["; i++)
                {
                    if (!IsWord(t[i]))
                        continue;
                    if (_macros.ContainsKey(t[i]) || (_values.TryGetValue(t[i], out var body) && body.Contains("sampler", StringComparison.Ordinal)))
                        return false;
                    sampler |= t[i].StartsWith("sampler", StringComparison.Ordinal) || t[i].StartsWith("isampler", StringComparison.Ordinal)
                        || t[i].StartsWith("usampler", StringComparison.Ordinal);
                    name = t[i];
                }
                if (sampler && name != null)
                {
                    into[name] = index;
                    _argumentNames.Add(name);
                }
                index++;
            }
            return true;
        }

        // every call in a function or macro body that hands a sampler to a function or macro of the shader. a call
        // whose callee or argument a macro could turn into anything fails the read
        private bool Body(List<string> t, int start, int end, string owner, string[]? macroParams)
        {
            for (int i = start; i < end; i++)
            {
                string callee = t[i];
                if (!IsWord(callee) || i + 1 >= end || t[i + 1] != "(")
                    continue;
                int close = Close(t, i + 1);
                if (close < 0 || close >= end)
                    return false;
                int index = 0;
                foreach (var (from, to) in Split(t, i + 2, close))
                {
                    int slot = index++;
                    string? source = Source(t, from, to, owner, macroParams, out bool unsure);
                    if (unsure)
                        return false;
                    if (source == null)
                        continue;
                    if ((i > start && t[i - 1] == "##") || (macroParams != null && Array.IndexOf(macroParams, callee) >= 0))
                        return false;
                    string? name = Resolve(callee);
                    if (name == null)
                        return false;
                    string target;
                    if (_macros.ContainsKey(name))
                        target = "m:" + name + "#" + slot;
                    else if (_functions.ContainsKey(name))
                        target = "f:" + name + "#" + slot;
                    else
                        continue;
                    if (!_edges.TryGetValue(source, out var next))
                        _edges[source] = next = new HashSet<string>(StringComparer.Ordinal);
                    next.Add(target);
                }
            }
            return true;
        }

        // the node an argument hands its sampler from, null when it hands none
        private string? Source(List<string> t, int from, int to, string owner, string[]? macroParams, out bool unsure)
        {
            unsure = false;
            string? arg = Single(t, from, to);
            if (arg == null)
                return null;
            if (macroParams != null && Array.IndexOf(macroParams, arg) is var param and >= 0)
                return "m:" + owner + "#" + param;
            arg = Resolve(arg);
            if (arg == null)
            {
                unsure = true;
                return null;
            }
            if (macroParams == null && _functions[owner].TryGetValue(arg, out int own))
                return "f:" + owner + "#" + own;
            if (_samplers.Contains(arg))
                return "u:" + arg;
            // a free name in a macro is whatever the caller has in scope there, a functions sampler argument maybe
            unsure = macroParams != null && _argumentNames.Contains(arg);
            return null;
        }

        // the name a word stands for once object-like macros are expanded, empty when it expands to no single name,
        // null when a function-like macro in there could still make one
        private string? Resolve(string word)
        {
            for (int hop = 0; hop < 8; hop++)
            {
                if (!_values.TryGetValue(word, out var body))
                    return word;
                var tokens = Tokens(body);
                if (tokens == null)
                    return null;
                string? next = Single(tokens, 0, tokens.Count);
                if (next == null)
                {
                    foreach (var token in tokens)
                    {
                        if (_macros.ContainsKey(token))
                            return null;
                    }
                    return string.Empty;
                }
                word = next;
            }
            return null;
        }

        // uniforms reaching one function argument, only groups of two or more
        public List<string[]> Groups()
        {
            var parent = new Dictionary<string, string>(StringComparer.Ordinal);
            string Find(string name)
            {
                while (parent.TryGetValue(name, out var up) && up != name)
                    name = up;
                return name;
            }
            var first = new Dictionary<string, string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>();
            foreach (var name in _samplers)
            {
                parent.TryAdd(name, name);
                seen.Clear();
                queue.Enqueue("u:" + name);
                while (queue.Count > 0)
                {
                    if (!_edges.TryGetValue(queue.Dequeue(), out var next))
                        continue;
                    foreach (var to in next)
                    {
                        if (!seen.Add(to))
                            continue;
                        queue.Enqueue(to);
                        if (!to.StartsWith("f:", StringComparison.Ordinal))
                            continue;
                        if (first.TryGetValue(to, out var other))
                            parent[Find(name)] = Find(other);
                        else
                            first[to] = name;
                    }
                }
            }
            var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var name in _samplers)
            {
                string root = Find(name);
                if (!groups.TryGetValue(root, out var members))
                    groups[root] = members = new List<string>();
                members.Add(name);
            }
            var shared = new List<string[]>();
            foreach (var members in groups.Values)
            {
                if (members.Count > 1)
                    shared.Add(members.ToArray());
            }
            return shared;
        }

        // CONDITIONS, three ways: true, false, or null when the reader cant tell

        private bool? Condition(string text)
        {
            var t = Tokens(text);
            if (t == null || t.Count == 0)
                return null;
            int at = 0;
            var value = OrValue(t, ref at);
            return value == null || at != t.Count ? null : value != 0;
        }

        private long? OrValue(List<string> t, ref int at)
        {
            var left = AndValue(t, ref at);
            while (at < t.Count && t[at] == "||")
            {
                at++;
                var right = AndValue(t, ref at);
                left = left is { } l && l != 0 || right is { } r && r != 0 ? 1 : left == null || right == null ? null : 0;
            }
            return left;
        }

        private long? AndValue(List<string> t, ref int at)
        {
            var left = CompareValue(t, ref at);
            while (at < t.Count && t[at] == "&&")
            {
                at++;
                var right = CompareValue(t, ref at);
                left = left == 0 || right == 0 ? 0 : left == null || right == null ? null : 1;
            }
            return left;
        }

        private long? CompareValue(List<string> t, ref int at)
        {
            var left = UnaryValue(t, ref at);
            while (at < t.Count && t[at] is "==" or "!=" or "<" or ">" or "<=" or ">=")
            {
                string op = t[at++];
                var right = UnaryValue(t, ref at);
                if (left is not { } l || right is not { } r)
                {
                    left = null;
                    continue;
                }
                bool result = op switch
                {
                    "==" => l == r,
                    "!=" => l != r,
                    "<" => l < r,
                    ">" => l > r,
                    "<=" => l <= r,
                    _ => l >= r,
                };
                left = result ? 1 : 0;
            }
            return left;
        }

        private long? UnaryValue(List<string> t, ref int at)
        {
            if (at >= t.Count)
                return null;
            string token = t[at++];
            if (token == "!")
            {
                var inner = UnaryValue(t, ref at);
                return inner == null ? null : inner == 0 ? 1 : 0;
            }
            if (token == "(")
            {
                var inner = OrValue(t, ref at);
                if (at >= t.Count || t[at] != ")")
                    return null;
                at++;
                return inner;
            }
            if (token == "defined")
            {
                bool bracketed = at < t.Count && t[at] == "(";
                if (bracketed)
                    at++;
                if (at >= t.Count || !IsWord(t[at]))
                    return null;
                var known = Defined(t[at++]);
                if (bracketed)
                {
                    if (at >= t.Count || t[at] != ")")
                        return null;
                    at++;
                }
                return known == null ? null : known.Value ? 1 : 0;
            }
            if (token == "true")
                return 1;
            if (token == "false")
                return 0;
            if (char.IsAsciiDigit(token[0]))
                return long.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : null;
            if (Defined(token) == true && _values.TryGetValue(token, out var value)
                && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long named))
                return named;
            return null;
        }
    }

    private static bool? Not(bool? a) => a == null ? null : !a.Value;

    private static bool? And(bool? a, bool? b) => a == false || b == false ? false : a == null || b == null ? null : true;

    private static bool? Or(bool? a, bool? b) => a == true || b == true ? true : a == null || b == null ? null : false;

    // words, numbers, quoted strings and marks, null for a quote left open
    private static List<string>? Tokens(string text)
    {
        var tokens = new List<string>();
        int at = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (char.IsWhiteSpace(c))
            {
                at++;
                continue;
            }
            int start = at;
            if (Word(c, false) || (c == '.' && at + 1 < text.Length && char.IsAsciiDigit(text[at + 1])))
            {
                while (at < text.Length && (Word(text[at], false) || text[at] == '.'))
                    at++;
            }
            else if (c == '"')
            {
                int end = text.IndexOf('"', at + 1);
                if (end < 0)
                    return null;
                at = end + 1;
            }
            else
            {
                char next = at + 1 < text.Length ? text[at + 1] : '\0';
                at += (c, next) is ('#', '#') or ('&', '&') or ('|', '|') or ('=', '=') or ('!', '=') or ('<', '=') or ('>', '=') ? 2 : 1;
            }
            tokens.Add(text.Substring(start, at - start));
        }
        return tokens;
    }

    // index of the bracket closing the one at open
    private static int Close(List<string> t, int open)
    {
        string opener = t[open];
        string closer = opener switch { "(" => ")", "[" => "]", _ => "}" };
        int depth = 0;
        for (int i = open; i < t.Count; i++)
        {
            if (t[i] == opener)
                depth++;
            else if (t[i] == closer && --depth == 0)
                return i;
        }
        return -1;
    }

    // comma separated ranges between from and to, commas inside brackets skipped
    private static List<(int Start, int End)> Split(List<string> t, int from, int to)
    {
        var parts = new List<(int, int)>();
        if (from >= to)
            return parts;
        int depth = 0;
        int start = from;
        for (int i = from; i < to; i++)
        {
            string token = t[i];
            if (token is "(" or "[" or "{")
                depth++;
            else if (token is ")" or "]" or "}")
                depth--;
            else if (token == "," && depth == 0)
            {
                parts.Add((start, i));
                start = i + 1;
            }
        }
        parts.Add((start, to));
        return parts;
    }

    // the one word an argument is, brackets round it ignored, null for anything else
    private static string? Single(List<string> t, int from, int to)
    {
        while (to - from >= 3 && t[from] == "(" && Close(t, from) == to - 1)
        {
            from++;
            to--;
        }
        return to - from == 1 && IsWord(t[from]) ? t[from] : null;
    }

    private static bool IsWord(string token) => token.Length > 0 && Word(token[0], true);

    private static bool Word(char c, bool first) => c == '_' || char.IsAsciiLetter(c) || (!first && char.IsAsciiDigit(c));
}
