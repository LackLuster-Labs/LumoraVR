// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Lumora.Script.LoomSharp;

// Print reparses its output and falls back to explicit nodes on mismatches. Parse enforces nesting limits and resolves no CLR names; the compiler validates its graph. - xlinka
public static class LoomText
{
    private const int Tries = 3;

    public static LoomPrintResult Print(ScriptGraph graph, NodeRegistry registry, LoomPrintOptions? options = null)
    {
        options ??= new LoomPrintOptions();
        if (ScriptGraphReadProblem(graph) is { } problem)
            throw new ArgumentException("the graph does not read back as a document: " + problem);

        var dropped = new HashSet<string>(StringComparer.Ordinal);
        var retries = new List<string>();
        bool whole = options.Whole;
        for (int attempt = 0; ; attempt++)
        {
            if (attempt >= Tries)
                whole = true;
            LoomUnit unit;
            try
            {
                unit = LoomRaiser.Raise(graph, registry, options.Limits, dropped, whole, options.RefPath);
            }
            catch (Exception ex) when (!whole && ex is InvalidOperationException or InsufficientExecutionStackException)
            {
                retries.Add("the printer gave up: " + ex.Message);
                whole = true;
                continue;
            }
            var text = LoomWriter.Write(unit, options.Width);
            var read = Read(text, registry, options.Limits, out var diagnostics);
            var blame = new HashSet<string>(StringComparer.Ordinal);
            if (read != null && (read.Header != LoomNotes.Clean(graph.Header) || read.Footer != LoomNotes.Clean(graph.Footer)))
                throw new InvalidOperationException("the comments at the top or bottom did not read back");
            if (read != null && LoomCompare.Same(graph, read, blame, out var nodes, out var data, out var flow))
            {
                unit.NodeOrder = nodes;
                unit.DataOrder = data;
                unit.FlowOrder = flow;
                var dropping = whole ? graph.Nodes.Select(n => n.Id).ToList() : dropped.ToList();
                return new LoomPrintResult(LoomWriter.Write(unit, options.Width), unit, dropping, whole, retries);
            }
            if (whole)
                throw new InvalidOperationException("a graph written out whole did not read back: "
                    + (read == null ? "it does not parse" : string.Join(", ", blame.Take(8))));
            retries.Add(read == null
                ? "did not read back: " + string.Join("; ", diagnostics.Take(2))
                : "read back different at " + string.Join(", ", blame.Take(6)));
            int before = dropped.Count;
            if (read == null || blame.Contains(LoomCompare.Everything))
                whole = true;
            else
                dropped.UnionWith(blame);
            if (dropped.Count == before)
                whole = true;
        }
    }

    public static LoomParseResult Parse(string text, NodeRegistry registry, LoomLimits? limits = null)
    {
        limits ??= LoomLimits.Default;
        var result = new LoomParseResult();
        LoomUnit unit;
        try
        {
            unit = LoomParser.Parse(text, limits);
        }
        catch (LoomSyntaxException ex)
        {
            result.Diagnostics.Add(new LoomDiagnostic(ex.Span, ex.Message));
            return result;
        }
        result.Unit = unit;
        result.Refs.AddRange(unit.Items.OfType<LoomRefItem>());
        var lowerer = LoomLowerer.Lower(unit, registry, limits, result.Diagnostics, out var unmatched, out var unplaced);
        result.Graph = lowerer;
        result.Unmatched.AddRange(unmatched);
        result.Unplaced.AddRange(unplaced);
        return result;
    }

    // syntax only, nothing looked up
    public static LoomUnit? ParseSyntax(string text, List<LoomDiagnostic> diagnostics, LoomLimits? limits = null)
    {
        try
        {
            return LoomParser.Parse(text, limits ?? LoomLimits.Default);
        }
        catch (LoomSyntaxException ex)
        {
            diagnostics.Add(new LoomDiagnostic(ex.Span, ex.Message));
            return null;
        }
    }

    public static string Write(LoomUnit unit) => LoomWriter.Write(unit);

    // node id -> the symbol a print names it by, for the nodes a print names
    public static Dictionary<string, string> Names(ScriptGraph graph, NodeRegistry registry, LoomPrintOptions? options = null)
    {
        options ??= new LoomPrintOptions();
        return LoomRaiser.Names(graph, registry, options.Limits, options.RefPath);
    }

    private static ScriptGraph? Read(string text, NodeRegistry registry, LoomLimits limits, out List<LoomDiagnostic> diagnostics)
    {
        diagnostics = new List<LoomDiagnostic>();
        try
        {
            var unit = LoomParser.Parse(text, limits);
            return LoomLowerer.Lower(unit, registry, limits, diagnostics, out _, out _);
        }
        catch (LoomSyntaxException ex)
        {
            diagnostics.Add(new LoomDiagnostic(ex.Span, ex.Message));
            return null;
        }
    }

    private static string? ScriptGraphReadProblem(ScriptGraph graph)
    {
        try
        {
            ScriptGraph.Parse(graph.ToUtf8Json());
            return null;
        }
        catch (GraphFormatException ex)
        {
            return ex.Message;
        }
    }
}
