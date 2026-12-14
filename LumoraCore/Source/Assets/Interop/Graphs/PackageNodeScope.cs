// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Script;

namespace Lumora.Core.Assets.Interop;

// package side = member names, "" is the node itself. our side = node ids from Add and port names -xlinka
internal sealed class PackageNodeScope
{
    private readonly PackageGraphWriter _writer;

    public PackageNode Node { get; }
    public PackageNodeIndex Index { get; }
    public bool Failed { get; private set; }

    public Slot Home => _writer.Home;

    public PackageGraphWriter Writer => _writer;

    public PackageNodeScope(PackageNode node, PackageNodeIndex index, PackageGraphWriter writer)
    {
        Node = node;
        Index = index;
        _writer = writer;
    }

    public string? Arg(int i) => Node.Arg(i);

    public string Add(string type, string? signature = null) => _writer.Add(type, signature);

    // whatever feeds the package input goes into our port, unwired gets the given value if any
    public void In(string theirInput, string ourNode, string ourPort, object? unwired = null)
        => _writer.Input(ourNode, ourPort, Node, Node.Ref(theirInput), unwired);

    public int InList(string theirList, string ourNode, Func<int, string> ports, object? unwired = null)
    {
        var ids = Node.Refs(theirList);
        for (int i = 0; i < ids.Count; i++)
            _writer.Input(ourNode, ports(i), Node, ids[i], unwired);
        return ids.Count;
    }

    public void InAt(string theirList, int entry, string ourNode, string ourPort, object? unwired = null)
    {
        var ids = Node.Refs(theirList);
        _writer.Input(ourNode, ourPort, Node, entry < ids.Count ? ids[entry] : null, unwired);
    }

    // another package node's input into our port, for a node that reads through one beside it
    public void InFrom(PackageNode other, string theirInput, string ourNode, string ourPort, object? unwired = null)
        => _writer.Input(ourNode, ourPort, other, other.Ref(theirInput), unwired);

    // whatever an id held by any package node member leads to goes into our port, an input read through a
    // neighbouring
    // node, list entries included
    public void InRef(PackageNode from, string? id, string ourNode, string ourPort, object? unwired = null)
        => _writer.Input(ourNode, ourPort, from, id, unwired);

    public void ExitFrom(PackageNode other, string theirCall, string ourNode, string ourExit)
        => _writer.Exit(ourNode, ourExit, other, other.Ref(theirCall));

    public void OutFrom(string theirOutput, PackageNode other, string otherInput)
        => _writer.Output(Node, theirOutput, new PackageGraphWriter.Through(other, otherInput));

    public void Out(string theirOutput, string ourNode, string ourPort)
        => _writer.Output(Node, theirOutput, new PackageGraphWriter.Port(ourNode, ourPort));

    // retain the generic type so stored channels keep their numeric encoding - xlinka
    public void OutConstant(string theirOutput, object? raw)
        => _writer.Output(Node, theirOutput, new PackageGraphWriter.Constant(raw,
            raw is Persistence.DataTreeNode && Node.Args.Count == 1 ? Node.Args[0] : null));

    public void OutWorld(string theirOutput, IWorldElement? element) => _writer.Output(Node, theirOutput, new PackageGraphWriter.WorldObject(element));

    public void OutThrough(string theirOutput, string theirInput)
        => _writer.Output(Node, theirOutput, new PackageGraphWriter.Through(Node, theirInput));

    public void Op(string theirOperation, string ourNode, string ourIn = "in")
        => _writer.Operation(Node, theirOperation, new PackageGraphWriter.FlowIn(ourNode, ourIn));

    // flow into the operation goes straight on to wherever the call leads
    public void OpThrough(string theirOperation, string theirCall)
        => _writer.Operation(Node, theirOperation, new PackageGraphWriter.CallThrough(Node, theirCall));

    public void Exit(string theirCall, string ourNode, string ourExit) => _writer.Exit(ourNode, ourExit, Node, Node.Ref(theirCall));

    public void Wire(string fromNode, string fromPort, string toNode, string toPort) => _writer.Wire(fromNode, fromPort, toNode, toPort);

    public void Flow(string fromNode, string fromExit, string toNode, string toIn = "in") => _writer.Flow(fromNode, fromExit, toNode, toIn);

    // value on our port = number, bool, text, number list, or a package constant's stored data
    public void Set(string ourNode, string port, object value)
    {
        if (PackageGraphWriter.ToValue(value, null) is { } converted)
            _writer.Set(ourNode, port, converted);
    }

