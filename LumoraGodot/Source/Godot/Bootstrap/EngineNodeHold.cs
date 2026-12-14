// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Source.Godot.Bootstrap;

// pause these nodes while a world frame is parked so input edges never run twice or see half a frame - xlinka
// restore their process modes only if nothing else changed them - xlinka
internal sealed class EngineNodeHold
{
    private readonly List<(Node Node, Node.ProcessModeEnum Mode)> _held = new();

    public bool Holding => _held.Count > 0;

    public void Suspend(IEnumerable<Node?> nodes)
    {
        if (_held.Count > 0)
            return;
        foreach (var node in nodes)
        {
            if (node == null || !GodotObject.IsInstanceValid(node) || node.ProcessMode == Node.ProcessModeEnum.Disabled)
                continue;
            _held.Add((node, node.ProcessMode));
            node.ProcessMode = Node.ProcessModeEnum.Disabled;
        }
    }

    public void Restore()
    {
        if (_held.Count == 0)
            return;
        foreach (var (node, mode) in _held)
        {
            if (GodotObject.IsInstanceValid(node) && node.ProcessMode == Node.ProcessModeEnum.Disabled)
                node.ProcessMode = mode;
        }
        _held.Clear();
    }
}
