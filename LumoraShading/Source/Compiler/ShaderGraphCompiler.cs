// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Shading;

// Compile received graphs locally; this path exchanges graphs rather than shader text. Generated source still passes through the shader sandbox before GPU use. Safe from any thread. - xlinka
public static class ShaderGraphCompiler
{
    public static ShaderProgram Compile(ScriptGraph graph) => Compile(graph, ShaderNodes.Registry);

    public static ShaderProgram Compile(ScriptGraph graph, NodeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return new ShaderBuild(graph, registry).Compile();
    }

    // one node's output alone, for its card preview. null port is the node's first output
    public static ShaderProgram CompilePreview(ScriptGraph graph, string nodeId, string? port = null)
        => CompilePreview(graph, ShaderNodes.Registry, nodeId, port);

    public static ShaderProgram CompilePreview(ScriptGraph graph, NodeRegistry registry, string nodeId, string? port = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return new ShaderBuild(graph, registry).CompilePreview(nodeId, port);
    }
}
