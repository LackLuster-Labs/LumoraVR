// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ReferenceProxySource : Component, IProxySource
{
    public readonly SyncRef<IWorldElement> Target;
    public readonly SyncRef<Slot> GrabArea = new();

    // every row source per world, so anything pointing at a member can find its row
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, System.Collections.Generic.HashSet<ReferenceProxySource>> InWorld = new();

    public ReferenceProxySource()
    {
        Target = new SyncRef<IWorldElement>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (World == null)
            return;
        var sources = InWorld.GetValue(World, static _ => new());
        lock (sources)
            sources.Add(this);
    }

    public override void OnDestroy()
    {
        if (World != null && InWorld.TryGetValue(World, out var sources))
        {
            lock (sources)
                sources.Remove(this);
        }
        base.OnDestroy();
    }

    // line anchor on the elements row, left edge halfway down
    // false when no row shows it or its scrolled out of the panel
    public static bool TryRowPoint(World? world, IWorldElement element, out float3 point)
    {
        point = default;
        if (world == null || element == null || !InWorld.TryGetValue(world, out var sources))
            return false;
        lock (sources)
        {
            foreach (var source in sources)
            {
                if (ReferenceEquals(source.Target.Target, element) && source.TryRowPoint(out point))
                    return true;
            }
        }
        return false;
    }

    public static void RowsOf(World? world, IWorldElement element, System.Collections.Generic.List<ReferenceProxySource> into)
    {
        if (world == null || element == null || !InWorld.TryGetValue(world, out var sources))
            return;
        lock (sources)
        {
            foreach (var source in sources)
            {
                if (!source.IsDestroyed && ReferenceEquals(source.Target.Target, element))
                    into.Add(source);
            }
        }
    }

    public bool TryRowPoint(out float3 point)
    {
        point = default;
        if (IsDestroyed || Slot is not { IsActive: true } row || row.GetComponent<RectTransform>() is not { } rect
            || row.GetComponentInParents<Canvas>() is not { } canvas)
            return false;
        var area = rect.LocalComputeRect;
        var at = new float2(area.x, area.Center.y) + canvas.ScrollOffsetOf(row);
        if (canvas.Slot.GetComponent<RectTransform>() is { } whole && !whole.LocalComputeRect.Contains(at))
            return false;
        point = canvas.Slot.LocalPointToGlobal(canvas.CanvasToLocal(at));
        return true;
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || World == null || !ContainsPoint(GrabArea.Target, spawnPoint))
            return null;
        return ReferenceProxy.Spawn(World, target, spawnPoint);
    }

    // only the dedicated reference grip pulls. a field, checkbox, expander or tab above a row source must never turn
    // a stray squeeze into a card
    internal static bool ContainsPoint(Slot? area, in float3 worldPoint)
    {
        var rect = area?.GetComponent<RectTransform>();
        var canvas = area?.GetComponentInParents<Canvas>();
        if (rect == null || canvas == null || !area!.IsActive) return false;
        var local = canvas.Slot.GlobalPointToLocal(worldPoint);
        var point = canvas.LocalToCanvas(local);
        return rect.LocalComputeRect.Contains(canvas.CanvasPointToLocal(area, in point));
    }

    // button path, spawns the card just off the pressed point toward the pressers head
    [SyncMethod]
    public void OnPullPressed(Button button, UIInteractionContext context)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || World == null)
            return;
        var head = World.LocalUser?.Root?.HeadSlot;
        float3 point = context.WorldPoint;
        float3 offset = head != null && (head.GlobalPosition - point).LengthSquared > 1e-6f
            ? (head.GlobalPosition - point).Normalized * 0.25f
            : float3.Up * 0.1f;
        ReferenceProxy.Spawn(World, target, point + offset);
    }
}
