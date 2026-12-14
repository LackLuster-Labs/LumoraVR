// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Lumora.Script;

// graph.json is the scripts source of truth, nodes, wires, positions, constants, binding slots
// never a RefID or compiled code. each peer compiles its own module from it
public sealed class ScriptGraph
{
    public const string FormatName = "loom.graph/1";

    public List<GraphBinding> Bindings { get; } = new();
    public List<GraphNode> Nodes { get; } = new();
    public List<GraphWire> Flow { get; } = new();
    public List<GraphWire> Data { get; } = new();

    // // lines at the top and bottom of the text form, editor extras like GraphNode.Note
    public string? Header { get; set; }
    public string? Footer { get; set; }

    public static ScriptGraph Parse(string json, GraphLimits? limits = null)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        return GraphReader.Read(bytes, limits ?? GraphLimits.Default);
    }

    public static ScriptGraph Parse(ReadOnlySpan<byte> utf8, GraphLimits? limits = null)
        => GraphReader.Read(utf8, limits ?? GraphLimits.Default);

    public byte[] ToUtf8Json() => GraphWriter.Write(this);

    public string ToJson() => Encoding.UTF8.GetString(ToUtf8Json());

    // SHA-256 of the canonical form, same graph same hash however it was spelled, so a world full of copies compiles once
    public string ComputeHash() => Convert.ToHexString(SHA256.HashData(ToUtf8Json())).ToLowerInvariant();

    public GraphNode? FindNode(string id)
    {
        foreach (var node in Nodes)
        {
            if (node.Id == id)
                return node;
        }
        return null;
    }
}
