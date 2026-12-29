// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Godot.Hooks;

// Preprocess conditionals and includes to find sampled uniforms. Include each file once; conditionals must close in the file that opened them. - xlinka
// Unsupported or uncertain syntax, unreadable includes and macros that may create or rename uniforms return null so callers count every uniform. - xlinka
internal static class ShaderDeclarations
{
    private const int MaxDepth = 25;
    private const int MaxFiles = 512;

    // the compiler defines these itself, with a value that depends on the renderer
    private static readonly string[] CompilerMacros = { "CURRENT_RENDERER", "RENDERER_COMPATIBILITY", "RENDERER_MOBILE", "RENDERER_FORWARD_PLUS" };

    private static readonly HashSet<string> Precisions = new(StringComparer.Ordinal) { "lowp", "mediump", "highp" };

    // an includes lines once its comments are out, by path. null = it doesnt read
    private static readonly Dictionary<string, string[]?> Files = new(StringComparer.Ordinal);
    private static readonly object FilesLock = new();

    // every uniform name the source declares once preprocessed, or null when that cant be known for sure. read gives
    // an includes text by its path, null when theres no such file
    public static HashSet<string>? Uniforms(string source, Func<string, string?> read)
    {
        if (source == null || read == null)
            return null;
        var lines = Lines(source);
        if (lines == null)
            return null;
        var run = new Run(read);
        foreach (var name in CompilerMacros)
            run.Defines[name] = null;
        return run.File(lines, null, 0) && run.Pending == null ? run.Declared : null;
    }

    // after an include changed on disk
    public static void Forget()
    {
        lock (FilesLock)
            Files.Clear();
    }

    private static string[]? Include(string path, Func<string, string?> read)
    {
        lock (FilesLock)
        {
            if (Files.TryGetValue(path, out var known))
                return known;
        }
        string? text = read(path);
        var lines = text == null ? null : Lines(text);
        lock (FilesLock)
        {
            if (Files.Count >= MaxFiles)
                Files.Clear();
            Files[path] = lines;
        }
        return lines;
    }

    // comments out the way the compiler takes them out, a quote opens and closes a string and comment marks inside
    // one stay, newlines kept, a backslash at a lines end joins the next. null for a block comment left open or closed twice
    internal static string[]? Lines(string code)
    {
        var text = new StringBuilder(code.Length);
        int open = 0;
        bool quoted = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            char next = i + 1 < code.Length ? code[i + 1] : '\0';
            if (c == '"')
            {
                quoted = !quoted;
                text.Append(c);
            }
            else if (c == '/' && !quoted && next == '/')
            {
                while (i < code.Length && code[i] != '\n')
                    i++;
                if (i < code.Length)
                    text.Append('\n');
            }
            else if (c == '/' && !quoted && next == '*')
            {
                i += 2;
                bool closed = false;
                while (i < code.Length)
                {
                    if (code[i] == '\n')
                        text.Append('\n');
                    else if (code[i] == '*' && i + 1 < code.Length && code[i + 1] == '/')
                    {
                        i++;
                        closed = true;
                        break;
                    }
                    i++;
                }
                if (!closed)
                    open++;
            }
            else if (c == '*' && !quoted && next == '/')
            {
                open--;
                i++;
            }
            else
            {
                text.Append(c);
            }
        }
        if (open != 0)
            return null;

