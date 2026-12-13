// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using static Lumora.Core.Assets.ShaderSourceValidator;

namespace Lumora.Core.Assets;

internal sealed class ShaderLoopGuard
{
    private const string Counter = "lumoraLoopGuard";
    private static readonly Regex Loop = new(@"\b(?:for|do|while)\b", RegexOptions.Compiled);
    private static readonly Regex Token = new(@"\w+|[^\s]", RegexOptions.Compiled);
    private static readonly Regex Counted = new(
        @"^\s*(?:u?int\s+)?(\w+)\s*=\s*(-?\d+)u?\s*;\s*\1\s*(<=?)\s*(-?\d+)u?\s*;",
        RegexOptions.Compiled);
    private readonly MatchCollection _tokens;
    private readonly Dictionary<int, int> _close = new();
    private readonly SortedDictionary<int, StringBuilder> _insert = new();

    private ShaderLoopGuard(string code) => _tokens = Token.Matches(code);

    public static string Prepare(string code, Result result)
    {
        if (!Loop.IsMatch(code))
            return code;
        if (code.Contains(Counter, StringComparison.Ordinal))
        {
            result.Errors.Add($"names starting with {Counter} are reserved for loop counters");
            return "";
        }
        return new ShaderLoopGuard(code).Rewrite(code, result);
    }

    private string At(int i) => i >= 0 && i < _tokens.Count ? _tokens[i].Value : "";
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
            case "if": case "for": case "while": case "switch":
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
        int pos = token == _tokens.Count ? _tokens[token - 1].Index + _tokens[token - 1].Length : _tokens[token].Index;
        if (!_insert.TryGetValue(pos, out var part))
            _insert.Add(pos, part = new StringBuilder());
        part.Append(text);
    }

    private string Rewrite(string code, Result result)
    {
        if (!PairDelimiters())
        {
            result.Errors.Add("unmatched shader parentheses or braces");
            return "";
        }

        var tails = new HashSet<int>();
        var parents = new Stack<(int End, long Product)>();
        int root = 0;
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (At(i) is not ("for" or "while" or "do") || tails.Contains(i))
                continue;
            if (++result.LoopCount > MaxLoops)
            {
                result.Errors.Add($"too many loops (max {MaxLoops})");
                return "";
            }
            int body = At(i) == "do" ? i + 1 : After(i + 1);
            int end = End(i);
            int bodyEnd = End(body);
            if (end < 0 || bodyEnd < 0)
            {
                result.Errors.Add($"incomplete {At(i)} loop");
                return "";
            }
            if (At(i) == "do")
                tails.Add(bodyEnd);
            while (parents.Count > 0 && parents.Peek().End <= i)
                parents.Pop();
            long product = parents.Count == 0 ? 1 : parents.Peek().Product;
            var count = At(i) == "for" ? Counted.Match(code[(_tokens[i + 1].Index + 1).._tokens[body - 1].Index]) : null;
            if (count?.Success == true)
            {
                if (!int.TryParse(count.Groups[2].Value, out int first) || !int.TryParse(count.Groups[4].Value, out int last))
                {
                    result.Errors.Add("loop bounds must fit a signed 32-bit integer");
                    return "";
                }
                long iterations = System.Math.Max(0, (long)last - first + (count.Groups[3].Value == "<=" ? 1 : 0));
                if (iterations > MaxLoopBound || iterations * product > MaxNestedLoopProduct)
                {
                    result.Errors.Add($"loop exceeds {MaxLoopBound} iterations or {MaxNestedLoopProduct} across nested loops");
                    return "";
                }
                result.MaxLoopBoundSeen = System.Math.Max(result.MaxLoopBoundSeen, (int)iterations);
                product *= System.Math.Max(1, iterations);
            }
            else
                result.MaxLoopBoundSeen = MaxLoopBound;

            // declare inner counters outside the outer loop so another pass can't reset them
            if (parents.Count == 0)
            {
                root = i;
                Insert(root, "{ ");
                Insert(end, "} ");
            }
            string name = Counter + result.LoopCount;
            int limit = parents.Count == 0 ? MaxLoopBound : MaxNestedLoopProduct;
            Insert(root, $"int {name} = 0; ");
            Insert(body, $"{{ if ({name} >= {limit}) {{ break; }} {name}++; ");
            Insert(bodyEnd, "} ");
            parents.Push((end, product));
        }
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
