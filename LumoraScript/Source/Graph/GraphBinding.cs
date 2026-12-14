// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// host fills this slot with a world object. the graph only names the slot, never a RefID, so duplicate, save and load
// remap it like any reference
public sealed class GraphBinding
{
    public string Name { get; }
    public string Type { get; }

    public GraphBinding(string name, string type)
    {
        Name = name;
        Type = type;
    }
}
