// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// never grabbed, a hand records Grabs RETURN VALUE which is the copy. slot needs a collider like any grabbable
// reports not held, not scalable, not receivable. runs on the gripping peer, copy replicates as hierarchy edits -xlinka
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class GrabSpawner : GrabSpawnerBase, IGrabbable, ICustomInspectorUI
{
    // physical hand reach only, never the laser
    public readonly Sync<bool> PhysicalOnly;

    public readonly Sync<int> GrabPriority;

    public readonly Sync<int> InteractionPriority;

    // copy goes in the hand, not at the dispenser, for a shelf you reach into
    public readonly Sync<bool> SpawnAtHand;

    public GrabSpawner()
    {
        PhysicalOnly = new Sync<bool>(this, false);
        GrabPriority = new Sync<int>(this, 0);
        InteractionPriority = new Sync<int>(this, 0);
        SpawnAtHand = new Sync<bool>(this, false);
    }

    // never held, only its copies are
    public bool IsGrabbed => false;
    public bool Scalable => false;
    public bool Droppable => false;
    public bool CanBeStolen => false;
    public Grabber? Grabber => null;

    bool IGrabbable.HandGrabOnly => PhysicalOnly.Value;
    int IGrabbable.GrabPriority => GrabPriority.Value;
    public int InteractionTargetPriority => InteractionPriority.Value;

    // raised on the puller's peer per copy dispensed
    public event Action<IGrabbable>? OnLocalGrabbed;

    // never raised, nothing to let go of
    // empty accessors not a field-like event, a subscriber list nothing ever raises is a leak
    event Action<IGrabbable>? IGrabbable.OnLocalReleased { add { } remove { } }

    public bool CanGrab(Grabber grabber) => grabber != null && CanSpawn;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser)
    {
        bool ready = CanSpawn;
        return new InteractionDescription
        {
            Name = Slot?.SlotName.Value,
            Cursor = ready ? LaserCursor.Grab : LaserCursor.Disabled,
            ForceActivate = false,
        };
    }

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        // returning ourselves is the refusal, the grabber checks the result is in its hand and this never is so the
        // grip ends with nothing recorded
        if (!CanGrab(grabber) || holdSlot == null || holdSlot.IsDestroyed)
            return this;

        // the authority, or the wearer's machine for a dispenser they wear, makes it and hands it to this hand a moment
        // later, nothing held yet
        if (AsksWorld || AsksWearer)
        {
            grabber.RequestDispense(this);
            if (!suppressEvents)
                OnLocalGrabbed?.Invoke(this);
            return this;
        }

        // template's pose unless the copy goes to the hand or the dispenser's own spot
        bool atHand = SpawnAtHand.Value;
        var pose = atHand ? holdSlot : Slot;
        float3 position = pose?.GlobalPosition ?? float3.Zero;
        floatQ rotation = pose?.GlobalRotation ?? floatQ.Identity;

        var spawned = Spawn(in position, in rotation, overridePose: atHand);
        if (spawned == null)
            return this;

        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);

        return spawned.Grab(grabber, holdSlot, suppressEvents);
    }

    // authority side of Grabber.DispenseFrom, copy made as the world and placed in that hand like its own grab
    // the hands holder comes from its own machine, the authority never makes one under another users hand
    // for a dispenser they wear the wearer's machine makes it as theirs, and the hand that asked takes it itself
    internal void DispenseFor(Grabber grabber)
    {
        bool asWorld = MakesAsWorld;
        if (!(asWorld || MakesForWearer) || grabber == null || grabber.IsDestroyed || !CanGrab(grabber))
            return;
        var holder = grabber.Slot?.FindChild("Holder");
        if (holder == null || holder.IsDestroyed)
            return;
        bool atHand = SpawnAtHand.Value;
        var pose = atHand ? holder : Slot;
        float3 position = pose?.GlobalPosition ?? float3.Zero;
        floatQ rotation = pose?.GlobalRotation ?? floatQ.Identity;
        var spawned = Spawn(in position, in rotation, overridePose: atHand);
        if (spawned == null || !asWorld)
            return;
        using (World?.DataModelPermissions?.EnterAuthoredContentScope(this))
            spawned.Grab(grabber, holder, suppressEvents: true);
    }

    // the wearer's machine, serving a hand of someone else's that asked this dispenser for a copy
    internal bool ServesHere(Grabber grabber) => MakesForWearer && !ReferenceEquals(grabber.OwningUser, World?.LocalUser);

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        // deliberately not an error, hands never record the dispenser as held so this only comes from a release-all
        // and throwing here would abort the rest of that release
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Template, Template.Target?.SlotName.Value is { } template ? template : GrabLocale.None);
        int max = MaxInstances.Value;
        InspectorStats.AddRow(ui, GrabLocale.LiveCopies, max > 0 ? $"{LiveInstances} / {max}" : LiveInstances.ToString());
        InspectorStats.AddRow(ui, GrabLocale.GoesTo, SpawnParent.Target?.SlotName.Value is { } goes ? goes : GrabLocale.WorldRoot);
        InspectorStats.AddRow(ui, GrabLocale.State, DescribeBlock() ?? GrabLocale.Ready);
    }
}
