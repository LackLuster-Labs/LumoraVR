// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// path is the browser location, the class name is what a graph calls it. moving a path doesnt rename the node
// Version is only a stamp, a card saved at a newer one than this build has says so. nothing migrates -xlinka
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NodeAttribute : Attribute
{
    public string Path { get; }
    public string Description { get; init; } = string.Empty;

    // comma-separated
    public string Keywords { get; init; } = string.Empty;
    public Capability Capability { get; }
    public int Version { get; init; } = 1;

    // retired: still loads, compiles and runs for saved cards, never offered for a new one -xlinka
    public bool Hidden { get; init; }

    public NodeAttribute(string path, Capability capability = Capability.Core)
    {
        Path = path;
        Capability = capability;
    }
}
