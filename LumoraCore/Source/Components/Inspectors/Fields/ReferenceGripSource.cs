// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

[ComponentCategory("Utility/Inspectors")]
public class ReferenceGripSource : Component, IGripSource
{
    public readonly SyncRef<IWorldElement> Target;
    public readonly SyncRef<Slot> GrabArea = new();
    private Canvas? _maskedCanvas;
    private readonly System.Collections.Generic.HashSet<Slot> _maskedParts = new();
    private readonly System.Collections.Generic.HashSet<Slot> _wantedParts = new();

    // every row source per world, so anything pointing at a member can find its row
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<World, System.Collections.Generic.HashSet<ReferenceGripSource>> InWorld = new();

    public ReferenceGripSource()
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
        RefreshLocalRowAccess();
    }

    public override void OnStart()
    {
        base.OnStart();
        RefreshLocalRowAccess();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        RefreshLocalRowAccess();
    }

    internal void RefreshLocalRowAccess()
    {
        var node = Slot?.Parent;
        var panel = node is { IsDestroyed: false } ? node.GetComponentInParents<SceneInspectorPanel>() : null;
        bool hierarchyRow = node is { IsDestroyed: false } && node.SlotName.Value == "Node"
            && Slot!.SlotName.Value == "Row" && panel != null;
        var canvas = hierarchyRow ? node!.GetComponentInParents<Canvas>() : null;
        bool denied = canvas != null && (Target.Target is not Slot shown || InspectorAccessView.Hides(shown, World?.LocalUser, panel));
        if (!ReferenceEquals(_maskedCanvas, canvas))
            ReleaseRowMask();
        _wantedParts.Clear();
        if (denied && canvas != null)
        {
            _maskedCanvas = canvas;
            if (Target.Target is not Slot target || GrabArea.Target == null || HasDeniedParent(target, panel!))
                _wantedParts.Add(node!);
            else
            {
                // leave the boundary name selectable so consent has somewhere to be asked for - xlinka
                foreach (var child in Slot!.Children)
                    if (!ReferenceEquals(child, GrabArea.Target))
                        _wantedParts.Add(child);
                if (node!.FindChild("Children", recursive: false) is { } children)
                    _wantedParts.Add(children);
            }
            foreach (var part in _wantedParts)
                if (_maskedParts.Add(part))
                    canvas.SetLocallyExcluded(part, true, this);
        }
        foreach (var part in new System.Collections.Generic.List<Slot>(_maskedParts))
        {
            if (_wantedParts.Contains(part))
                continue;
            if (_maskedCanvas is { IsDestroyed: false } previous)
                previous.SetLocallyExcluded(part, false, this);
            _maskedParts.Remove(part);
        }
    }

    private bool HasDeniedParent(Slot target, SceneInspectorPanel panel)
    {
        for (var at = target; at != null && !ReferenceEquals(at, panel.Root.Target); at = at.Parent)
            if (InspectorAccessView.Hides(at.Parent, World?.LocalUser, panel))
                return true;
        return false;
    }

    private void ReleaseRowMask()
    {
        if (_maskedCanvas is { IsDestroyed: false } canvas)
            foreach (var part in _maskedParts)
                canvas.SetLocallyExcluded(part, false, this);
        _maskedCanvas = null;
        _maskedParts.Clear();
        _wantedParts.Clear();
    }

    public override void OnDestroy()
    {
        ReleaseRowMask();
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

    public static void RowsOf(World? world, IWorldElement element, System.Collections.Generic.List<ReferenceGripSource> into)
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
            || row.GetComponentInParents<Canvas>() is not { } canvas || canvas.IsLocallyExcluded(row))
            return false;
        var area = rect.ArrangedRect;
        var at = new float2(area.x, area.Center.y) + canvas.ScrollOffsetOf(row);
        if (canvas.Slot.GetComponent<RectTransform>() is { } whole && !whole.ArrangedRect.Contains(at))
            return false;
        point = canvas.Slot.LocalPointToGlobal(canvas.CanvasToLocal(at));
        return true;
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || World == null || !ContainsPoint(GrabArea.Target, spawnPoint)
            || InspectorAccessView.Refuses(target, InspectorAccessView.Actor(World)))
            return null;
        return ReferenceGrip.Spawn(World, target, spawnPoint);
    }

    // only the dedicated reference grip pulls. a field, checkbox, expander or tab above a row source must never turn
    // a stray squeeze into a card
    internal static bool ContainsPoint(Slot? area, in float3 worldPoint)
    {
        var rect = area?.GetComponent<RectTransform>();
        var canvas = area?.GetComponentInParents<Canvas>();
        if (rect == null || canvas == null || !area!.IsActive || canvas.IsLocallyExcluded(area)) return false;
        var local = canvas.Slot.GlobalPointToLocal(worldPoint);
        var point = canvas.LocalToCanvas(local);
        return rect.ArrangedRect.Contains(canvas.CanvasPointToLocal(area, in point));
    }

    [SyncMethod]
    public void OnPullPressed(Button button, UIInteractionContext context)
    {
        var target = Target.Target;
        if (target == null || target.IsDestroyed || World == null)
            return;
        if (InspectorAccessView.Refuses(target, InspectorAccessView.Actor(World, context.Actor)))
            return;
        var head = World.LocalUser?.Root?.HeadSlot;
        float3 point = context.WorldPoint;
        float3 offset = head != null && (head.GlobalPosition - point).LengthSquared > 1e-6f
            ? (head.GlobalPosition - point).Normalized * 0.25f
            : float3.Up * 0.1f;
        ReferenceGrip.Spawn(World, target, point + offset);
    }
}
