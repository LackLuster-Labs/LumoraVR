// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class UIGrabSpawner : GrabSpawnerBase, IGripSource, ICustomInspectorUI
{
    // copy faces like the panel, not the template
    public readonly Sync<bool> FaceLikePanel;

    public UIGrabSpawner()
    {
        FaceLikePanel = new Sync<bool>(this, true);
    }

    public IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint)
    {
        if (grabber == null)
            return null;

        // worn dispenser whose copies land on the wearer, the wearer's machine makes it and this hand takes it after. hand back
        // something it can't hold or the grip falls through to whatever's behind the panel
        if (AsksWearer)
        {
            grabber.RequestDispense(this);
            return Asked.Instance;
        }

        // pull point is where the pointer hit the panel, so the copy appears under the cursor and the grab keeps it
        // there, no snap to the hand
        return Spawn(in spawnPoint, Facing(), overridePose: true);
    }

    // the wearer's machine. the asking hand's holder already sits where its pointer hit the panel
    internal override void DispenseFor(Grabber grabber)
    {
        if (!MakesForWearer || grabber == null || grabber.IsDestroyed || grabber.Slot?.FindChild("Holder") is not { IsDestroyed: false } holder)
            return;
        var at = holder.GlobalPosition;
        Spawn(in at, Facing(), overridePose: true, carrySeal: true);
    }

    private floatQ Facing() => FaceLikePanel.Value && Slot != null && !Slot.IsDestroyed
        ? Slot.GlobalRotation
        : Template.Target?.GlobalRotation ?? floatQ.Identity;

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Template, Template.Target?.SlotName.Value is { } template ? template : GrabLocale.None);
        int max = MaxInstances.Value;
        InspectorStats.AddRow(ui, GrabLocale.LiveCopies, max > 0 ? $"{LiveInstances} / {max}" : LiveInstances.ToString());
        InspectorStats.AddRow(ui, GrabLocale.State, DescribeBlock() ?? GrabLocale.Ready);
    }

    private sealed class Asked : IGrabbable
    {
        public static readonly Asked Instance = new();

        public bool IsGrabbed => false;
        public bool Scalable => false;
        public bool Droppable => false;
        public bool HandGrabOnly => false;
        public int GrabPriority => 0;
        public Grabber? Grabber => null;
        public bool CanBeStolen => false;
        public int InteractionTargetPriority => 0;

        event Action<IGrabbable>? IGrabbable.OnLocalGrabbed { add { } remove { } }
        event Action<IGrabbable>? IGrabbable.OnLocalReleased { add { } remove { } }

        public bool CanGrab(Grabber grabber) => false;
        public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false) => this;
        public void Release(Grabber grabber, bool suppressEvents = false) { }
        public InteractionDescription GetInteractionDescription(InteractionBeam laser) => default;
    }
}
