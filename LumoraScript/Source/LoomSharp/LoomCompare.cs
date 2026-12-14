// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Script.LoomSharp;

// Compare bindings, nodes and wires independent of order. Report affected nodes, or the ordering needed when contents match. - xlinka
internal static class LoomCompare
{
    public const string Everything = "*";

    public static bool Same(ScriptGraph original, ScriptGraph read, HashSet<string> blame, out int[]? nodes, out int[]? data,
        out int[]? flow)
    {
        nodes = data = flow = null;
        if (original.Bindings.Count != read.Bindings.Count)
            blame.Add(Everything);
        else
        {
            for (int i = 0; i < original.Bindings.Count; i++)
            {
                if (original.Bindings[i].Name != read.Bindings[i].Name || original.Bindings[i].Type != read.Bindings[i].Type)
                    blame.Add(Everything);
            }
        }

        var readById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < read.Nodes.Count; i++)
            readById[read.Nodes[i].Id] = i;
        if (read.Nodes.Count != original.Nodes.Count || readById.Count != read.Nodes.Count)
            blame.Add(Everything);
        foreach (var node in original.Nodes)
        {
            if (!readById.TryGetValue(node.Id, out int at))
            {
                blame.Add(node.Id);
                continue;
            }
            if (Key(node) != Key(read.Nodes[at]))
                blame.Add(node.Id);
        }

        var dataOrder = Match(original.Data, read.Data, blame);
        var flowOrder = Match(original.Flow, read.Flow, blame);
        if (blame.Count > 0)
            return false;

        var nodeOrder = new int[original.Nodes.Count];
        for (int i = 0; i < nodeOrder.Length; i++)
            nodeOrder[i] = readById[original.Nodes[i].Id];
        nodes = Identity(nodeOrder) ? null : nodeOrder;
        data = Identity(dataOrder!) ? null : dataOrder;
        flow = Identity(flowOrder!) ? null : flowOrder;
        return true;
    }

    // for each original wire the position of the same wire in what was read, the first one not yet taken
    private static int[]? Match(List<GraphWire> original, List<GraphWire> read, HashSet<string> blame)
    {
        var queues = new Dictionary<GraphWire, Queue<int>>();
        for (int i = 0; i < read.Count; i++)
        {
            if (!queues.TryGetValue(read[i], out var queue))
                queues[read[i]] = queue = new Queue<int>();
            queue.Enqueue(i);
        }
        var order = new int[original.Count];
        bool whole = true;
        for (int i = 0; i < original.Count; i++)
        {
            var wire = original[i];
            if (queues.TryGetValue(wire, out var queue) && queue.Count > 0)
            {
                order[i] = queue.Dequeue();
                continue;
            }
            blame.Add(wire.FromNode);
            blame.Add(wire.ToNode);
            whole = false;
        }
        foreach (var (wire, queue) in queues)
        {
            if (queue.Count == 0)
                continue;
            blame.Add(wire.FromNode);
            blame.Add(wire.ToNode);
            whole = false;
        }
        return whole && original.Count == read.Count ? order : null;
    }

    private static bool Identity(int[] order)
    {
        for (int i = 0; i < order.Length; i++)
        {
            if (order[i] != i)
                return false;
        }
        return true;
    }

    // what the canonical writer puts out for one node, positions to the bit
    public static string Key(GraphNode node)
    {
        var key = new StringBuilder();
        key.Append(node.Type).Append('\u0001').Append(node.Version).Append('\u0001').Append(node.Signature ?? string.Empty).Append('\u0001');
        key.Append(BitConverter.SingleToInt32Bits(node.Position.x)).Append(',')
            .Append(BitConverter.SingleToInt32Bits(node.Position.y)).Append(',')
            .Append(BitConverter.SingleToInt32Bits(node.Position.z)).Append('\u0001');
        if (LoomRaiser.IsSquare(node.Rotation))
            key.Append('I');
        else
            key.Append(BitConverter.SingleToInt32Bits(node.Rotation.x)).Append(',')
                .Append(BitConverter.SingleToInt32Bits(node.Rotation.y)).Append(',')
                .Append(BitConverter.SingleToInt32Bits(node.Rotation.z)).Append(',')
                .Append(BitConverter.SingleToInt32Bits(node.Rotation.w));
        var keys = new List<string>(node.Values.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (var name in keys)
            key.Append('\u0001').Append(name).Append('=').Append(node.Values[name].ToJson());
        // comments have to come back on the same node, a name the text gave it doesnt have to
        key.Append('\u0002').Append(LoomNotes.Clean(node.Note)).Append('\u0002').Append(LoomNotes.CleanEnd(node.EndNote));
        return key.ToString();
    }
}
