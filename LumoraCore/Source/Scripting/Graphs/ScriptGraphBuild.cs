// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// Bindings follows binding order; node IDs retain their source and serialization failures - xlinka
public sealed class ScriptGraphBuild
{
    public ScriptGraph Graph { get; }
    public IReadOnlyList<IWorldElement> Bindings { get; }
    public IReadOnlyDictionary<string, ScriptGraphNode> Nodes { get; }
    public IReadOnlyList<(ScriptGraphNode? Node, string Message)> Problems { get; }

    public ScriptGraphBuild(ScriptGraph graph, IReadOnlyList<IWorldElement> bindings, IReadOnlyDictionary<string, ScriptGraphNode> nodes,
        IReadOnlyList<(ScriptGraphNode? Node, string Message)> problems)
    {
        Graph = graph;
        Bindings = bindings;
        Nodes = nodes;
        Problems = problems;
    }
}
