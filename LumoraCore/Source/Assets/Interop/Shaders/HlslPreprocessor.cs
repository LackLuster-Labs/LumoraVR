// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Lumora.Core.Assets.Interop.Shaders;

// a C preprocessor run at import, every keyword and #if resolved here since the sandbox bans # in the output -xlinka
internal sealed class HlslPreprocessor
{
    private sealed class Macro
    {
        public string Name = "";
        public List<string>? Params;
        public bool Variadic;
        public List<HlslToken> Body = new();
    }

    private sealed class Condition
    {
        public bool ParentActive;
        public bool Active;
        public bool Taken;
    }

    public sealed class Pragma
    {
        public string Text = "";
    }

    private const int MaxIncludeDepth = 24;
    private const int MaxOutputTokens = 2_000_000;

    private readonly Dictionary<string, Macro> _macros = new(StringComparer.Ordinal);
    private readonly Func<string, string?, (string Path, string Text)?> _resolve;
    private readonly HashSet<string> _once = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HlslToken> _output = new();
    private int _depth;

    public readonly List<Pragma> Pragmas = new();
    public readonly List<string> Errors = new();

    public HlslPreprocessor(Func<string, string?, (string Path, string Text)?> resolve)
    {
        _resolve = resolve;
    }

    public void Define(string name, string value = "1")
    {
        _macros[name] = new Macro { Name = name, Body = HlslLexer.Tokenize(value, 0) };
    }

    public List<HlslToken> Run(string text, string? path)
    {
        ProcessFile(text, path);
        return _output;
    }

    private void ProcessFile(string text, string? path)
    {
        var lines = HlslLexer.Clean(text).Split('\n');
        var conditions = new Stack<Condition>();
        var pending = new List<HlslToken>();
        bool Active() => conditions.Count == 0 || conditions.Peek().Active;

        for (int n = 0; n < lines.Length; n++)
        {
            var line = lines[n];
            int hash = FirstNonSpace(line);
            if (hash < 0 || line[hash] != '#')
            {
                if (Active())
                    pending.AddRange(HlslLexer.Tokenize(line, n + 1));
                continue;
            }

            Flush(pending);
            var tokens = HlslLexer.Tokenize(line[(hash + 1)..], n + 1);
            if (tokens.Count == 0)
                continue;
            string directive = tokens[0].Text;
            var rest = tokens.Skip(1).ToList();
            switch (directive)
            {
                case "if":
                    {
                        bool parent = Active();
                        bool value = parent && Evaluate(rest);
                        conditions.Push(new Condition { ParentActive = parent, Active = value, Taken = value });
                        continue;
                    }
                case "ifdef":
                case "ifndef":
                    {
                        bool parent = Active();
                        bool defined = rest.Count > 0 && _macros.ContainsKey(rest[0].Text);
                        bool value = parent && (directive == "ifdef" ? defined : !defined);
                        conditions.Push(new Condition { ParentActive = parent, Active = value, Taken = value });
                        continue;
                    }
                case "elif":
                    {
                        if (conditions.Count == 0)
                            continue;
                        var c = conditions.Peek();
                        if (c.Taken || !c.ParentActive)
                            c.Active = false;
                        else
                        {
                            c.Active = Evaluate(rest);
                            c.Taken = c.Active;
                        }
                        continue;
                    }
                case "else":
                    {
                        if (conditions.Count == 0)
                            continue;
                        var c = conditions.Peek();
                        c.Active = c.ParentActive && !c.Taken;
                        c.Taken = true;
                        continue;
                    }
                case "endif":
                    if (conditions.Count > 0)
                        conditions.Pop();
                    continue;
            }
            if (!Active())
                continue;
            switch (directive)
            {
                case "define":
                    DefineFrom(line[(hash + 1)..], rest);
                    break;
                case "undef":
                    if (rest.Count > 0)
                        _macros.Remove(rest[0].Text);
                    break;
                case "include":
                    Include(rest, path);
                    break;
                case "pragma":
                    if (rest.Count > 0 && rest[0].Text == "once" && path != null)
                        _once.Add(path);
                    else
                        Pragmas.Add(new Pragma { Text = string.Join(" ", rest.Select(t => t.Text)) });
                    break;
                case "error":
                    Errors.Add("#error " + string.Join(" ", rest.Select(t => t.Text)));
                    break;
            }
        }
        Flush(pending);
    }

