// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Script;

namespace Lumora.Shading;

// One graph revision. Pick chains in graph order so walking up to the other end of the board
// doesn't give Vulkan another set of shaders to compile.
public sealed class ShaderPreviewSet
{
    private const int MaxChain = 8;
    private readonly ScriptGraph _graph;
    private readonly NodeRegistry _registry;
    private readonly Dictionary<string, List<ShaderNodeEntry>> _chains = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ShaderProgram> _programs = new(StringComparer.Ordinal);

    public ShaderPreviewSet(ScriptGraph graph, NodeRegistry registry)
    {
        _graph = graph;
        _registry = registry;
        var entries = new ShaderBuild(graph, registry).Resolve();
        var nodes = new Dictionary<string, ShaderNodeEntry>(StringComparer.Ordinal);
        var splits = new HashSet<string>(StringComparer.Ordinal);
        var curves = new HashSet<ShaderNodeEntry>();
        foreach (var entry in entries)
        {
            var outputs = entry.Overload.Outputs;
            if (outputs.Count > 1)
                splits.Add(entry.Id);
            if (outputs.Count != 1 || !ShaderTypes.TryFrom(outputs[0].Type, out var type) || type == ShaderType.Texture)
                continue;
            nodes.Add(entry.Id, entry);
            if (ShaderPreview.IsNumeric(type))
                curves.Add(entry);
        }

        // Preview split channels separately. Keeping extra channels live through a merge
        // changed the rounding enough to flip sign() at zero in Shader Gallery.
        var previous = new Dictionary<ShaderNodeEntry, ShaderNodeEntry>();
        var used = new HashSet<ShaderNodeEntry>();
        foreach (var node in nodes.Values)
        {
            if (node.Wires.Count > 1 && node.Wires.Values.Any(w => splits.Contains(w.Node)))
                continue;
            foreach (var input in node.Overload.Inputs)
            {
                if (!node.Wires.TryGetValue(input.Name, out var wire) || !nodes.TryGetValue(wire.Node, out var parent)
                    || curves.Contains(node) != curves.Contains(parent) || !used.Add(parent))
                    continue;
                previous.Add(node, parent);
                break;
            }
        }

        foreach (var end in nodes.Values)
        {
            if (used.Contains(end))
                continue;
            var chain = new List<ShaderNodeEntry>();
            for (var node = end; node != null; node = previous.GetValueOrDefault(node))
            {
                chain.Add(node);
                if (chain.Count < MaxChain && previous.ContainsKey(node))
                    continue;
                if (chain.Count > 1)
                {
                    chain.Reverse();
                    foreach (var member in chain)
                        _chains.Add(member.Id, chain);
                }
                chain = new List<ShaderNodeEntry>();
            }
        }
    }

    public ShaderProgram Get(string id)
    {
        if (_programs.TryGetValue(id, out var ready))
            return ready;
        if (_chains.TryGetValue(id, out var chain))
        {
            var shader = new ShaderBuild(_graph, _registry).CompilePreview(chain[^1].Id, null, chain);
            bool shared = shader.Succeeded;
            for (int i = 0; i < chain.Count; i++)
            {
                var node = chain[i];
                _chains.Remove(node.Id);
                if (shared)
                    _programs[node.Id] = new ShaderProgram(shader.Source, shader.Uniforms, shader.Idle,
                        shader.Diagnostics, shader.TextureSamples, shader.Loops, node.Id, node.Overload.Outputs[0].Name, i);
            }
            if (shared)
                return _programs[id];
        }
        // A broken downstream node or a chain over the shader limits mustn't break its inputs.
        return _programs[id] = ShaderGraphCompiler.CompilePreview(_graph, _registry, id);
    }
}
