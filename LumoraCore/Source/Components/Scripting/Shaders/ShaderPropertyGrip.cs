// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// Resolve at pull time so renamed or rebuilt shader properties cannot leave stale references.
[ComponentCategory("Hidden")]
public sealed class ShaderPropertyGrip : Component, IProxySource
{
    public ScriptGraphNode? Node { get; set; }

    // only a pull that starts inside this area takes the property, null takes one from anywhere on the slot
    public Slot? Area { get; set; }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (World == null || (Area != null && !ReferenceProxySource.ContainsPoint(Area, spawnPoint)))
            return null;
        return ShaderPropertyLinks.ParamOf(Node) is { } param ? ReferenceProxy.Spawn(World, param, spawnPoint) : null;
    }
}