    private static int FirstNonSpace(string line)
    {
        for (int i = 0; i < line.Length; i++)
            if (!char.IsWhiteSpace(line[i]))
                return i;
        return -1;
    }

    private void Flush(List<HlslToken> pending)
    {
        if (pending.Count == 0)
            return;
        var expanded = Expand(pending);
        if (_output.Count + expanded.Count > MaxOutputTokens)
            throw new ShaderConversionException("the program grows past any real shader once its macros expand");
        _output.AddRange(expanded);
        pending.Clear();
    }

    private void Include(List<HlslToken> rest, string? from)
    {
        if (rest.Count == 0)
            return;
        string name;
        if (rest[0].Kind == HlslTokenKind.String)
            name = rest[0].Text.Trim('"');
        else if (rest[0].Is("<"))
            name = string.Concat(rest.Skip(1).TakeWhile(t => !t.Is(">")).Select(t => t.Text));
        else
        {
            var expanded = Expand(rest);
            if (expanded.Count == 0 || expanded[0].Kind != HlslTokenKind.String)
                return;
            name = expanded[0].Text.Trim('"');
        }
        var found = _resolve(name, from);
        if (found == null)
        {
            Errors.Add("include not found: " + name);
            return;
        }
        if (_once.Contains(found.Value.Path))
            return;
        if (_depth >= MaxIncludeDepth)
        {
            Errors.Add("includes nest too deep at " + name);
            return;
        }
        _depth++;
        try
        {
            ProcessFile(found.Value.Text, found.Value.Path);
        }
        finally
        {
            _depth--;
        }
    }

    private void DefineFrom(string raw, List<HlslToken> rest)
    {
        if (rest.Count == 0 || rest[0].Kind != HlslTokenKind.Identifier)
            return;
        var macro = new Macro { Name = rest[0].Text };
        int bodyStart = 1;
        // function-like only when the paren touches the name
        if (rest.Count > 1 && rest[1].Is("(") && !rest[1].SpaceBefore)
        {
            macro.Params = new List<string>();
            int i = 2;
            for (; i < rest.Count && !rest[i].Is(")"); i++)
            {
                if (rest[i].Is(","))
                    continue;
                if (rest[i].Is("..."))
                {
                    macro.Variadic = true;
                    continue;
                }
                macro.Params.Add(rest[i].Text);
            }
            bodyStart = i + 1;
        }
        macro.Body = rest.Skip(bodyStart).ToList();
        _macros[macro.Name] = macro;
    }

    // a rescan splices the result back into the stream so a macro naming a function-like macro still takes the
    // arguments that follow it
    private List<HlslToken> Expand(List<HlslToken> input)
    {
        var work = new List<HlslToken>(input);
        var output = new List<HlslToken>(input.Count);
        int i = 0;
        int guard = 0;
        while (i < work.Count)
        {
            var t = work[i];
            if (t.Kind != HlslTokenKind.Identifier || !_macros.TryGetValue(t.Text, out var macro) || (t.Hide != null && t.Hide.Contains(t.Text)))
            {
                output.Add(t);
                i++;
                continue;
            }
            if (++guard > 400_000)
                throw new ShaderConversionException("macro expansion does not settle");
            var hide = t.Hide == null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(t.Hide, StringComparer.Ordinal);
            hide.Add(t.Text);
            if (macro.Params == null)
            {
                var body = Paste(macro.Body.Select(b => b.WithHide(hide)).ToList());
                work.RemoveAt(i);
                work.InsertRange(i, body);
                continue;
            }
            int open = i + 1;
            if (open >= work.Count || !work[open].Is("("))
            {
                output.Add(t);
                i++;
                continue;
            }
            var args = new List<List<HlslToken>>();
            var current = new List<HlslToken>();
            int depth = 0;
            int j = open + 1;
            for (; j < work.Count; j++)
            {
                var a = work[j];
                if (a.Is("(") || a.Is("[") || a.Is("{"))
                    depth++;
                else if (a.Is(")") || a.Is("]") || a.Is("}"))
                {
                    if (depth == 0 && a.Is(")"))
                        break;
                    depth--;
                }
                else if (a.Is(",") && depth == 0 && !(macro.Variadic && args.Count >= macro.Params.Count))
                {
                    args.Add(current);
                    current = new List<HlslToken>();
                    continue;
                }
                current.Add(a);
            }
            if (j >= work.Count)
            {
                output.Add(t);
                i++;
                continue;
            }
            if (current.Count > 0 || args.Count > 0 || macro.Params.Count > 0)
                args.Add(current);
            var substituted = Substitute(macro, args, hide);
            work.RemoveRange(i, j - i + 1);
            work.InsertRange(i, substituted);
        }
        return output;
    }

