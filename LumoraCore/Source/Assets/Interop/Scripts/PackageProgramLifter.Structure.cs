// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Lumora.Core.Assets.Interop.Scripts;

// irreducible control flow uses a numbered state loop when if and loop reconstruction fails - xlinka
public sealed partial class PackageProgramLifter
{
    private abstract class Statement
    {
    }

    private sealed class Line : Statement
    {
        public readonly string Text;

        public Line(string text) => Text = text;
    }

    private sealed class Branch : Statement
    {
        public string Test = string.Empty;
        public List<Statement> Then = new(), Else = new();
    }

    private sealed class Loop : Statement
    {
        public string? Test;
        public List<Statement> Body = new();
    }

    private sealed class Leave : Statement
    {
        public readonly string Word;

        public Leave(string word) => Word = word;
    }

    private sealed class LoopInfo
    {
        public Block Header = null!;
        public readonly HashSet<Block> Body = new();
        public Block? Follow;
        public LoopInfo? Parent;
        public HashSet<Block> Reaching = new();
    }

    private sealed class Layout
    {
        public Function Function = null!;
        public int[] Dominator = Array.Empty<int>();
        public int[] PostDominator = Array.Empty<int>();
        public readonly Dictionary<Block, LoopInfo> Loops = new();
        public int Emitted, Budget;
    }

    private sealed class CannotStructure : Exception
    {
        public CannotStructure(string why) : base(why)
        {
        }
    }

    // ---------------------------------------------------------------- the method's shape

    private List<Statement>? Structure(Function function, out string? why)
    {
        why = null;
        if (function.Entry == null)
        {
            why = "no start";
            return null;
        }
        try
        {
            var shape = new Layout { Function = function, Budget = function.Order.Count * 8 + 64 };
            Dominators(shape);
            FindLoops(shape);
            PostDominators(shape);
            var body = Emit(shape, function.Entry, null, null, false);
            Tidy(body, inLoop: false);
            if (body.Count > 0 && body[^1] is Leave { Word: "return" })
                body.RemoveAt(body.Count - 1);
            return body;
        }
        catch (CannotStructure ex)
        {
            why = ex.Message;
            return null;
        }
    }

