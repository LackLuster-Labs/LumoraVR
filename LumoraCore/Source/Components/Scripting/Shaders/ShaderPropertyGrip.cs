// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Scripting;

// resolved at pull time so a renamed or rebuilt shader property cant leave a stale reference
[ComponentCategory("Hidden")]
public sealed class ShaderPropertyGrip : Component, IGripSource
{
    public ScriptGraphNode? Node { get; set; }

    // only a pull that starts inside this area takes the property, null takes one from anywhere on the slot
    public Slot? Area { get; set; }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (World == null || (Area != null && !ReferenceGripSource.ContainsPoint(Area, spawnPoint)))
            return null;
        return ShaderPropertyLinks.ParamOf(Node) is { } param ? ReferenceGrip.Spawn(World, param, spawnPoint) : null;
    }
}
