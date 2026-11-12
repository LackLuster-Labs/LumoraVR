// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Script;

public sealed class GraphNode
{
    public const int MaxIdLength = 64;

    public string Id { get; }
    public string Type { get; }
    public int Version { get; set; } = 1;
    public string? Signature { get; set; }
    public float3 Position { get; set; }
    // in the graph's frame. identity rotation isn't written
    public floatQ Rotation { get; set; } = floatQ.Identity;
    public Dictionary<string, GraphValue> Values { get; } = new(StringComparer.Ordinal);

    // editor extras the text form reads and writes, never in the canonical form so a comment or a name never changes
    // the hash or what compiles. Note is the // lines above the node's statement, EndNote the one at the end of its
    // line, Name the symbol the text called it
    public string? Note { get; set; }
    public string? EndNote { get; set; }
    public string? Name { get; set; }

    public GraphNode(string id, string type)
    {
        if (!IsValidId(id))
            throw new ArgumentException($"'{id}' is not a usable node id");
        Id = id;
        Type = type;
    }

    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength)
            return false;
        foreach (char c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-')
                return false;
        }
        return true;
    }

    public override string ToString() => $"{Id} ({Type})";
}
