// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// Build writes nothing, every peer runs it to check the graph -xlinka
public static class ScriptGraphPacking
{

    // no positions = the document holds behaviour only so moving a node isnt a new graph for a running script
    // validate off = the caller round trips the graph itself, a check does it on its worker
    public static ScriptGraphBuild Build(NodeBoard board, bool withPositions = true, bool validate = true)
    {
        var problems = new List<(ScriptGraphNode?, string)>();
        var graph = new ScriptGraph();
        var ids = new Dictionary<ScriptGraphNode, string>();
        var byId = new Dictionary<string, ScriptGraphNode>(StringComparer.Ordinal);

        // sorted by id so sibling order or being held doesn't make a different graph
        var nodes = new List<ScriptGraphNode>(board.Nodes);
        var frame = board.Frame!;
        nodes.Sort(static (x, y) =>
        {
            int byName = string.CompareOrdinal(x.NodeId.Value, y.NodeId.Value);
            return byName != 0 ? byName : x.ReferenceID.CompareTo(y.ReferenceID);
        });
        foreach (var node in nodes)
        {
            string id = node.NodeId.Value ?? string.Empty;
            if (!GraphNode.IsValidId(id) || byId.ContainsKey(id))
                id = StandIn(node, byId);
            ids[node] = id;
            byId[id] = node;
            node.RunId = id;
        }

        var bindings = new List<IWorldElement>();
        var bindingTypes = new List<string>();

        foreach (var node in nodes)
        {
            var graphNode = new GraphNode(ids[node], node.NodeType.Value ?? string.Empty)
            {
                Version = node.Version.Value,
                Signature = string.IsNullOrEmpty(node.Signature.Value) ? null : node.Signature.Value,
                Position = !withPositions ? float3.Zero
                    : ReferenceEquals(node.Slot.Parent, frame) ? node.Slot.LocalPosition.Value
                    : frame.GlobalPointToLocal(node.Slot.GlobalPosition),
                Rotation = !withPositions ? floatQ.Identity
                    : ReferenceEquals(node.Slot.Parent, frame) ? node.Slot.LocalRotation.Value
                    : frame.GlobalRotationToLocal(node.Slot.GlobalRotation),
            };
            var overload = node.Resolve(out _);

            foreach (var value in node.Values)
            {
                string port = value.Port.Value ?? string.Empty;
                if (!NodePort.IsValidName(port))
                {
                    problems.Add((node, $"has a setting called '{port}'"));
                    continue;
                }
                if (graphNode.Values.ContainsKey(port))
                {
                    problems.Add((node, $"sets '{port}' twice"));
                    continue;
                }

                if (!value.Reference.Value.IsNull)
                {
                    var target = value.Reference.Target;
                    if (target is ScriptGraphNode named)
                    {
                        if (ids.TryGetValue(named, out var namedId))
                            graphNode.Values[port] = GraphValue.Of(namedId);
                        else
                            problems.Add((node, $"'{port}' points at a node outside this graph"));
                    }
                    else if (target == null || target.IsDestroyed)
                    {
                        problems.Add((node, $"'{port}' is bound to something that is gone"));
                    }
                    else if (TryBind(node, overload, port, target, bindings, bindingTypes, problems, out int index))
                    {
                        graphNode.Values[port] = GraphValue.OfBinding(index);
                    }
                    continue;
                }

                var json = value.Json.Value;
                if (string.IsNullOrEmpty(json))
                    continue;
                try
                {
                    graphNode.Values[port] = GraphValue.ParseJson(json);
                }
                catch (GraphFormatException ex)
                {
                    problems.Add((node, $"'{port}': {ex.Message}"));
                }
            }
            graph.Nodes.Add(graphNode);
        }

        foreach (var node in nodes)
        {
            foreach (var wire in node.Inputs)
            {
                if (wire.Node.Target is not { } from || !ids.TryGetValue(from, out var fromId))
                    continue;
                if (Endpoints(node, wire, problems))
                    graph.Data.Add(new GraphWire(fromId, wire.NodePort.Value, ids[node], wire.Port.Value));
            }
            foreach (var wire in node.Exits)
            {
                if (wire.Node.Target is not { } to || !ids.TryGetValue(to, out var toId))
                    continue;
                if (Endpoints(node, wire, problems))
                    graph.Flow.Add(new GraphWire(ids[node], wire.Port.Value, toId, wire.NodePort.Value));
            }
        }

        for (int i = 0; i < bindings.Count; i++)
            graph.Bindings.Add(new GraphBinding("b" + i, bindingTypes[i]));

        // parse it once so an unpacked graph hits the same limits a loaded one does
        if (validate && FormatProblem(graph) is { } format)
            problems.Add((null, format));

        return new ScriptGraphBuild(graph, bindings, byId, problems);
    }

    // the whole graph out to json and back in, null when it reads back fine. any thread, it only reads the graph
    public static string? FormatProblem(ScriptGraph graph)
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

