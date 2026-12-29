// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Poiyomi;

// remove unreachable functions and unused uniforms after resolving includes and conditionals
// unrecognized input gets null, dont fucking guess; caller keeps the full generated shader - xlinka
public static class PoiyomiSourceTrim
{
    private const string IncludePrefix = "res://Shaders/Poiyomi/";

    private static readonly Regex Token = new(
        @"[A-Za-z_]\w*|\d+\.\d*(?:[eE][+-]?\d+)?[fF]?|\.\d+(?:[eE][+-]?\d+)?[fF]?|\d+(?:[eE][+-]?\d+)?[uUfF]?|##|#|&&|\|\||<<=|>>=|[-+*/%&|^<>=!]=|<<|>>|\+\+|--|\S",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private sealed class Macro
    {
        public List<string>? Params;
        public List<string> Body = new();
    }

    private sealed class Pass
    {
        public readonly Func<string, string?> Read;
        public readonly Dictionary<string, Macro> Macros = new(StringComparer.Ordinal);
        public readonly List<string> Flat = new();
        public readonly StringBuilder Code = new();
        public int Depth;

        public Pass(Func<string, string?> read) => Read = read;
    }

    public static bool IsToonSource(string source) => source.Contains("#include \"" + IncludePrefix, StringComparison.Ordinal);

    public static string? Trim(string source, Func<string, string?> readInclude)
    {
        if (!IsToonSource(source))
            return null;
        try
        {
            var pass = new Pass(readInclude);
            if (!Run(pass, source))
                return null;
            var expanded = Expand(Tokens(pass.Code.ToString()), pass.Macros, new HashSet<string>(StringComparer.Ordinal), 0);
            if (expanded == null || !Reach(expanded, out var reached, out var used, out var uniforms))
                return null;
            return Cut(pass.Flat, reached, used, uniforms);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static string StripComments(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0, n = text.Length;
        while (i < n)
        {
            char c = text[i];
            if (c == '"')
            {
                int j = text.IndexOf('"', i + 1);
                if (j < 0)
                    throw new FormatException("unclosed string");
                sb.Append(text, i, j + 1 - i);
                i = j + 1;
            }
            else if (c == '/' && i + 1 < n && text[i + 1] == '/')
            {
                int j = text.IndexOf('\n', i);
                i = j < 0 ? n : j;
            }
            else if (c == '/' && i + 1 < n && text[i + 1] == '*')
            {
                int j = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                int end = j < 0 ? n : j + 2;
                for (int k = i; k < end; k++)
                    if (text[k] == '\n')
                        sb.Append('\n');
                i = end;
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }
        return sb.ToString();
    }

    private static bool Run(Pass pass, string text)
    {
        if (++pass.Depth > 16)
            return false;
        text = StripComments(text.Replace("\r\n", "\n")).Replace("\\\n", " ");
        var stack = new List<(bool Active, bool Taken)>();
        bool Active()
        {
            foreach (var (a, _) in stack)
                if (!a)
                    return false;
            return true;
        }
        foreach (var line in text.Split('\n'))
        {
            string s = line.Trim();
            bool active = Active();
            if (s.StartsWith('#'))
            {
                var m = Regex.Match(s, @"^#\s*(\w+)\s*(.*)$");
                if (!m.Success)
                    return false;
                string directive = m.Groups[1].Value, rest = m.Groups[2].Value.Trim();
                switch (directive)
                {
                    case "if":
                        {
                            bool v = active && Condition(rest, pass.Macros);
                            stack.Add((v, v));
                            break;
                        }
                    case "elif":
                        {
                            if (stack.Count == 0)
                                return false;
                            var (_, taken) = stack[^1];
                            stack.RemoveAt(stack.Count - 1);
                            bool v = Active() && !taken && Condition(rest, pass.Macros);
                            stack.Add((v, taken || v));
                            break;
                        }
                    case "else":
                        {
                            if (stack.Count == 0)
                                return false;
                            var (_, taken) = stack[^1];
                            stack.RemoveAt(stack.Count - 1);
                            stack.Add((Active() && !taken, true));
                            break;
                        }
                    case "endif":
                        if (stack.Count == 0)
                            return false;
                        stack.RemoveAt(stack.Count - 1);
                        break;
                    default:
                        if (!active)
                            break;
                        if (directive == "define")
                        {
                            var d = Regex.Match(rest, @"^(\w+)(\([^)]*\))?\s*(.*)$");
                            if (!d.Success)
                                return false;
                            var macro = new Macro { Body = Tokens(d.Groups[3].Value) };
                            if (d.Groups[2].Success)
                            {
                                macro.Params = new List<string>();
                                foreach (var p in d.Groups[2].Value[1..^1].Split(','))
                                    if (p.Trim().Length > 0)
                                        macro.Params.Add(p.Trim());
                            }
                            pass.Macros[d.Groups[1].Value] = macro;
                            pass.Flat.Add(s);
                        }
                        else if (directive == "undef")
                        {
                            var name = rest.Split(' ', '\t')[0];
                            pass.Macros.Remove(name);
                            pass.Flat.Add(s);
                        }
                        else if (directive == "include")
                        {
                            string path = rest.Trim().Trim('"');
                            if (!path.StartsWith(IncludePrefix, StringComparison.Ordinal) || pass.Read(path) is not { } included || !Run(pass, included))
                                return false;
                        }
                        else
                        {
                            return false;
                        }
                        break;
                }
            }
            else if (active)
            {
                pass.Code.Append(line).Append('\n');
                if (line.Trim().Length > 0)
                    pass.Flat.Add(line.TrimEnd());
            }
        }
        pass.Depth--;
        return stack.Count == 0;
    }

    // defined() logic only: defined(X), defined X, !, &&, ||, parentheses
    private static bool Condition(string expr, Dictionary<string, Macro> macros)
    {
        var toks = Tokens(expr);
        int at = 0;
        bool Or()
        {
            bool v = And();
            while (at < toks.Count && toks[at] == "||")
            {
                at++;
                v = And() | v;
            }
            return v;
        }
        bool And()
        {
            bool v = Not();
            while (at < toks.Count && toks[at] == "&&")
            {
                at++;
                v = Not() & v;
            }
            return v;
        }
        bool Not()
        {
            if (at >= toks.Count)
                throw new FormatException("condition ends early: " + expr);
            if (toks[at] == "!")
            {
                at++;
                return !Not();
            }
            if (toks[at] == "(")
            {
                at++;
                bool v = Or();
                if (at >= toks.Count || toks[at] != ")")
                    throw new FormatException("condition: " + expr);
                at++;
                return v;
            }
            if (toks[at] == "defined")
            {
                at++;
                bool paren = at < toks.Count && toks[at] == "(";
                if (paren)
                    at++;
                if (at >= toks.Count)
                    throw new FormatException("condition: " + expr);
                bool v = macros.ContainsKey(toks[at++]);
                if (paren)
                {
                    if (at >= toks.Count || toks[at] != ")")
                        throw new FormatException("condition: " + expr);
                    at++;
                }
                return v;
            }
            throw new FormatException("condition not defined() logic: " + expr);
        }
        bool result = Or();
        if (at != toks.Count)
            throw new FormatException("condition: " + expr);
        return result;
    }

    // Matches builds and keeps a Match object for every token, tens of MB on one toon source -xlinka
    private static List<string> Tokens(string text)
    {
        var list = new List<string>();
        foreach (var m in Token.EnumerateMatches(text))
            list.Add(text.Substring(m.Index, m.Length));
        return list;
    }

    private static List<string>? Expand(List<string> toks, Dictionary<string, Macro> macros, HashSet<string> hide, int depth)
    {
        if (depth > 64)
            return null;
        var output = new List<string>(toks.Count);
        int i = 0, n = toks.Count;
        while (i < n)
        {
            string t = toks[i];
            if (macros.TryGetValue(t, out var macro) && !hide.Contains(t))
            {
                if (macro.Params == null)
                {
                    var inner = Expand(macro.Body, macros, With(hide, t), depth + 1);
                    if (inner == null)
                        return null;
                    output.AddRange(inner);
                    i++;
                    continue;
                }
                if (i + 1 < n && toks[i + 1] == "(")
                {
                    var args = new List<List<string>>();
                    var current = new List<string>();
                    int level = 0, j = i + 2;
                    while (j < n)
                    {
                        string x = toks[j];
                        if (x == "(")
                            level++;
                        else if (x == ")")
                        {
                            if (level == 0)
                                break;
                            level--;
                        }
                        else if (x == "," && level == 0)
                        {
                            args.Add(current);
                            current = new List<string>();
                            j++;
                            continue;
                        }
                        current.Add(x);
                        j++;
                    }
                    if (j >= n)
                        return null;
                    args.Add(current);
                    if (macro.Params.Count == 0 && args.Count == 1 && args[0].Count == 0)
                        args.Clear();
                    if (args.Count != macro.Params.Count)
                        return null;
                    var body = macro.Body;
                    var sub = new List<string>();
                    int k = 0;
                    while (k < body.Count)
                    {
                        string b = body[k];
                        if (k + 1 < body.Count && body[k + 1] == "##")
                        {
                            if (k + 2 >= body.Count)
                                return null;
                            int li = macro.Params.IndexOf(b), ri = macro.Params.IndexOf(body[k + 2]);
                            string left = li >= 0 ? string.Concat(args[li]) : b;
                            string right = ri >= 0 ? string.Concat(args[ri]) : body[k + 2];
                            sub.Add(left + right);
                            k += 3;
                            continue;
                        }
                        int pi = macro.Params.IndexOf(b);
                        if (pi >= 0)
                        {
                            var arg = Expand(args[pi], macros, hide, depth + 1);
                            if (arg == null)
                                return null;
                            sub.AddRange(arg);
                        }
                        else
                        {
                            sub.Add(b);
                        }
                        k++;
                    }
                    var expanded = Expand(sub, macros, With(hide, t), depth + 1);
                    if (expanded == null)
                        return null;
                    output.AddRange(expanded);
                    i = j + 1;
                    continue;
                }
            }
            output.Add(t);
            i++;
        }
        return output;
    }

    private static HashSet<string> With(HashSet<string> hide, string name)
    {
        var next = new HashSet<string>(hide, StringComparer.Ordinal) { name };
        return next;
    }

    private enum Kind { Function, Declaration }

    private readonly record struct Item(Kind Kind, string? Name, int Start, int End);

    private static List<Item> TopLevel(List<string> toks)
    {
        var items = new List<Item>();
        int i = 0, n = toks.Count;
        while (i < n)
        {
            int j = i, level = 0;
            while (j < n)
            {
                string t = toks[j];
                if (t == "{")
                    level++;
                else if (t == "}")
                {
                    level--;
                    if (level == 0)
                    {
                        if (j + 1 < n && toks[j + 1] == ";")
                            j++;
                        break;
                    }
                }
                else if (t == ";" && level == 0)
                    break;
                j++;
            }
            int end = System.Math.Min(j + 1, n);
            bool braces = false;
            for (int k = i; k < end; k++)
                if (toks[k] == "{")
                {
                    braces = true;
                    break;
                }
            string first = toks[i];
            if (braces && first != "struct" && first != "uniform" && first != "const")
            {
                int p = toks.IndexOf("(", i, end - i);
                if (p <= i)
                    throw new FormatException("function without a name");
                items.Add(new Item(Kind.Function, toks[p - 1], i, end));
            }
            else
            {
                items.Add(new Item(Kind.Declaration, null, i, end));
            }
            i = end;
        }
        return items;
    }

    private static string? UniformName(List<string> toks, Item item)
    {
        if (toks[item.Start] != "uniform")
            return null;
        int k = item.Start + 1;
        while (k < item.End && toks[k] is "lowp" or "mediump" or "highp")
            k++;
        return k + 1 < item.End ? toks[k + 1] : null;
    }

    private static bool Reach(List<string> exp, out HashSet<string> reached, out HashSet<string> used, out HashSet<string> uniforms)
    {
        var funcs = new Dictionary<string, List<(int, int)>>(StringComparer.Ordinal);
        var globals = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        uniforms = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in TopLevel(exp))
        {
            if (item.Kind == Kind.Function)
            {
                if (!funcs.TryGetValue(item.Name!, out var spans))
                    funcs[item.Name!] = spans = new List<(int, int)>();
                spans.Add((item.Start, item.End));
                continue;
            }
            string first = exp[item.Start];
            if (UniformName(exp, item) is { } uniform)
            {
                uniforms.Add(uniform);
            }
            else if (first == "struct")
            {
                if (item.Start + 1 < item.End)
                    globals[exp[item.Start + 1]] = (item.Start, item.End);
            }
            else if (first is "const" or "varying" or "flat" or "smooth")
            {
                int k = item.Start;
                while (k < item.End && exp[k] is not ("=" or ";" or "["))
                    k++;
                if (k > item.Start)
                    globals[exp[k - 1]] = (item.Start, item.End);
            }
        }
        reached = new HashSet<string>(StringComparer.Ordinal);
        used = new HashSet<string>(StringComparer.Ordinal);
        var seenGlobals = new HashSet<string>(StringComparer.Ordinal);
        var todo = new Stack<string>();
        foreach (var entry in new[] { "vertex", "fragment", "light" })
            if (funcs.ContainsKey(entry))
                todo.Push(entry);
        if (todo.Count == 0)
            return false;
        while (todo.Count > 0)
        {
            string f = todo.Pop();
            IEnumerable<(int, int)> spans;
            if (funcs.TryGetValue(f, out var fs))
            {
                if (!reached.Add(f))
                    continue;
                spans = fs;
            }
            else if (globals.TryGetValue(f, out var g))
                spans = new[] { g };
            else
                continue;
            foreach (var (a, b) in spans)
            {
                for (int k = a; k < b; k++)
                {
                    string t = exp[k];
                    if (funcs.ContainsKey(t))
                    {
                        if (!reached.Contains(t))
                            todo.Push(t);
                    }
                    else if (uniforms.Contains(t))
                        used.Add(t);
                    else if (globals.ContainsKey(t) && seenGlobals.Add(t))
                        todo.Push(t);
                }
            }
        }
        return true;
    }

    // drops whole lines only, an item sharing a line with another one stays
    private static string Cut(List<string> flat, HashSet<string> reached, HashSet<string> used, HashSet<string> uniforms)
    {
        var toks = new List<string>();
        var lineOf = new List<int>();
        var firstOf = new Dictionary<int, int>();
        var lastOf = new Dictionary<int, int>();
        for (int li = 0; li < flat.Count; li++)
        {
            if (flat[li].TrimStart().StartsWith('#'))
                continue;
            var lt = Tokens(flat[li]);
            if (lt.Count == 0)
                continue;
            firstOf[li] = toks.Count;
            toks.AddRange(lt);
            for (int k = 0; k < lt.Count; k++)
                lineOf.Add(li);
            lastOf[li] = toks.Count - 1;
        }
        var drop = new HashSet<int>();
        foreach (var item in TopLevel(toks))
        {
            bool cut;
            if (item.Kind == Kind.Function)
                cut = !reached.Contains(item.Name!);
            else
                cut = UniformName(toks, item) is { } name && uniforms.Contains(name) && !used.Contains(name);
            if (!cut)
                continue;
            int l0 = lineOf[item.Start], l1 = lineOf[item.End - 1];
            if (firstOf[l0] != item.Start || lastOf[l1] != item.End - 1)
                continue;
            for (int l = l0; l <= l1; l++)
                drop.Add(l);
        }
        var sb = new StringBuilder();
        for (int li = 0; li < flat.Count; li++)
            if (!drop.Contains(li))
                sb.Append(flat[li]).Append('\n');
        return sb.ToString();
    }
}
