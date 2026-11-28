// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// Method cards create Call Method nodes. They are not reference rows and cannot anchor reference lines.
[ComponentCategory("Utility/Inspectors")]
public class MethodProxySource : Component, IProxySource
{
    public readonly SyncRef<Component> Target;
    public readonly Sync<string> Method;
    public readonly SyncRef<Slot> GrabArea = new();

    public MethodProxySource()
    {
        Target = new SyncRef<Component>(this);
        Method = new Sync<string>(this, "");
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (!ReferenceProxySource.ContainsPoint(GrabArea.Target, spawnPoint))
            return null;
        return Pull(spawnPoint);
    }

    public IGrabbable? Pull(in float3 point)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || World == null || string.IsNullOrEmpty(Method.Value))
            return null;
        return ReferenceProxy.Spawn(World, target, point, Method.Value);
    }

    // button path, the card lands just off the pressed point toward the pressers head like a field chips does
    [SyncMethod]
    public void OnPullPressed(Button button, UIInteractionContext context)
    {
        if (World == null)
            return;
        var head = World.LocalUser?.Root?.HeadSlot;
        float3 point = context.WorldPoint;
        float3 offset = head != null && (head.GlobalPosition - point).LengthSquared > 1e-6f
            ? (head.GlobalPosition - point).Normalized * 0.25f
            : float3.Up * 0.1f;
        Pull(point + offset);
    }
}
