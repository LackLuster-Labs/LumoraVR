// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Scripting;
using Lumora.Script;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets.Interop;

internal static class PackageNodeGraphs
{
    public static bool IsNodeType(string encoded) => PackageTypeMap.IsVisualScripting(encoded);

    public static async Task ConvertAsync(Slot root, PackageNodeInput input, IReadOnlyDictionary<string, IWorldElement> byId,
        PackageImportResult result, bool createCloudVariables)
    {
        if (input.Nodes.Count == 0 || root.IsDestroyed)
            return;
        var registry = ScriptEnvironment.Registry;
        var index = new PackageNodeIndex(input, byId, createCloudVariables);
        bool avatar = root.GetComponentsInChildren<Lumora.Core.Components.Avatar.HumanoidRig>().Any(r => r.IsHumanoid);

        foreach (var group in index.Groups)
        {
            if (group.All(Inert))
                continue;
            string? top = CommonAncestor(group.Select(n => n.SlotId), input);
            var home = Home(top, input, root);
            var writer = new PackageGraphWriter(index, registry, home);
            foreach (var node in group.OrderBy(Order).ThenBy(n => n.Id, StringComparer.Ordinal))
            {
                writer.Begin(node);
                var scope = new PackageNodeScope(node, index, writer);
                if (PackageNodeTable.TryGet(node.Class, out var handler))
                {
                    try
                    {
                        handler(scope);
                    }
                    catch (Exception ex)
                    {
                        scope.Fail("could not be converted: " + ex.Message);
                    }
                }
                else
                {
                    scope.Fail("has no counterpart here yet");
                }
                if (scope.Failed)
                    writer.Placeholder(node);
                writer.Done(!scope.Failed);
            }
            writer.Finish();
            result.ScriptNodesConverted += writer.Converted;
            result.ScriptNodesUnconverted += writer.Unconverted.Count;
            foreach (var node in writer.Unconverted)
                result.UnconvertedNodes[node.Class] = result.UnconvertedNodes.GetValueOrDefault(node.Class) + 1;

            if (writer.Graph.Nodes.Count == 0)
            {
                home.Destroy();
                continue;
            }
            ScriptGraphLayout.Arrange(writer.Graph, GraphLanguage.Script);
            // the compile runs on a worker and the loop comes back into the world's update straight from it. a method
            // awaited here would finish inside the update and hand the rest of the loop to whatever context that
            // frame ran under, off the world - xlinka
            CompileResult? compiled = null;
            string? unreadable = null;
            try
            {
                compiled = await ScriptEnvironment.CompileAsync(writer.Graph).ConfigureAwait(false);
                if (ErrorLines(compiled) is { Count: > 0 } lines)
                    ScriptGraphLayout.Arrange(writer.Graph, GraphLanguage.Script, lines);
                // a graph that does not read back throws when its nodes go in and takes the whole import with it, so
                // it stays out and the rest comes in. checked on the worker so the world's update never pays - xlinka
                if (ScriptGraphPacking.FormatProblem(writer.Graph) is { } format)
                {
                    compiled = null;
                    unreadable = format;
                }
            }
            catch (Exception ex)
            {
                unreadable = ex.Message;
            }
            await WorldContext.ToWorld();
            Pack(home, writer, result, compiled, unreadable);
        }
        Logger.Log($"Package import: {result.ScriptsRunning} of {result.ScriptsMade} node graphs became running scripts; "
                 + $"{result.ScriptNodesConverted} nodes converted, {result.ScriptNodesUnconverted} not");
    }

    private static bool Inert(PackageNode node)
        => node.Class.Contains('+') || node.Class is "ValueInput" or "ValueObjectInput" or "RefObjectInput" or "GlobalValue"
            or "GlobalReference" or "ValueDisplay" or "ObjectDisplay" or "ValueRelay" or "ObjectRelay"
            || PackageNodeTable.IsButtonSender(node);

    // stores first so a later write can resolve its target value
    // buttons last so the started receivers already have value sources mapped
    private static int Order(PackageNode node)
        => node.Class is "StoredValue" or "StoredObject" or "DataModelValueFieldStore" or "DataModelObjectFieldStore" or "DataModelObjectRefStore"
            or "DataModelBooleanToggle" ? 0 : PackageNodeTable.IsButtonSender(node) ? 2 : 1;

    // inside the world's update, the compile already done on a worker, nodes go into the world with the cards put
    // away - xlinka
    private static void Pack(Slot home, PackageGraphWriter writer, PackageImportResult result, CompileResult? compiled, string? unreadable)
    {
        var graph = writer.Graph;
        var bindings = writer.Bindings;
        result.ScriptsMade++;
        foreach (var problem in writer.Problems)
            result.ScriptProblems[problem] = result.ScriptProblems.GetValueOrDefault(problem) + 1;

        if (compiled == null)
        {
            Logger.Warn($"Package import: script '{home.Name.Value}' could not be read: {unreadable}");
            return;
        }
        if (home.IsDestroyed)
            return;

        var standing = new IWorldElement?[bindings.Count];
        for (int i = 0; i < standing.Length; i++)
            standing[i] = bindings[i].IsDestroyed ? null : bindings[i];
        ScriptGraphPacking.MakeNodes(home, graph, standing, ScriptGraphPlacement.Above(home, ScriptGraphLayout.Extent(graph, GraphLanguage.Script)), packed: true);

        if (compiled.Success)
        {
            result.ScriptsRunning++;
            return;
        }
        var first = compiled.Errors.FirstOrDefault();
        Logger.Log($"Package import: script '{home.Name.Value}' does not compile yet: {first?.NodeId} {first?.Message}");
    }

    private static Dictionary<string, int>? ErrorLines(CompileResult compiled)
    {
        Dictionary<string, int>? lines = null;
        foreach (var error in compiled.Errors)
        {
            if (error.NodeId == null)
                continue;
            lines ??= new Dictionary<string, int>(StringComparer.Ordinal);
            lines[error.NodeId] = lines.GetValueOrDefault(error.NodeId) + 1;
        }
        return lines;
    }

    // a graph's script goes under the nearest imported package slot, named after the folder its nodes shared
    private static Slot Home(string? top, PackageNodeInput input, Slot root)
    {
        var record = top != null && input.Slots.TryGetValue(top, out var found) ? found : null;
        string name = record?.Name is { Length: > 0 } named ? named : "Script";
        if (record?.Slot is { IsDestroyed: false } kept)
            return kept.AddSlot(name + " Script");
        for (var at = record; at != null; at = at.ParentId != null && input.Slots.TryGetValue(at.ParentId, out var up) ? up : null)
        {
            if (at.Slot is { IsDestroyed: false } survivor)
                return survivor.AddSlot(name);
        }
        return root.AddSlot(name);
    }

    private static string? CommonAncestor(IEnumerable<string> slots, PackageNodeInput input)
    {
        List<string>? common = null;
        foreach (var slot in slots)
        {
            var chain = Chain(slot, input);
            if (common == null)
            {
                common = chain;
                continue;
            }
            int same = 0;
            while (same < common.Count && same < chain.Count && common[same] == chain[same])
                same++;
            common.RemoveRange(same, common.Count - same);
        }
        return common is { Count: > 0 } ? common[^1] : null;
    }

    // root first
    private static List<string> Chain(string slot, PackageNodeInput input)
    {
        var chain = new List<string>();
        for (string? at = slot; at != null && input.Slots.TryGetValue(at, out var record) && chain.Count < 512; at = record.ParentId)
            chain.Add(at);
        chain.Reverse();
        return chain;
    }
}