        var raw = text.ToString().Split('\n');
        var lines = new List<string>(raw.Length);
        var joined = new StringBuilder();
        foreach (var part in raw)
        {
            // only a backslash right before the newline joins, as the compiler has it
            if (part.EndsWith('\\'))
            {
                joined.Append(part, 0, part.Length - 1);
                continue;
            }
            string line = part.EndsWith('\r') ? part.Substring(0, part.Length - 1) : part;
            if (joined.Length > 0)
            {
                joined.Append(line);
                line = joined.ToString();
                joined.Clear();
            }
            lines.Add(line);
        }
        if (joined.Length > 0)
            lines.Add(joined.ToString());
        return lines.ToArray();
    }

    private struct Branch
    {
        public bool Outer;
        public bool Taken;
        public bool Active;
        public bool SawElse;
    }

    private sealed class Run
    {
        public readonly Func<string, string?> Read;
        public readonly HashSet<string> Declared = new(StringComparer.Ordinal);
        // name to body, null for the compiler's own
        public readonly Dictionary<string, string?> Defines = new(StringComparer.Ordinal);
        public readonly HashSet<string> Included = new(StringComparer.Ordinal);
        // the words of a declaration still waiting for its name, across a line break
        public List<string>? Pending;

        public Run(Func<string, string?> read) => Read = read;

        public bool File(string[] lines, string? path, int depth)
        {
            var branches = new List<Branch>();
            foreach (var line in lines)
            {
                bool active = branches.Count == 0 || branches[^1].Active;
                int at = Skip(line, 0);
                if (at < line.Length && line[at] == '#')
                {
                    if (Pending != null)
                        return false;
                    if (!Directive(line, at + 1, path, depth, branches, active))
                        return false;
                    continue;
                }
                if (active && !Code(line))
                    return false;
            }
            return branches.Count == 0;
        }

        private bool Directive(string line, int at, string? path, int depth, List<Branch> branches, bool active)
        {
            at = Skip(line, at);
            int start = at;
            while (at < line.Length && Word(line[at], start == at))
                at++;
            string name = line.Substring(start, at - start);
            string rest = line.Substring(at).Trim();
            if (name.Length == 0)
                return false;
            switch (name)
            {
                case "if":
                case "ifdef":
                case "ifndef":
                    {
                        bool result = false;
                        if (active)
                        {
                            bool? value = name == "if" ? Condition(rest) : Single(rest) is { } label ? Defines.ContainsKey(label) == (name == "ifdef") : null;
                            if (value == null)
                                return false;
                            result = value.Value;
                        }
                        branches.Add(new Branch { Outer = active, Taken = result, Active = result });
                        return true;
                    }
                case "elif":
                    {
                        if (branches.Count == 0 || branches[^1].SawElse)
                            return false;
                        var top = branches[^1];
                        bool result = false;
                        if (top.Outer)
                        {
                            bool? value = Condition(rest);
                            if (value == null)
                                return false;
                            result = !top.Taken && value.Value;
                        }
                        top.Active = result;
                        top.Taken |= result;
                        branches[^1] = top;
                        return true;
                    }
                case "else":
                    {
                        if (branches.Count == 0 || branches[^1].SawElse || (branches[^1].Outer && rest.Length != 0))
                            return false;
                        var top = branches[^1];
                        top.Active = top.Outer && !top.Taken;
                        top.Taken = true;
                        top.SawElse = true;
                        branches[^1] = top;
                        return true;
                    }
                case "endif":
                    if (branches.Count == 0 || (branches[^1].Outer && rest.Length != 0))
                        return false;
                    branches.RemoveAt(branches.Count - 1);
                    return true;
            }
            if (!active)
                return true;
            switch (name)
            {
                case "define":
                    return Define(rest);
                case "undef":
                    {
                        if (Single(rest) is not { } label)
                            return false;
                        if (Defines.TryGetValue(label, out var body) && body == null)
                            return false;
                        Defines.Remove(label);
                        return true;
                    }
                case "include":
                    return Follow(rest, path, depth);
                default:
                    // error fails the compile, pragma can switch the preprocessor off, anything else is refused
                    return false;
            }
        }

        private bool Define(string rest)
        {
            int at = 0;
            while (at < rest.Length && Word(rest[at], at == 0))
                at++;
            if (at == 0)
                return false;
            string label = rest.Substring(0, at);
            string body = rest.Substring(at);
            // the compiler refuses a second definition, and a body that holds a declaration could make one anywhere
            if (Defines.ContainsKey(label) || label == "uniform" || HasWord(body, "uniform"))
                return false;
            Defines[label] = body.Trim();
            return true;
        }

        private bool Follow(string rest, string? path, int depth)
        {
            if (rest.Length < 2 || rest[0] != '"' || rest.IndexOf('"', 1) != rest.Length - 1)
                return false;
            string target = rest.Substring(1, rest.Length - 2).Trim();
            if (target.Length == 0)
                return false;
            if (!target.StartsWith("res://", StringComparison.Ordinal))
            {
                if (target.Contains("://", StringComparison.Ordinal) || path == null)
                    return false;
                int slash = path.LastIndexOf('/');
                target = (slash >= 0 ? path.Substring(0, slash + 1) : string.Empty) + target;
            }
            if (Simplify(target) is not { } folded)
                return false;
            // the compiler skips a file it already took in
            if (!Included.Add(folded))
                return true;
            if (depth + 1 > MaxDepth)
                return false;
            var lines = Include(folded, Read);
            return lines != null && File(lines, folded, depth + 1);
        }

        // one line of code, the name of every uniform it declares. a mark the compiler only takes at a lines start
        // fails the compile there
        private bool Code(string line)
        {
            if (Pending == null && line.IndexOf("uniform", StringComparison.Ordinal) < 0)
                return line.IndexOf('#') < 0;
            int at = 0;
            while (at < line.Length)
            {
                char c = line[at];
                if (c == '"')
                {
                    if (Pending != null)
                        return false;
                    int end = line.IndexOf('"', at + 1);
                    at = end < 0 ? line.Length : end + 1;
                    continue;
                }
                if (Word(c, true))
                {
                    int start = at;
                    while (at < line.Length && Word(line[at], false))
                        at++;
                    string word = line.Substring(start, at - start);
                    if (Pending != null)
                    {
                        if (Pending.Count == 0 && Precisions.Contains(word))
                            continue;
                        // a macro standing where the type or the name goes could make the name anything
                        if (Defines.ContainsKey(word))
                            return false;
                        Pending.Add(word);
                        if (Pending.Count == 2)
                        {
                            Declared.Add(word);
                            Pending = null;
                        }
                    }
                    else if (word == "uniform")
                    {
                        Pending = new List<string>(2);
                    }
                    continue;
                }
                if (char.IsAsciiDigit(c))
                {
                    if (Pending != null)
                        return false;
                    while (at < line.Length && Word(line[at], false))
                        at++;
                    continue;
                }
                if (c == '#' || (!char.IsWhiteSpace(c) && Pending != null))
                    return false;
                at++;
            }
            return true;
        }

        // CONDITIONS = defined, not, and, or, brackets, whole numbers and the comparisons between them. a name the
        // compiler would have to expand is refused

        private bool? Condition(string text)
        {
            var tokens = Tokens(text);
            if (tokens == null || tokens.Count == 0)
                return null;
            int at = 0;
            var value = Or(tokens, ref at);
            if (value == null || at != tokens.Count)
                return null;
            return value != 0;
        }

        private long? Or(List<string> t, ref int at)
        {
            var left = And(t, ref at);
            while (left != null && at < t.Count && t[at] == "||")
            {
                at++;
                var right = And(t, ref at);
                left = right == null ? null : (left != 0 || right != 0) ? 1 : 0;
            }
            return left;
        }

        private long? And(List<string> t, ref int at)
        {
            var left = Compare(t, ref at);
            while (left != null && at < t.Count && t[at] == "&&")
            {
                at++;
                var right = Compare(t, ref at);
                left = right == null ? null : (left != 0 && right != 0) ? 1 : 0;
            }
            return left;
        }

        private long? Compare(List<string> t, ref int at)
        {
            var left = Unary(t, ref at);
            while (left != null && at < t.Count && t[at] is "==" or "!=" or "<" or ">" or "<=" or ">=")
            {
                string op = t[at++];
                var right = Unary(t, ref at);
                if (right == null)
                    return null;
                bool result = op switch
                {
                    "==" => left == right,
                    "!=" => left != right,
                    "<" => left < right,
                    ">" => left > right,
                    "<=" => left <= right,
                    _ => left >= right,
                };
                left = result ? 1 : 0;
            }
            return left;
        }

        private long? Unary(List<string> t, ref int at)
        {
            if (at >= t.Count)
                return null;
            string token = t[at];
            if (token == "!")
            {
                at++;
                var inner = Unary(t, ref at);
                return inner == null ? null : inner == 0 ? 1 : 0;
            }
            if (token == "(")
            {
                at++;
                var inner = Or(t, ref at);
                if (inner == null || at >= t.Count || t[at] != ")")
                    return null;
                at++;
                return inner;
            }
            if (token == "defined")
            {
                at++;
                bool bracketed = at < t.Count && t[at] == "(";
                if (bracketed)
                    at++;
                if (at >= t.Count || !Word(t[at][0], true))
                    return null;
                bool known = Defines.ContainsKey(t[at++]);
                if (bracketed)
                {
                    if (at >= t.Count || t[at] != ")")
                        return null;
                    at++;
                }
                return known ? 1 : 0;
            }
            at++;
            if (char.IsAsciiDigit(token[0]))
                return long.TryParse(token, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long number) ? number : null;
            if (token == "true")
                return 1;
            if (token == "false")
                return 0;
            return null;
        }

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
                if (Word(c, false))
                {
                    int start = at;
                    while (at < text.Length && Word(text[at], false))
                        at++;
                    tokens.Add(text.Substring(start, at - start));
                    continue;
                }
                char next = at + 1 < text.Length ? text[at + 1] : '\0';
                string? pair = (c, next) switch
                {
                    ('&', '&') => "&&",
                    ('|', '|') => "||",
                    ('=', '=') => "==",
                    ('!', '=') => "!=",
                    ('<', '=') => "<=",
                    ('>', '=') => ">=",
                    _ => null,
                };
                if (pair != null)
                {
                    tokens.Add(pair);
                    at += 2;
                    continue;
                }
                if (c is '!' or '(' or ')' or '<' or '>')
                {
                    tokens.Add(c.ToString());
                    at++;
                    continue;
                }
                return null;
            }
            return tokens;
        }

        private static string? Single(string rest)
        {
            if (rest.Length == 0 || !Word(rest[0], true))
                return null;
            for (int i = 1; i < rest.Length; i++)
            {
                if (!Word(rest[i], false))
                    return null;
            }
            return rest;
        }
    }

    private static bool Word(char c, bool first) => c == '_' || char.IsAsciiLetter(c) || (!first && char.IsAsciiDigit(c));

    private static int Skip(string line, int at)
    {
        while (at < line.Length && (line[at] == ' ' || line[at] == '\t'))
            at++;
        return at;
    }

    private static bool HasWord(string text, string word)
    {
        int at = 0;
        while ((at = text.IndexOf(word, at, StringComparison.Ordinal)) >= 0)
        {
            bool before = at == 0 || !Word(text[at - 1], false);
            bool after = at + word.Length >= text.Length || !Word(text[at + word.Length], false);
            if (before && after)
                return true;
            at += word.Length;
        }
        return false;
    }

    // res://a/./b/../c the way the compiler folds it, null for a path that climbs out of the root
    private static string? Simplify(string path)
    {
        const string root = "res://";
        if (!path.StartsWith(root, StringComparison.Ordinal))
            return null;
        var parts = new List<string>();
        foreach (var part in path.Substring(root.Length).Split('/'))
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
        return root + string.Join("/", parts);
    }
}
