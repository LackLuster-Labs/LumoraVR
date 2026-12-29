// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using static Lumora.Core.Assets.ShaderSourceValidator;

namespace Lumora.Core.Assets;

// puts a counter in every loop so an imported shader cant hang the gpu. loops in functions called
// from loops multiply, three deep is a billion turns a pixel, so where that can pass MaxLoopTurns
// all of them share one count - xlinka
internal sealed class ShaderLoopGuard
{
    private const string Counter = "lumoraLoopGuard";
    // a hint_enum label is one token so a bracket in its words pairs with nothing. no backslash and no line break in
    // one, a quote left over from that is refused below - xlinka
    private static readonly Regex Token = new(@"""[^""\\\r\n]*""|\w+|[^\s]", RegexOptions.Compiled);
    private static readonly Regex Counted = new(
        @"^\s*(?:u?int\s+)?(\w+)\s*=\s*(-?\d+)u?\s*;\s*\1\s*(<=?)\s*(-?\d+)u?\s*;",
        RegexOptions.Compiled);
    private readonly List<string> _tokens = new();
    private readonly List<int> _starts = new();
    private readonly Dictionary<int, int> _close = new();
    private readonly SortedDictionary<int, StringBuilder> _insert = new();
    private readonly List<LoopAt> _loops = new();
    private readonly List<Function> _functions = new();

    // Start to End are token indexes. Turns = most times the body runs per call of the
    // function, outer loops multiplied in
    private readonly record struct LoopAt(int Start, int Body, int BodyEnd, int End, int Parent, double Turns);

    private sealed class Function
    {
        public string Name = "";
        public int Open;
        public int Close;
        public int Body;
        public int End;
        public readonly List<int> Calls = new();
        // Turns = most loop turns one call can take, Length = tokens with every callee written out
        public double Turns;
        public double Length;

        public bool IsStage => Name is "vertex" or "fragment" or "light";
    }

    // At reads every token many times and Match.Value cuts a new string on each read, so each token is cut once here -xlinka
    private ShaderLoopGuard(string code)
    {
        foreach (var m in Token.EnumerateMatches(code))
        {
            _tokens.Add(code.Substring(m.Index, m.Length));
            _starts.Add(m.Index);
        }
    }

    public static string Prepare(string code, Result result)
    {
        if (code.Contains(Counter, StringComparison.Ordinal))
        {
            result.Errors.Add($"names starting with {Counter} are reserved for loop counters");
            return "";
        }
        return new ShaderLoopGuard(code).Rewrite(code, result);
    }

    private string At(int i) => i >= 0 && i < _tokens.Count ? _tokens[i] : "";
    private int After(int i) => _close.TryGetValue(i, out int close) ? close + 1 : -1;

    private bool PairDelimiters()
    {
        var open = new Stack<int>();
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (At(i) is "(" or "{")
                open.Push(i);
            else if (At(i) is ")" or "}")
            {
                if (!open.TryPop(out int start) || At(start) != (At(i) == ")" ? "(" : "{"))
                    return false;
                _close.Add(start, i);
            }
        }
        return open.Count == 0;
    }

    // keep a dangling else or the tail of a do loop inside the same statement
    private int End(int i, int depth = 0)
    {
        if (depth > 64 || i < 0)
            return -1;
        switch (At(i))
        {
            case "{": return After(i);
            case "do":
                int tail = End(i + 1, depth + 1);
                int semi = After(tail + 1);
                return At(tail) == "while" && At(tail + 1) == "(" && At(semi) == ";" ? semi + 1 : -1;
            case "if":
            case "for":
            case "while":
            case "switch":
                if (At(i + 1) != "(")
                    return -1;
                int end = End(After(i + 1), depth + 1);
                return At(i) == "if" && At(end) == "else" ? End(end + 1, depth + 1) : end;
            default:
                for (; i < _tokens.Count; i++)
                {
                    if (At(i) == ";") return i + 1;
                    if (At(i) is "{" or "}") return -1;
                    if (At(i) == "(") i = _close[i];
                }
                return -1;
        }
    }

    private void Insert(int token, string text)
    {
        int pos = token == _tokens.Count ? _starts[token - 1] + _tokens[token - 1].Length : _starts[token];
        if (!_insert.TryGetValue(pos, out var part))
            _insert.Add(pos, part = new StringBuilder());
        part.Append(text);
    }

    private bool FindLoops(string code, Result result)
    {
        var tails = new HashSet<int>();
        var parents = new Stack<(int Loop, int End, long Product)>();
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (At(i) is not ("for" or "while" or "do") || tails.Contains(i))
                continue;
            if (++result.LoopCount > MaxLoops)
            {
                result.Errors.Add($"too many loops (max {MaxLoops})");
                return false;
            }
            int body = At(i) == "do" ? i + 1 : After(i + 1);
            int end = End(i);
            int bodyEnd = End(body);
            if (end < 0 || bodyEnd < 0)
            {
                result.Errors.Add($"incomplete {At(i)} loop");
                return false;
            }
            if (At(i) == "do")
                tails.Add(bodyEnd);
            while (parents.Count > 0 && parents.Peek().End <= i)
                parents.Pop();
            long product = parents.Count == 0 ? 1 : parents.Peek().Product;
            double turns = MaxLoopBound;
            var count = At(i) == "for" ? Counted.Match(code[(_starts[i + 1] + 1).._starts[body - 1]]) : null;
            if (count?.Success == true)
            {
                if (!int.TryParse(count.Groups[2].Value, out int first) || !int.TryParse(count.Groups[4].Value, out int last))
                {
                    result.Errors.Add("loop bounds must fit a signed 32-bit integer");
                    return false;
                }
                long iterations = System.Math.Max(0, (long)last - first + (count.Groups[3].Value == "<=" ? 1 : 0));
                if (iterations > MaxLoopBound || iterations * product > MaxNestedLoopProduct)
                {
                    result.Errors.Add($"loop exceeds {MaxLoopBound} iterations or {MaxNestedLoopProduct} across nested loops");
                    return false;
                }
                result.MaxLoopBoundSeen = System.Math.Max(result.MaxLoopBoundSeen, (int)iterations);
                product *= System.Math.Max(1, iterations);
                turns = iterations;
            }
            else
                result.MaxLoopBoundSeen = MaxLoopBound;

            int parent = parents.Count == 0 ? -1 : parents.Peek().Loop;
            if (parent >= 0)
                turns = System.Math.Min(MaxNestedLoopProduct, turns * _loops[parent].Turns);
            parents.Push((_loops.Count, end, product));
            _loops.Add(new LoopAt(i, body, bodyEnd, end, parent, turns));
        }
        return true;
    }

    private static bool IsName(string token) => token.Length > 0 && (char.IsLetter(token[0]) || token[0] == '_');

    private void FindFunctions()
    {
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (At(i) is not ("(" or "{"))
                continue;
            int close = _close[i];
            if (At(i) == "(" && At(close + 1) == "{" && IsName(At(i - 1)) && (IsName(At(i - 2)) || At(i - 2) == "]"))
            {
                int body = close + 1;
                _functions.Add(new Function { Name = At(i - 1), Open = i, Close = close, Body = body, End = _close[body] });
                i = _close[body];
                continue;
            }
            i = close;
        }
    }

    // how often the statement at a token runs for one run of the function it's in. a loop's own header goes once more
    private double Times(int token)
    {
        for (int i = _loops.Count - 1; i >= 0; i--)
        {
            var loop = _loops[i];
            if (token < loop.Start || token >= loop.End)
                continue;
            return token >= loop.Body && token < loop.BodyEnd ? loop.Turns : loop.Turns + (loop.Parent < 0 ? 1.0 : _loops[loop.Parent].Turns);
        }
        return 1.0;
    }

    // a function only sees the ones written before it, so one pass in order has every callee worked out already
    private bool Measure(Result result, out double turns)
    {
        turns = 0;
        var known = new Dictionary<string, (double Turns, double Length)>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in _functions)
            names.Add(function.Name);
        foreach (var function in _functions)
        {
            function.Length = function.End - function.Body;
            foreach (var loop in _loops)
            {
                if (loop.Start > function.Body && loop.Start < function.End)
                    function.Turns += loop.Turns;
            }
            for (int i = function.Body + 1; i < function.End; i++)
            {
                if (At(i + 1) != "(" || At(i - 1) == "." || !names.Contains(At(i)))
                    continue;
                if (!known.TryGetValue(At(i), out var callee))
                {
                    result.Errors.Add($"{function.Name} calls {At(i)}, which is itself or comes after it");
                    return false;
                }
                function.Calls.Add(i);
                function.Turns += callee.Turns * Times(i);
                function.Length += callee.Length;
            }
            // overloads share one name here so the longest of them counts
            known.TryGetValue(function.Name, out var before);
            known[function.Name] = (System.Math.Max(before.Turns, function.Turns), System.Math.Max(before.Length, function.Length));
            turns = System.Math.Max(turns, function.Turns);
            if (function.Length > MaxWrittenOut)
            {
                result.Errors.Add("functions calling functions come out too long once every call is written out");
                return false;
            }
        }
        return true;
    }

    // one counter for all loops, passed down to every function that has a loop or calls one that does
    private void ShareCount()
    {
        var looping = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in _functions)
        {
            if (function.Turns > 0)
                looping.Add(function.Name);
        }
        foreach (var function in _functions)
        {
            if (!looping.Contains(function.Name))
                continue;
            if (function.IsStage)
                Insert(function.Body + 1, $"int {Counter} = {MaxLoopTurns}; ");
            else
                Insert(function.Close, (function.Close == function.Open + 1 ? "" : ", ") + $"inout int {Counter}");
            foreach (int call in function.Calls)
            {
                if (looping.Contains(At(call)))
                    Insert(_close[call + 1], (_close[call + 1] == call + 2 ? "" : ", ") + Counter);
            }
        }
    }

    private string Rewrite(string code, Result result)
    {
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (At(i) == "\"")
            {
                result.Errors.Add("a shader string is never closed on its line, or has a backslash in it");
                return "";
            }
        }
        if (!PairDelimiters())
        {
            result.Errors.Add("unmatched shader parentheses or braces");
            return "";
        }
        if (!FindLoops(code, result))
            return "";
        FindFunctions();
        if (!Measure(result, out double turns))
            return "";
        bool shared = turns > MaxLoopTurns;
        if (shared)
        {
            ShareCount();
            result.Warnings.Add($"loops inside functions called from loops, {MaxLoopTurns} turns a pixel between them");
        }

        int root = 0;
        for (int i = 0; i < _loops.Count; i++)
        {
            var loop = _loops[i];
            // declare inner counters outside the outer loop so another pass can't reset them
            if (loop.Parent < 0)
            {
                root = loop.Start;
                Insert(root, "{ ");
                Insert(loop.End, "} ");
            }
            string name = Counter + (i + 1);
            int limit = loop.Parent < 0 ? MaxLoopBound : MaxNestedLoopProduct;
            Insert(root, $"int {name} = 0; ");
            Insert(loop.Body, shared
                ? $"{{ if ({name} >= {limit} || {Counter} <= 0) {{ break; }} {name}++; {Counter}--; "
                : $"{{ if ({name} >= {limit}) {{ break; }} {name}++; ");
            Insert(loop.BodyEnd, "} ");
        }
        if (_insert.Count == 0)
            return code;
        var output = new StringBuilder(code.Length);
        int from = 0;
        foreach (var (index, value) in _insert)
        {
            output.Append(code, from, index - from).Append(value);
            from = index;
        }
        return output.Append(code, from, code.Length - from).ToString();
    }
}
