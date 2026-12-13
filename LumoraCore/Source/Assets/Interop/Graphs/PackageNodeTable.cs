// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Scripting;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static readonly Dictionary<string, Action<PackageNodeScope>> Handlers = new(StringComparer.Ordinal);

    // generated maps first, so a hand-written handler replaces its map
    static PackageNodeTable()
    {
        Maps();
        Values();
        Flow();
        Fields();
        Events();
        Maths();
        World();
        Misc();
        Composites();
        Locomotion();
        Seats();
        WorldA();
        WorldB();
        WorldC();
        WorldD();
        WorldE();
        Web();
        Buttons();
        Text();
        Playback();
        Session();
        TailMath();
        TailOps();
        TailData();
        TailWorld();
        TailCloud();
        TailLanes();
        TailCasts();
        TailRest();
        TailVolume();
        TypeNames();
    }

    public static bool TryGet(string cls, out Action<PackageNodeScope> handler) => Handlers.TryGetValue(cls, out handler!);

    public static bool Has(string cls) => Handlers.ContainsKey(cls);

    private static void On(string cls, Action<PackageNodeScope> handler) => Handlers[cls] = handler;

    private static void Same(Action<PackageNodeScope> handler, params string[] classes)
    {
        foreach (var cls in classes)
            Handlers[cls] = handler;
    }

    // signature templates substitute {T} or numbered generic arguments and {T}* repeats per list item
    // port pairs use imported=local names and an empty name targets the node
    // values supplies unwired defaults and set supplies local-only inputs - xlinka
    private static void Map(string cls, string ours, string? signature, string ins = "", string outs = "", string ops = "",
        string exits = "", string values = "", string set = "")
    {
        var fixedValues = Pairs(set);
        var inputs = Pairs(ins);
        var outputs = Pairs(outs);
        var operations = Pairs(ops);
        var calls = Pairs(exits);
        var unwired = Pairs(values);
        On(cls, s =>
        {
            int listCount = 0;
            string? list = null;
            foreach (var (theirs, _) in inputs)
            {
                if (theirs.EndsWith("[]", StringComparison.Ordinal))
                {
                    list = theirs[..^2];
                    listCount = s.Node.Refs(list).Count;
                }
            }
            string? sig = Signature(s, signature, listCount);
            if (signature != null && sig == null)
            {
                s.Fail($"its type {string.Join(",", s.Node.Args)} has no counterpart here");
                return;
            }
            // a repeated signature is a variadic node, so the list goes in chained in case it runs past the node's most
            // inputs - xlinka
            bool chained = list != null && signature != null && signature.EndsWith('*') && !signature.Contains(',');
            string node = chained ? ChainedList(s, ours, Signature(s, signature![..^1], 0)!, list!) : s.Add(ours, sig);
            foreach (var (port, raw) in fixedValues)
            {
                if (Value(raw, s) is { } fixedValue)
                    s.Set(node, port, fixedValue);
            }
            foreach (var (theirs, port) in inputs)
            {
                if (theirs.EndsWith("[]", StringComparison.Ordinal))
                {
                    if (!chained)
                        s.InList(theirs[..^2], node, Lettered);
                    continue;
                }
                unwired.TryGetValue(theirs, out var raw);
                s.In(theirs, node, port, raw == null ? null : Value(raw, s));
            }
            foreach (var (theirs, port) in outputs)
                s.Out(theirs, node, port);
            foreach (var (theirs, port) in operations)
                s.Op(theirs, node, port);
            foreach (var (theirs, port) in calls)
                s.Exit(theirs, node, port);
        });
    }

    private static string Lettered(int index) => ((char)('a' + index)).ToString();

    // our variadic nodes take a limited number of inputs (lettered a to p), a longer run goes on from the result so
    // far, each next node taking the one before as a. same left to right order as one node with them all - xlinka
    private static string Chained(PackageNodeScope s, string ours, string type, int count, Action<string, string, int> feed)
    {
        int most = ScriptEnvironment.Registry.TryGetDefinition(ours, out var definition) && definition.IsVariadic
            ? definition.MaxInputs : VariadicAttribute.Limit;
        string? last = null;
        int at = 0;
        do
        {
            int take = System.Math.Min(count - at, last == null ? most : most - 1);
            var parts = new string[System.Math.Max(take + (last == null ? 0 : 1), 2)];
            Array.Fill(parts, type);
            string node = s.Add(ours, string.Join(",", parts));
            int port = 0;
            if (last != null)
                s.Wire(last, "result", node, Lettered(port++));
            for (int k = 0; k < take; k++)
                feed(node, Lettered(port++), at + k);
            at += take;
            last = node;
        }
        while (at < count);
        return last;
    }

    private static string ChainedList(PackageNodeScope s, string ours, string type, string theirList)
        => Chained(s, ours, type, s.Node.Refs(theirList).Count, (node, port, i) => s.InAt(theirList, i, node, port));

    private static Dictionary<string, string> Pairs(string text)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            pairs[eq < 0 ? part : part[..eq]] = eq < 0 ? string.Empty : part[(eq + 1)..];
        }
        return pairs;
    }

    private static string? Signature(PackageNodeScope s, string? template, int listCount)
    {
        if (template == null)
            return null;
        int star = template.IndexOf('*');
        if (star > 0)
        {
            int begin = template.LastIndexOf(',', star) + 1;
            string repeated = template[begin..star];
            if (repeated is "{T}" or "{T0}")
                repeated = s.Arg(0) ?? string.Empty;
            if (repeated.Length == 0)
                return null;
            var parts = new string[System.Math.Max(listCount, 2)];
            Array.Fill(parts, repeated);
            template = template[..begin] + string.Join(",", parts) + template[(star + 1)..];
        }
        string[] tokens = { "{T}", "{T0}", "{T1}", "{T2}" };
        int[] args = { 0, 0, 1, 2 };
        for (int i = 0; i < tokens.Length; i++)
        {
            if (!template.Contains(tokens[i], StringComparison.Ordinal))
                continue;
            var t = s.Arg(args[i]);
            if (t == null)
                return null;
            template = template.Replace(tokens[i], t, StringComparison.Ordinal);
        }
        return template;
    }

    private static object? Value(string text, PackageNodeScope s)
    {
        if (text == "true" || text == "false")
            return text == "true";
        if (text == "identity")
            return Identity(s.Arg(0));
        if (text.StartsWith('['))
        {
            var parts = text.Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries);
            var numbers = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                numbers[i] = double.Parse(parts[i], CultureInfo.InvariantCulture);
            return numbers;
        }
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            return number;
        return text;
    }

    private static object? Identity(string? type) => type switch
    {
        "float2" or "int2" => new[] { 1d, 1d },
        "float3" or "int3" => new[] { 1d, 1d, 1d },
        "float4" or "int4" or "colorHDR" or "color" => new[] { 1d, 1d, 1d, 1d },
        "floatQ" => new[] { 0d, 0d, 0d, 1d },
        null => null,
        _ => 1d,
    };
}