    private List<HlslToken> Substitute(Macro macro, List<List<HlslToken>> args, HashSet<string> hide)
    {
        var parameters = macro.Params!;
        List<HlslToken> Arg(string name)
        {
            int index = parameters.IndexOf(name);
            if (index >= 0)
                return index < args.Count ? args[index] : new List<HlslToken>();
            if (name == "__VA_ARGS__" && macro.Variadic)
            {
                var rest = new List<HlslToken>();
                for (int k = parameters.Count; k < args.Count; k++)
                {
                    if (k > parameters.Count)
                        rest.Add(new HlslToken(HlslTokenKind.Punct, ",", 0));
                    rest.AddRange(args[k]);
                }
                return rest;
            }
            return null!;
        }
        bool IsParam(HlslToken token) => token.Kind == HlslTokenKind.Identifier
            && (parameters.Contains(token.Text) || (macro.Variadic && token.Text == "__VA_ARGS__"));

        var result = new List<HlslToken>();
        var body = macro.Body;
        for (int k = 0; k < body.Count; k++)
        {
            var b = body[k];
            if (b.Is("#") && k + 1 < body.Count && IsParam(body[k + 1]))
            {
                var text = string.Join(" ", Arg(body[k + 1].Text).Select(a => a.Text)).Replace("\"", "\\\"");
                result.Add(new HlslToken(HlslTokenKind.String, "\"" + text + "\"", b.Line, b.SpaceBefore, hide));
                k++;
                continue;
            }
            if (IsParam(b))
            {
                bool pasted = (k > 0 && body[k - 1].Is("##")) || (k + 1 < body.Count && body[k + 1].Is("##"));
                var arg = Arg(b.Text);
                var replacement = pasted ? arg : Expand(arg);
                bool first = true;
                foreach (var a in replacement)
                {
                    result.Add(new HlslToken(a.Kind, a.Text, a.Line, first ? b.SpaceBefore : a.SpaceBefore, Union(a.Hide, hide)));
                    first = false;
                }
                if (replacement.Count == 0 && pasted)
                    result.Add(new HlslToken(HlslTokenKind.Identifier, "", b.Line, false, hide));
                continue;
            }
            result.Add(b.WithHide(Union(b.Hide, hide)));
        }
        return Paste(result);
    }

    private static HashSet<string> Union(HashSet<string>? a, HashSet<string> b)
    {
        if (a == null || a.Count == 0)
            return b;
        var u = new HashSet<string>(a, StringComparer.Ordinal);
        u.UnionWith(b);
        return u;
    }

    private static List<HlslToken> Paste(List<HlslToken> tokens)
    {
        if (!tokens.Any(t => t.Is("##")))
            return tokens.Where(t => t.Text.Length > 0).ToList();
        var result = new List<HlslToken>();
        for (int k = 0; k < tokens.Count; k++)
        {
            var t = tokens[k];
            if (t.Is("##") && result.Count > 0 && k + 1 < tokens.Count)
            {
                var left = result[^1];
                var right = tokens[k + 1];
                var joined = left.Text + right.Text;
                result.RemoveAt(result.Count - 1);
                var lexed = HlslLexer.Tokenize(joined, left.Line);
                foreach (var l in lexed)
                    result.Add(new HlslToken(l.Kind, l.Text, left.Line, left.SpaceBefore, left.Hide));
                k++;
                continue;
            }
            result.Add(t);
        }
        return result.Where(t => t.Text.Length > 0).ToList();
    }

