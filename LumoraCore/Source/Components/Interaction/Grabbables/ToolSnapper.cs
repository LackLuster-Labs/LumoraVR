// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// needs a collider on its slot or a child, a release finds drop targets by a sphere overlap around the hand
// equip deferred one beat, the grab event fires before the hand records its pickup and equipping there leaves a tool
// held and docked at once -xlinka
[ComponentCategory("Interaction/Grabbables")]
public class ToolSnapper : Component, IGrabbableReceiver, IReparentBlock, ICustomInspectorUI
{
    // empty uses this slot
    public readonly SyncRef<Slot> SnapPoint;

    // in this slots own scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SnapRadius;

    // empty takes any tool
    public readonly SyncFieldList<string> AcceptTags;

    // taking the tool out equips it into that hand, not held
    public readonly Sync<bool> EquipOnGrab;

    // snap the tool exactly onto the snap point, not where it landed
    public readonly Sync<bool> SnapPose;

    // read CurrentTool for the live value
    public readonly SyncRef<ToolItem> Holstered;

    private Grabbable? _watched;
    private ToolItem? _watchedTool;

    public ToolSnapper()
    {
        SnapPoint = new SyncRef<Slot>(this);
        SnapRadius = new Sync<float>(this, 0.2f);
        AcceptTags = new SyncFieldList<string>(this);
        EquipOnGrab = new Sync<bool>(this, true);
        SnapPose = new Sync<bool>(this, true);
        Holstered = new SyncRef<ToolItem>(this);
    }

    public Slot? Rest
    {
        get
        {
            var point = SnapPoint.Target;
            return point != null && !point.IsDestroyed ? point : Slot;
        }
    }

    // SnapRadius in world units
    public float WorldRadius => Rest?.LocalScaleToGlobal(System.Math.Max(0f, SnapRadius.Value)) ?? 0f;

    // only valid while the tool is parked here, removal raises no event
    public ToolItem? CurrentTool
    {
        get
        {
            var stored = Holstered.Target;
            if (stored != null && !stored.IsDestroyed && IsParkedHere(stored))
                return stored;
            return FindParkedTool();
        }
    }

    public bool Occupied => CurrentTool != null;

    public override void OnUpdate(float delta)
    {
        // polled, a tool can leave with no event (destroyed, reparented, a peers grab arrives as a hierarchy change)
        var tool = CurrentTool;
        var grabbable = tool?.Slot?.GetComponent<Grabbable>();
        if (ReferenceEquals(grabbable, _watched))
            return;

        if (_watched != null)
            _watched.OnLocalGrabbed -= OnToolTaken;
        _watched = grabbable;
        _watchedTool = tool;
        if (_watched != null)
            _watched.OnLocalGrabbed += OnToolTaken;
    }

    public override void OnDestroy()
    {
        if (_watched != null)
            _watched.OnLocalGrabbed -= OnToolTaken;
        _watched = null;
        _watchedTool = null;
        base.OnDestroy();
    }

    // RECEIVING
    public float? GetReceiveDistance(IGrabbable grabbable, Grabber grabber)
    {
        if (IsDestroyed || !Enabled.Value)
            return null;
        var rest = Rest;
        if (rest == null || rest.IsDestroyed)
            return null;

        var tool = ResolveTool(grabbable);
        if (tool == null || !Accepts(tool))
            return null;

        // one tool per holster, the one already in keeps the spot
        var current = CurrentTool;
        if (current != null && !ReferenceEquals(current, tool))
            return null;

        var toolSlot = tool.Slot;
        if (toolSlot == null || toolSlot.IsDestroyed)
            return null;

        float radius = WorldRadius;
        float distance = float3.Distance(toolSlot.GlobalPosition, rest.GlobalPosition);
        return distance <= radius ? distance : null;
    }