    private static void Dominators(Layout shape)
    {
        var order = shape.Function.Order;
        var idom = Enumerable.Repeat(-1, order.Count).ToArray();
        idom[0] = 0;
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 1; i < order.Count; i++)
            {
                int best = -1;
                foreach (var p in order[i].Predecessors)
                {
                    if (p.Id < 0 || p.Id >= order.Count || order[p.Id] != p || idom[p.Id] < 0)
                        continue;
                    best = best < 0 ? p.Id : Intersect(idom, best, p.Id);
                }
                if (best >= 0 && idom[i] != best)
                {
                    idom[i] = best;
                    changed = true;
                }
            }
        }
        shape.Dominator = idom;
    }

    private static int Intersect(int[] idom, int a, int b)
    {
        int guard = 0;
        while (a != b && guard++ < 1 << 20)
        {
            while (a > b)
                a = idom[a];
            while (b > a)
                b = idom[b];
        }
        return a;
    }

    private static bool Dominates(Layout shape, Block a, Block b)
    {
        int at = b.Id;
        int guard = 0;
        while (guard++ < 1 << 20)
        {
            if (at == a.Id)
                return true;
            if (at == 0)
                return false;
            at = shape.Dominator[at];
        }
        return false;
    }

    private static void FindLoops(Layout shape)
    {
        var order = shape.Function.Order;
        foreach (var block in order)
        {
            foreach (var next in block.Successors)
            {
                if (next.Id > block.Id)
                    continue;
                if (!Dominates(shape, next, block))
                    throw new CannotStructure("a loop with two ways in");
                if (!shape.Loops.TryGetValue(next, out var loop))
                    shape.Loops[next] = loop = new LoopInfo { Header = next };
                loop.Body.Add(next);
                var stack = new Stack<Block>();
                if (loop.Body.Add(block))
                    stack.Push(block);
                while (stack.Count > 0)
                {
                    var at = stack.Pop();
                    foreach (var p in at.Predecessors)
                    {
                        if (loop.Body.Add(p))
                            stack.Push(p);
                    }
                }
            }
        }
        // the loop around each loop is the smallest other one holding its header
        foreach (var loop in shape.Loops.Values)
        {
            LoopInfo? parent = null;
            foreach (var other in shape.Loops.Values)
            {
                if (ReferenceEquals(other, loop) || !other.Body.Contains(loop.Header) || other.Body.Count <= loop.Body.Count)
                    continue;
                if (parent == null || other.Body.Count < parent.Body.Count)
                    parent = other;
            }
            loop.Parent = parent;
            var reach = new HashSet<Block> { loop.Header };
            var stack = new Stack<Block>();
            stack.Push(loop.Header);
            while (stack.Count > 0)
            {
                var at = stack.Pop();
                foreach (var p in at.Predecessors)
                {
                    if (reach.Add(p))
                        stack.Push(p);
                }
            }
            loop.Reaching = reach;
        }
        foreach (var loop in shape.Loops.Values)
        {
            var exits = new List<Block>();
            foreach (var block in loop.Body)
            {
                foreach (var next in block.Successors)
                {
                    if (!loop.Body.Contains(next) && !exits.Contains(next))
                        exits.Add(next);
                }
            }
            exits.Sort((a, b) => a.Id.CompareTo(b.Id));
            var open = exits.Where(e => !Terminal(e, loop)).ToList();
            // with every way out ending the method, the one the loop's own test leaves by is what comes after it, and a
            // bare return is the last pick since writing it in place costs nothing
            loop.Follow = open.Count > 0 ? open[0]
                : exits.OrderBy(e => e.Steps.Count == 0 && e.Exit == Exit.Return ? 1 : 0).ThenBy(e => loop.Header.Successors.Contains(e) ? 0 : 1).ThenBy(e => e.Id).FirstOrDefault();
            // a way out to anywhere else would be a break out of two loops at once
            foreach (var other in open.Skip(1))
            {
                if (!IsFollowOfOuter(other, loop))
                    throw new CannotStructure("a loop with two ways out that go on");
            }
        }
    }

    // a block from which the method only ends, never coming back into the loop or any loop around it
    private static bool Terminal(Block block, LoopInfo loop)
    {
        for (var at = loop; at != null; at = at.Parent)
        {
            if (at.Reaching.Contains(block))
                return false;
        }
        return true;
    }

    private static bool IsFollowOfOuter(Block block, LoopInfo loop) => false;

    private static void PostDominators(Layout shape)
    {
        var order = shape.Function.Order;
        int n = order.Count;
        // reverse post order on the reversed graph, from a single end every return goes to
        var ends = order.Where(b => b.Exit is Exit.Return or Exit.Fail || b.Successors.Count == 0).ToHashSet();
        var seen = new bool[n];
        var post = new List<int>();
        var stack = new Stack<(int Block, int Next)>();
        foreach (var end in ends)
        {
            if (seen[end.Id])
                continue;
            seen[end.Id] = true;
            stack.Push((end.Id, 0));
            while (stack.Count > 0)
            {
                var (b, next) = stack.Pop();
                var preds = order[b].Predecessors;
                if (next < preds.Count)
                {
                    stack.Push((b, next + 1));
                    var p = preds[next];
                    if (p.Id >= 0 && p.Id < n && order[p.Id] == p && !seen[p.Id])
                    {
                        seen[p.Id] = true;
                        stack.Push((p.Id, 0));
                    }
                    continue;
                }
                post.Add(b);
            }
        }
        // the virtual end is n
        var rank = Enumerable.Repeat(-1, n + 1).ToArray();
        post.Reverse();
        var rpo = new List<int> { n };
        rpo.AddRange(post);
        for (int i = 0; i < rpo.Count; i++)
            rank[rpo[i]] = i;
        var ipdom = Enumerable.Repeat(-1, n + 1).ToArray();
        ipdom[n] = n;
        bool changed = true;
        int IntersectRank(int a, int b)
        {
            int guard = 0;
            while (a != b && guard++ < 1 << 20)
            {
                while (rank[a] > rank[b])
                    a = ipdom[a];
                while (rank[b] > rank[a])
                    b = ipdom[b];
            }
            return a;
        }
        while (changed)
        {
            changed = false;
            foreach (int b in post)
            {
                int best = -1;
                var block = order[b];
                if (ends.Contains(block))
                    best = n;
                foreach (var s in block.Successors)
                {
                    if (s.Id < 0 || s.Id >= n || ipdom[s.Id] < 0)
                        continue;
                    best = best < 0 ? s.Id : IntersectRank(best, s.Id);
                }
                if (best >= 0 && ipdom[b] != best)
                {
                    ipdom[b] = best;
                    changed = true;
                }
            }
        }
        if (post.Count < n)
            throw new CannotStructure("a block that never reaches an end");
        shape.PostDominator = ipdom;
    }

    private static Block? Join(Layout shape, Block block, LoopInfo? loop)
    {
        int j = shape.PostDominator[block.Id];
        if (j < 0 || j >= shape.Function.Order.Count)
            return null;
        var join = shape.Function.Order[j];
        if (loop != null && !loop.Body.Contains(join) && join != loop.Follow)
            return null;
        return join;
    }

    // ---------------------------------------------------------------- statements from blocks

    private List<Statement> Emit(Layout shape, Block start, Block? stop, LoopInfo? loop, bool atHeader)
    {
        var output = new List<Statement>();
        var block = start;
        bool first = atHeader;
        while (block != null)
        {
            if (++shape.Emitted > shape.Budget)
                throw new CannotStructure("the method keeps folding into itself");
            if (block == stop)
                break;
            if (loop != null && !first)
            {
                if (block == loop.Header)
                {
                    output.Add(new Leave("continue"));
                    break;
                }
                if (block == loop.Follow)
                {
                    output.Add(new Leave("break"));
                    break;
                }
                if (!loop.Body.Contains(block))
                {
                    if (!Terminal(block, loop))
                        throw new CannotStructure("a jump out of two loops at once");
                    output.AddRange(Emit(shape, block, null, null, false));
                    break;
                }
            }
            if (shape.Loops.TryGetValue(block, out var own) && !(first && ReferenceEquals(loop, own)))
            {
                var body = Emit(shape, block, null, own, true);
                output.Add(new Loop { Body = body });
                if (own.Follow == null)
                    break;
                block = own.Follow;
                first = false;
                continue;
            }
            first = false;
            output.AddRange(block.Body ?? new List<Statement>());
            switch (block.Exit)
            {
                case Exit.Return:
                    output.Add(new Leave("return"));
                    return output;
                case Exit.Fail:
                    output.Add(new Line("// " + (block.Problem ?? "this step does not read")));
                    output.Add(new Leave("return"));
                    return output;
                case Exit.Goto:
                    block = shape.Function.Blocks.GetValueOrDefault(block.Then);
                    if (block == null)
                    {
                        output.Add(new Leave("return"));
                        return output;
                    }
                    continue;
                case Exit.Branch:
                    {
                        var join = Join(shape, block, loop);
                        var then = shape.Function.Blocks.GetValueOrDefault(block.Then);
                        var otherwise = block.Else >= 0 ? shape.Function.Blocks.GetValueOrDefault(block.Else) : null;
                        var branch = new Branch { Test = block.TestText ?? "false" };
                        branch.Then = then != null ? Emit(shape, then, join, loop, false) : new List<Statement> { new Leave("return") };
                        branch.Else = otherwise != null ? Emit(shape, otherwise, join, loop, false) : new List<Statement> { new Leave("return") };
                        output.Add(branch);
                        if (join == null)
                            return output;
                        block = join;
                        continue;
                    }
                case Exit.Switch:
                    {
                        var join = Join(shape, block, loop);
                        // the case number is read once into a value of its own, so each case is its own test and a long
                        // switch never nests
                        var held = SwitchValue(shape.Function);
                        output.Add(new Line(held + " = " + (block.TestText ?? "0") + ";"));
                        foreach (var (target, cases) in block.Cases)
                        {
                            var arm = shape.Function.Blocks.GetValueOrDefault(target);
                            var match = string.Join(" || ", cases.Select(k => "(" + held + " == " + k.ToString(CultureInfo.InvariantCulture) + ")"));
                            output.Add(new Branch { Test = match, Then = arm != null ? Emit(shape, arm, join, loop, false) : new List<Statement>() });
                        }
                        if (join == null)
                            return output;
                        block = join;
                        continue;
                    }
            }
        }
        return output;
    }

    private static string SwitchValue(Function function)
    {
        var name = "liftedCase" + function.Extra.Count.ToString(CultureInfo.InvariantCulture);
        function.Extra.Add(("int", name));
        return name;
    }

    private static string Negate(string test)
    {
        if (test.StartsWith("!(", StringComparison.Ordinal) && Closes(test[1..]))
            return test[2..^1];
        if (test.StartsWith('!') && test.Length > 1 && test[1..].All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
            return test[1..];
        return "!" + Wrap(test);
    }

    // a side that always leaves
    private static bool Leaves(List<Statement> list) => list.Count > 0 && list[^1] switch
    {
        Leave => true,
        Branch branch => Leaves(branch.Then) && Leaves(branch.Else),
        _ => false,
    };

    // a loop entry that only branches is a while condition
    // branches that always exit do not need an else - xlinka
    private static void Tidy(List<Statement> list, bool inLoop)
    {
        for (int i = 0; i < list.Count; i++)
        {
            switch (list[i])
            {
                case Branch branch:
                    Tidy(branch.Then, inLoop);
                    Tidy(branch.Else, inLoop);
                    if (branch.Then.Count == 0 && branch.Else.Count > 0)
                    {
                        branch.Test = Negate(branch.Test);
                        (branch.Then, branch.Else) = (branch.Else, branch.Then);
                    }
                    if (branch.Else.Count > 0 && Leaves(branch.Then))
                    {
                        list.InsertRange(i + 1, branch.Else);
                        branch.Else = new List<Statement>();
                    }
                    else if (branch.Else.Count > 0 && Leaves(branch.Else) && !(branch.Else.Count == 1 && branch.Else[0] is Branch))
                    {
                        var rest = branch.Then;
                        branch.Test = Negate(branch.Test);
                        branch.Then = branch.Else;
                        branch.Else = new List<Statement>();
                        list.InsertRange(i + 1, rest);
                    }
                    break;
                case Loop loop:
                    Tidy(loop.Body, inLoop: true);
                    if (loop.Test == null && loop.Body.Count > 0 && loop.Body[0] is Branch { } head)
                    {
                        if (head.Else.Count == 1 && head.Else[0] is Leave { Word: "break" } && !Mentions(head.Then, "break"))
                        {
                            loop.Test = head.Test;
                            loop.Body.RemoveAt(0);
                            loop.Body.InsertRange(0, head.Then);
                        }
                        else if (head.Then.Count == 1 && head.Then[0] is Leave { Word: "break" } && head.Else.Count == 0)
                        {
                            loop.Test = Negate(head.Test);
                            loop.Body.RemoveAt(0);
                        }
                    }
                    while (loop.Body.Count > 0 && loop.Body[^1] is Leave { Word: "continue" })
                        loop.Body.RemoveAt(loop.Body.Count - 1);
                    break;
            }
        }
        // nothing after a statement that leaves runs
        for (int i = 0; i < list.Count - 1; i++)
        {
            if (list[i] is Leave)
            {
                list.RemoveRange(i + 1, list.Count - i - 1);
                break;
            }
        }
    }

    // a break or continue that belongs to this level, not to a loop inside it
    private static bool Mentions(List<Statement> list, string word)
    {
        foreach (var statement in list)
        {
            switch (statement)
            {
                case Leave leave when leave.Word == word:
                    return true;
                case Branch branch when Mentions(branch.Then, word) || Mentions(branch.Else, word):
                    return true;
            }
        }
        return false;
    }

    // ---------------------------------------------------------------- the step loop

    private const string StepName = "liftedStep";

    private static List<Statement> Stepped(Function function)
    {
        var body = new List<Statement> { new Line("int " + StepName + " = " + function.Entry!.Id.ToString(CultureInfo.InvariantCulture) + ";") };
        var loop = new Loop();
        Branch? top = null, at = null;
        string Go(int target) => function.Blocks.TryGetValue(target, out var next) ? StepName + " = " + next.Id.ToString(CultureInfo.InvariantCulture) + ";" : "return;";
        foreach (var block in function.Order)
        {
            var branch = new Branch { Test = StepName + " == " + block.Id.ToString(CultureInfo.InvariantCulture) };
            branch.Then.AddRange(block.Body ?? new List<Statement>());
            switch (block.Exit)
            {
                case Exit.Goto:
                    branch.Then.Add(Leaving(Go(block.Then)));
                    break;
                case Exit.Branch:
                    {
                        var choice = new Branch { Test = block.TestText ?? "false" };
                        choice.Then.Add(Leaving(Go(block.Then)));
                        choice.Else.Add(Leaving(block.Else >= 0 ? Go(block.Else) : "return;"));
                        branch.Then.Add(choice);
                        break;
                    }
                case Exit.Switch:
                    {
                        Branch? first = null, last = null;
                        foreach (var (target, cases) in block.Cases)
                        {
                            var arm = new Branch { Test = string.Join(" || ", cases.Select(k => "(" + Wrap(block.TestText ?? "0") + " == " + k.ToString(CultureInfo.InvariantCulture) + ")")) };
                            arm.Then.Add(Leaving(Go(target)));
                            if (first == null)
                                first = arm;
                            else
                                last!.Else.Add(arm);
                            last = arm;
                        }
                        if (first != null)
                            branch.Then.Add(first);
                        break;
                    }
                case Exit.Fail:
                    branch.Then.Add(new Line("// " + (block.Problem ?? "this step does not read")));
                    branch.Then.Add(new Leave("return"));
                    break;
                default:
                    branch.Then.Add(new Leave("return"));
                    break;
            }
            if (block.Exit != Exit.Return && block.Exit != Exit.Fail)
                branch.Then.Add(new Leave("continue"));
            if (top == null)
                top = branch;
            else
                at!.Else.Add(branch);
            at = branch;
        }
        if (top != null)
            loop.Body.Add(top);
        loop.Body.Add(new Leave("return"));
        body.Add(loop);
        return body;
    }

    private static Statement Leaving(string text) => text == "return;" ? new Leave("return") : new Line(text);

    // ---------------------------------------------------------------- text

    private static void Print(StringBuilder text, List<Statement> list, int indent)
    {
        var pad = new string(' ', indent * 4);
        foreach (var statement in list)
        {
            switch (statement)
            {
                case Line line:
                    text.Append(pad).Append(line.Text).Append('\n');
                    break;
                case Leave leave:
                    text.Append(pad).Append(leave.Word).Append(";\n");
                    break;
                case Branch branch:
                    PrintBranch(text, branch, indent, pad);
                    break;
                case Loop loop:
                    text.Append(pad).Append("while (").Append(loop.Test ?? "true").Append(")\n").Append(pad).Append("{\n");
                    Print(text, loop.Body, indent + 1);
                    text.Append(pad).Append("}\n");
                    break;
            }
        }
    }

    private static void PrintBranch(StringBuilder text, Branch branch, int indent, string pad)
    {
        text.Append(pad).Append("if (").Append(branch.Test).Append(")\n").Append(pad).Append("{\n");
        Print(text, branch.Then, indent + 1);
        text.Append(pad).Append("}\n");
        if (branch.Else.Count == 0)
            return;
        if (branch.Else.Count == 1 && branch.Else[0] is Branch chained)
        {
            text.Append(pad).Append("else ");
            var inner = new StringBuilder();
            PrintBranch(inner, chained, indent, pad);
            text.Append(inner.ToString().TrimStart(' '));
            return;
        }
        text.Append(pad).Append("else\n").Append(pad).Append("{\n");
        Print(text, branch.Else, indent + 1);
        text.Append(pad).Append("}\n");
    }
}