    // #if: defined() first, then macros, then whatever is left as an identifier counts as 0
    private bool Evaluate(List<HlslToken> tokens)
    {
        var resolved = new List<HlslToken>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].IsWord("defined"))
            {
                string? name = null;
                if (i + 1 < tokens.Count && tokens[i + 1].Is("(") && i + 2 < tokens.Count)
                {
                    name = tokens[i + 2].Text;
                    i += 3;
                }
                else if (i + 1 < tokens.Count)
                {
                    name = tokens[i + 1].Text;
                    i += 1;
                }
                resolved.Add(new HlslToken(HlslTokenKind.Number, name != null && _macros.ContainsKey(name) ? "1" : "0", tokens[0].Line));
                continue;
            }
            resolved.Add(tokens[i]);
        }
        var expanded = Expand(resolved);
        var e = new ConditionEvaluator(expanded);
        try
        {
            return e.Parse() != 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed class ConditionEvaluator
    {
        private readonly List<HlslToken> _t;
        private int _p;

        public ConditionEvaluator(List<HlslToken> tokens) => _t = tokens;

        private HlslToken? Peek => _p < _t.Count ? _t[_p] : null;

        private bool Accept(string punct)
        {
            if (Peek?.Is(punct) == true)
            {
                _p++;
                return true;
            }
            return false;
        }

        public long Parse() => Ternary();

        private long Ternary()
        {
            long c = Binary(0);
            if (Accept("?"))
            {
                long a = Ternary();
                Accept(":");
                long b = Ternary();
                return c != 0 ? a : b;
            }
            return c;
        }

        private static readonly string[][] Levels =
        {
            new[] { "||" }, new[] { "&&" }, new[] { "|" }, new[] { "^" }, new[] { "&" }, new[] { "==", "!=" },
            new[] { "<", ">", "<=", ">=" }, new[] { "<<", ">>" }, new[] { "+", "-" }, new[] { "*", "/", "%" },
        };

        private long Binary(int level)
        {
            if (level >= Levels.Length)
                return Unary();
            long left = Binary(level + 1);
            while (Peek is { Kind: HlslTokenKind.Punct } op && Array.IndexOf(Levels[level], op.Text) >= 0)
            {
                _p++;
                long right = Binary(level + 1);
                left = op.Text switch
                {
                    "||" => (left != 0 || right != 0) ? 1 : 0,
                    "&&" => (left != 0 && right != 0) ? 1 : 0,
                    "|" => left | right,
                    "^" => left ^ right,
                    "&" => left & right,
                    "==" => left == right ? 1 : 0,
                    "!=" => left != right ? 1 : 0,
                    "<" => left < right ? 1 : 0,
                    ">" => left > right ? 1 : 0,
                    "<=" => left <= right ? 1 : 0,
                    ">=" => left >= right ? 1 : 0,
                    "<<" => left << (int)right,
                    ">>" => left >> (int)right,
                    "+" => left + right,
                    "-" => left - right,
                    "*" => left * right,
                    "/" => right == 0 ? 0 : left / right,
                    "%" => right == 0 ? 0 : left % right,
                    _ => 0,
                };
            }
            return left;
        }

        private long Unary()
        {
            if (Accept("!"))
                return Unary() == 0 ? 1 : 0;
            if (Accept("-"))
                return -Unary();
            if (Accept("+"))
                return Unary();
            if (Accept("~"))
                return ~Unary();
            if (Accept("("))
            {
                long v = Ternary();
                Accept(")");
                return v;
            }
            var t = Peek;
            if (t == null)
                throw new FormatException();
            _p++;
            if (t.Kind == HlslTokenKind.Number)
                return ParseNumber(t.Text);
            if (t.IsWord("true"))
                return 1;
            // a name nobody defined reads as 0, a call to one too
            if (t.Kind == HlslTokenKind.Identifier && Peek?.Is("(") == true)
            {
                int depth = 0;
                do
                {
                    if (Peek!.Is("(")) depth++;
                    else if (Peek!.Is(")")) depth--;
                    _p++;
                } while (depth > 0 && Peek != null);
            }
            return 0;
        }

        private static long ParseNumber(string text)
        {
            var s = text.TrimEnd('u', 'U', 'l', 'L', 'f', 'F', 'h', 'H');
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
                return hex;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                return v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return (long)d;
            return 0;
        }
    }
}