    public void Receive(IGrabbable grabbable, Grabber grabber)
    {
        var tool = ResolveTool(grabbable);
        var rest = Rest;
        var toolSlot = tool?.Slot;
        if (tool == null || rest == null || rest.IsDestroyed || toolSlot == null || toolSlot.IsDestroyed)
            return;
        if (ReferenceEquals(toolSlot, rest) || rest.IsDescendantOf(toolSlot))
            return;

        // inside the hands release, a throw here takes the rest of that release with it. refused writes are ordinary
        // occupancy also reads the children so a failed write leaves the holster correct
        try
        {
            // holster owns the tool's parentage now, this reparent skips the guard because it IS what the guard protects
            if (!ReferenceEquals(toolSlot.Parent, rest))
                toolSlot.SetParent(rest, preserveGlobalTransform: !SnapPose.Value);

            if (SnapPose.Value)
            {
                toolSlot.LocalPosition.Value = float3.Zero;
                toolSlot.LocalRotation.Value = floatQ.Identity;
            }

            Holstered.Target = tool;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"ToolSnapper on {ParentHierarchyToString()} could not take the tool: {ex.Message}");
        }
    }

    // TAKING BACK OUT
    private void OnToolTaken(IGrabbable grabbable)
    {
        if (IsDestroyed || !Enabled.Value || !EquipOnGrab.Value)
            return;
        if (grabbable is not Grabbable carrier)
            return;

        var tool = _watchedTool;
        if (tool == null || tool.IsDestroyed || tool.BlockGripEquip.Value)
            return;

        var hand = carrier.Grabber?.Slot?.GetComponentInParents<HandTool>();
        if (hand == null || hand.IsDestroyed)
            return;

        // only on the taking hands machine, equip changes that users own rig and no other peer may do it
        var owner = hand.Slot?.ActiveUser;
        if (owner == null || !ReferenceEquals(owner, World?.LocalUser))
            return;

        RunSynchronously(() =>
        {
            if (hand.IsDestroyed || tool.IsDestroyed)
                return;
            hand.EquipToolItem(tool);
        });
    }

    // BLOCKING
    // an occupied holster owns its tools parent like a socket, only a grab or an equip takes it out, never a drop
    // target or a tree drag
    public bool AllowsReparent(Slot target, Slot newParent)
    {
        var current = CurrentTool;
        return current == null || !ReferenceEquals(current.Slot, target);
    }

    private bool IsParkedHere(ToolItem tool)
    {
        var rest = Rest;
        var toolSlot = tool?.Slot;
        return rest != null && toolSlot != null && !toolSlot.IsDestroyed
            && ReferenceEquals(toolSlot.Parent, rest);
    }

    private ToolItem? FindParkedTool()
    {
        var rest = Rest;
        if (rest == null || rest.IsDestroyed)
            return null;
        var children = rest.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var tool = children[i].GetComponent<ToolItem>();
            if (tool != null && !tool.IsDestroyed)
                return tool;
        }
        return null;
    }

    private static ToolItem? ResolveTool(IGrabbable? grabbable)
    {
        var slot = (grabbable as Component)?.Slot;
        if (slot == null || slot.IsDestroyed)
            return null;
        return slot.GetComponent<ToolItem>() ?? slot.GetComponentInChildren<ToolItem>(includeSelf: false);
    }

    // tags come off the tools Magnet when it has one so holsters and magnet sockets share the same tags
    // no magnet, fall back to the equip name, the only other label it has
    private bool Accepts(ToolItem tool)
    {
        if (AcceptTags.Count == 0)
            return true;

        var magnet = tool.Slot?.GetComponent<Magnet>();
        foreach (var wanted in AcceptTags)
        {
            if (string.IsNullOrEmpty(wanted))
                continue;
            if (string.Equals(tool.EquipName.Value, wanted, StringComparison.Ordinal))
                return true;
            if (magnet == null)
                continue;
            foreach (var tag in magnet.Tags)
            {
                if (string.Equals(tag, wanted, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var tool = CurrentTool;
        InspectorStats.AddRow(ui, GrabLocale.Holding, tool?.Slot?.SlotName.Value is { } holding ? holding : GrabLocale.Empty);
        InspectorStats.AddRow(ui, GrabLocale.Reach, GrabLocale.WorldMetres(WorldRadius));
        InspectorStats.AddRow(ui, GrabLocale.Accepts, AcceptTags.Count == 0 ? GrabLocale.AnyTool : GrabLocale.Tags(AcceptTags.Count));
        InspectorStats.AddRow(ui, GrabLocale.OnGrab, EquipOnGrab.Value ? GrabLocale.EquipsToHand : GrabLocale.Carried);
    }
}