    public void Bind(string ourNode, string port, IWorldElement element, string type) => _writer.Bind(ourNode, port, element, type);

    public bool Wired(string theirInput) => Node.Ref(theirInput) != null;

    // true if the input leads through sources, globals or variables to something the package already lost, so it
    // reached nothing there either
    public bool Lost(string theirInput)
    {
        string? id = Node.Ref(theirInput);
        for (int i = 0; i < 16 && id != null; i++)
        {
            if (!Index.TryNode(id, out var node, out _))
                return !Index.Holds(id);
            id = node.Class switch
            {
                "GlobalReference" => node.Ref("Reference"),
                "ElementSource" or "SlotSource" or "ReferenceSource" or "ObjectValueSource" or "ValueSource" => node.Ref("Source"),
                "ReferenceAsVariable" => node.Ref("Reference"),
                "FieldAsVariable" => node.Ref("Field"),
                "ObjectRelay" or "ValueRelay" => node.Ref("Input"),
                _ => null,
            };
            if (id == null)
                return false;
        }
        return false;
    }

    public void OpEnds(string theirOperation) => _writer.Operation(Node, theirOperation, new PackageGraphWriter.Ends());

    public bool Unset(string theirInput)
    {
        string? id = Node.Ref(theirInput);
        for (int i = 0; i < 16 && id != null; i++)
        {
            if (!Index.TryNode(id, out var node, out _))
                return false;
            switch (node.Class)
            {
                case "GlobalReference":
                    id = node.Ref("Reference");
                    break;
                case "ElementSource" or "SlotSource" or "ReferenceSource" or "ObjectValueSource" or "ValueSource":
                    id = node.Ref("Source");
                    break;
                case "ObjectRelay" or "ValueRelay":
                    id = node.Ref("Input");
                    break;
                default:
                    return false;
            }
        }
        return id == null;
    }

    // true if anything reads the output, "" for the node itself, else by name, "List[i]" for a list output entry
    public bool IsRead(string theirOutput)
    {
        if (theirOutput.Length == 0)
            return Index.Read.Contains(Node.Id);
        string name = theirOutput;
        int entry = -1;
        int open = theirOutput.IndexOf('[');
        if (open > 0 && theirOutput.EndsWith(']'))
        {
            name = theirOutput[..open];
            entry = int.Parse(theirOutput[(open + 1)..^1], System.Globalization.CultureInfo.InvariantCulture);
        }
        if (Node.Data.TryGetNode(name) is not Persistence.DataTreeDictionary member)
            return false;
        if (entry < 0)
            return (member.TryGetNode("ID") as Persistence.DataTreeValue)?.Value is string id && Index.Read.Contains(id);
        return member.TryGetNode("Data") is Persistence.DataTreeList list && entry < list.Count
            && ((list[entry] as Persistence.DataTreeDictionary)?.TryGetNode("ID") as Persistence.DataTreeValue)?.Value is string itemId
            && Index.Read.Contains(itemId);
    }

    // package node an input reads from through any relays, null for a world object or nothing
    public PackageNode? Feeder(string theirInput)
    {
        string? id = Node.Ref(theirInput);
        for (int depth = 0; depth < 32 && id != null; depth++)
        {
            if (!Index.TryNode(id, out var node, out _))
                return null;
            if (!node.Class.StartsWith("ValueRelay", StringComparison.Ordinal) && !node.Class.StartsWith("ObjectRelay", StringComparison.Ordinal)
                && !node.Class.StartsWith("ContinuouslyChanging", StringComparison.Ordinal))
                return node;
            id = node.Ref("Input");
        }
        return null;
    }

    // world object a member points at, directly or through a global reference node
    public IWorldElement? WorldOf(string member)
    {
        string? id = Node.Ref(member);
        if (Index.TryNode(id, out var node, out _))
            return node.Class.StartsWith("GlobalReference", StringComparison.Ordinal)
                ? Index.World(node.Ref("Reference")) ?? PackageNodeTable.InGraphHolder(this, node.Ref("Reference")) : null;
        return Index.World(id);
    }

    public PackageNode? Helper(string? cls = null) => Index.Helper(Node, cls);

    public void Fail(string why)
    {
        if (!Failed)
            _writer.Problem(why);
        Failed = true;
    }

    public void Problem(string why) => _writer.Problem(why);
}