    // lay out a copy because loaded graphs are shared
    // arranged bypasses repeated layout even when a large graph still fails the tidy heuristic - xlinka
    public static List<ScriptGraphNode> MakeNodes(Slot parent, ScriptGraph graph, IReadOnlyList<IWorldElement?>? bindings,
        ScriptGraphPlacement.Frame frame, bool packed, bool arranged = false)
    {
        if (!arranged && ScriptGraphLayout.Untidy(graph, GraphLanguage.Script))
        {
            graph = ScriptGraph.Parse(graph.ToUtf8Json());
            ScriptGraphLayout.Arrange(graph, GraphLanguage.Script);
        }
        var made = new Dictionary<string, ScriptGraphNode>(StringComparer.Ordinal);
        foreach (var graphNode in graph.Nodes)
        {
            var slot = parent.AddSlot(graphNode.Type);
            slot.GlobalPosition = frame.Position + frame.Rotation * (graphNode.Position * frame.Scale);
            slot.GlobalRotation = (frame.Rotation * graphNode.Rotation).Normalized;
            slot.GlobalScale = float3.One * frame.Scale;
            var node = slot.AttachComponent<ScriptGraphNode>();
            node.Packed.Value = packed;
            node.NodeId.Value = graphNode.Id;
            node.NodeType.Value = graphNode.Type;
            node.Signature.Value = graphNode.Signature ?? string.Empty;
            node.Version.Value = graphNode.Version;
            slot.Name.Value = node.Title;
            ScriptGraphEditing.FitNodeBody(node);
            made[graphNode.Id] = node;
        }

        foreach (var graphNode in graph.Nodes)
        {
            var node = made[graphNode.Id];
            var kind = node.Overload?.Definition.Kind;
            // settings that point at another node by id, "var" on Write Value and "fn" on a Return or call
            string? pointer = kind == NodeKind.WriteVariable ? "var" : kind is { } known && FunctionSignature.FollowsFunction(known) ? "fn" : null;
            foreach (var (port, value) in graphNode.Values)
            {
                if (value.Kind == GraphValueKind.Binding)
                {
                    var bound = bindings != null && value.Binding < bindings.Count ? bindings[value.Binding] : null;
                    if (bound != null)
                        node.SetReference(port, bound);
                    else if (ScriptGraphValue.TellsLost(node, port))
                        node.SetValue(port, GraphValue.Null);
                }
                else if (port == pointer && value.Kind == GraphValueKind.String && made.TryGetValue(value.String!, out var named))
                {
                    node.SetReference(port, named);
                }
                else
                {
                    node.SetValue(port, value);
                }
            }
        }

        foreach (var wire in graph.Data)
        {
            if (!made.TryGetValue(wire.FromNode, out var from) || !made.TryGetValue(wire.ToNode, out var to))
                continue;
            var entry = to.Inputs.Add();
            entry.Port.Value = wire.ToPort;
            entry.Node.Target = from;
            entry.NodePort.Value = wire.FromPort;
        }
        foreach (var wire in graph.Flow)
        {
            if (!made.TryGetValue(wire.FromNode, out var from) || !made.TryGetValue(wire.ToNode, out var to))
                continue;
            var entry = from.Exits.Add();
            entry.Port.Value = wire.FromPort;
            entry.Node.Target = to;
            entry.NodePort.Value = wire.ToPort;
        }
        return new List<ScriptGraphNode>(made.Values);
    }

    private static bool TryBind(ScriptGraphNode node, NodeOverload? overload, string port, IWorldElement target,
        List<IWorldElement> bindings, List<string> bindingTypes, List<(ScriptGraphNode?, string)> problems, out int index)
    {
        index = -1;
        if (overload == null)
            return false;
        int input = overload.InputIndex(port);
        ScriptType type;
        if (input >= 0)
            type = overload.Inputs[input].Type;
        else if (port == "source" && overload.Definition.TakesSource)
        {
            type = ScriptTypes.Get(overload.Definition.SourceType);
            // a slot event bound to a component listens on its slot, how cards saved on a component source still open -xlinka
            if (target is Component owner && type.Name == "slot")
                target = owner.Slot;
        }
        else
        {
            problems.Add((node, $"'{port}' is bound, but {node.Title} has no input called that"));
            return false;
        }
        if (!type.IsHandle || type == ScriptTypes.String)
        {
            problems.Add((node, $"'{port}' takes a {type.Name}, which cannot be bound to an object"));
            return false;
        }
        if (!type.ClrType.IsInstanceOfType(target) && !ShaderPropertyFields.Accepts(target, type.ClrType))
        {
            problems.Add((node, $"'{port}' takes {type.Name}; the bound object is a {target.GetType().Name}"));
            return false;
        }

        for (int i = 0; i < bindings.Count; i++)
        {
            if (ReferenceEquals(bindings[i], target) && bindingTypes[i] == type.Name)
            {
                index = i;
                return true;
            }
        }
        bindings.Add(target);
        bindingTypes.Add(type.Name);
        index = bindings.Count - 1;
        return true;
    }

    private static bool Endpoints(ScriptGraphNode node, ScriptGraphWire wire, List<(ScriptGraphNode?, string)> problems)
    {
        if (NodePort.IsValidName(wire.Port.Value) && NodePort.IsValidName(wire.NodePort.Value))
            return true;
        problems.Add((node, $"has a wire on '{wire.Port.Value}' to '{wire.NodePort.Value}', which is not a port name"));
        return false;
    }

    private static string StandIn(ScriptGraphNode node, Dictionary<string, ScriptGraphNode> taken)
    {
        string id = node.FreshId();
        for (int i = 2; taken.ContainsKey(id); i++)
            id = node.FreshId() + "_" + i;
        return id;
    }
}
