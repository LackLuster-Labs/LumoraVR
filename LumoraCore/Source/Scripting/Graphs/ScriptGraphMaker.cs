// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core.Components;
using Lumora.Core.Components.Scripting;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a graph's nodes made a few at a time, then the settings, then the wires, so a converted table's six thousand node
// graph can come in over several frames instead of one. nodes made so far stay out of every group till the last wire is
// in, then they group once the same as a graph made in one go - xlinka
internal sealed class ScriptGraphMaker
{
    private readonly Slot _parent;
    private readonly ScriptGraph _graph;
    private readonly IReadOnlyList<IWorldElement?>? _bindings;
    private readonly ScriptGraphPlacement.Frame _frame;
    private readonly bool _packed;
    private readonly Dictionary<string, ScriptGraphNode> _made = new(StringComparer.Ordinal);
    private readonly List<ScriptGraphNode> _order = new();
    private ScriptNodeGroups? _groups;
    private int _stage;
    private int _at;

    // lay out a copy because loaded graphs are shared
    // arranged bypasses repeated layout even when a large graph still fails the tidy heuristic - xlinka
    public ScriptGraphMaker(Slot parent, ScriptGraph graph, IReadOnlyList<IWorldElement?>? bindings, ScriptGraphPlacement.Frame frame,
        bool packed, bool arranged = false)
    {
        if (!arranged && ScriptGraphLayout.Untidy(graph, GraphLanguage.Script))
        {
            graph = ScriptGraph.Parse(graph.ToUtf8Json());
            ScriptGraphLayout.Arrange(graph, GraphLanguage.Script);
        }
        _parent = parent;
        _graph = graph;
        _bindings = bindings;
        _frame = frame;
        _packed = packed;
    }

    public bool Done => _stage > 3;

    public List<ScriptGraphNode> Nodes => new(_order);

    // works till the ticks are spent, at least one piece a call, and none or less runs it to the end. true once done
    public bool Step(long ticks)
    {
        long start = ticks > 0 ? Stopwatch.GetTimestamp() : 0;
        while (_stage <= 3)
        {
            if (!Next())
            {
                _stage++;
                _at = 0;
                continue;
            }
            if (ticks > 0 && Stopwatch.GetTimestamp() - start >= ticks)
                break;
        }
        if (Done)
            Release();
        return Done;
    }

    // the nodes made so far group after all, for a make given up half way
    public void Abandon() => Release();

    private void Release()
    {
        _groups?.Release(_order);
        _groups = null;
    }

    // one piece of the current stage, false when the stage has nothing left
    private bool Next()
    {
        switch (_stage)
        {
            case 0:
                if (_at >= _graph.Nodes.Count)
                    return false;
                MakeNode(_graph.Nodes[_at++]);
                return true;
            case 1:
                if (_at >= _graph.Nodes.Count)
                    return false;
                SetValues(_graph.Nodes[_at++]);
                return true;
            case 2:
                if (_at >= _graph.Data.Count)
                    return false;
                AddData(_graph.Data[_at++]);
                return true;
            case 3:
                if (_at >= _graph.Flow.Count)
                    return false;
                AddFlow(_graph.Flow[_at++]);
                return true;
        }
        return false;
    }

    private void MakeNode(GraphNode graphNode)
    {
        var slot = _parent.AddSlot(graphNode.Type);
        slot.GlobalPosition = _frame.Position + _frame.Rotation * (graphNode.Position * _frame.Scale);
        slot.GlobalRotation = (_frame.Rotation * graphNode.Rotation).Normalized;
        slot.GlobalScale = float3.One * _frame.Scale;
        var node = slot.AttachComponent<ScriptGraphNode>();
        _groups ??= node.World?.ScriptsIfAny?.Groups;
        _groups?.Hold(node);
        node.Packed.Value = _packed;
        node.NodeId.Value = graphNode.Id;
        node.NodeType.Value = graphNode.Type;
        node.Signature.Value = graphNode.Signature ?? string.Empty;
        node.Version.Value = graphNode.Version;
        slot.Name.Value = node.Title;
        ScriptGraphEditing.FitNodeBody(node);
        _made[graphNode.Id] = node;
        _order.Add(node);
    }

    private void SetValues(GraphNode graphNode)
    {
        var node = _made[graphNode.Id];
        if (node.IsDestroyed)
            return;
        var kind = node.Overload?.Definition.Kind;
        // settings that point at another node by id, "var" on Write Value and "fn" on a Return or call
        string? pointer = kind == NodeKind.WriteVariable ? "var" : kind is { } known && FunctionSignature.FollowsFunction(known) ? "fn" : null;
        foreach (var (port, value) in graphNode.Values)
        {
            if (value.Kind == GraphValueKind.Binding)
            {
                var bound = _bindings != null && value.Binding < _bindings.Count ? _bindings[value.Binding] : null;
                if (bound != null)
                    node.SetReference(port, bound);
                else if (ScriptGraphValue.TellsLost(node, port))
                    node.SetValue(port, GraphValue.Null);
            }
            else if (port == pointer && value.Kind == GraphValueKind.String && _made.TryGetValue(value.String!, out var named))
            {
                node.SetReference(port, named);
            }
            else
            {
                node.SetValue(port, value);
            }
        }
    }

    private void AddData(GraphWire wire)
    {
        if (!_made.TryGetValue(wire.FromNode, out var from) || !_made.TryGetValue(wire.ToNode, out var to) || from.IsDestroyed || to.IsDestroyed)
            return;
        var entry = to.Inputs.Add();
        entry.Port.Value = wire.ToPort;
        entry.Node.Target = from;
        entry.NodePort.Value = wire.FromPort;
    }

    private void AddFlow(GraphWire wire)
    {
        if (!_made.TryGetValue(wire.FromNode, out var from) || !_made.TryGetValue(wire.ToNode, out var to) || from.IsDestroyed || to.IsDestroyed)
            return;
        var entry = from.Exits.Add();
        entry.Port.Value = wire.FromPort;
        entry.Node.Target = to;
        entry.NodePort.Value = wire.ToPort;
    }
}
