// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Components.Magnets;

namespace Lumora.Core.Components.Interaction;

// waits two updates, a magnet resolves one update after release, same-update order is a fucking coin toss
// a socketed object is left alone outright -xlinka
[ComponentCategory("Interaction/Grabbables")]
public class GrabParenter : GrabEventBehaviour, ICustomInspectorUI
{
    // empty = world root
    public readonly SyncRef<Slot> NewParent;

    // leave it alone when something already claimed it on release
    public readonly Sync<bool> ParentUnderReceiver;

    public readonly Sync<bool> KeepGlobalTransform;

    // empty = the carrier's own slot
    public readonly SyncRef<Slot> Target;

    private Slot? _releaseParent;
    private Lumora.Core.Localization.LocaleText _lastOutcome = GrabLocale.Idle;

    public GrabParenter()
    {
        NewParent = new SyncRef<Slot>(this);
        ParentUnderReceiver = new Sync<bool>(this, true);
        KeepGlobalTransform = new Sync<bool>(this, true);
        Target = new SyncRef<Slot>(this);
    }

    public Slot? MovedSlot
    {
        get
        {
            var explicitTarget = Target.Target;
            if (explicitTarget != null && !explicitTarget.IsDestroyed)
                return explicitTarget;
            return Carrier?.Slot ?? Slot;
        }
    }

    protected override void OnReleased(Grabbable carrier)
    {
        // release already put it back under its restore parent, so this is where it sits if nothing else moves it
        _releaseParent = MovedSlot?.Parent;
        RunInUpdates(2, ResolveParenting);
    }

    private void ResolveParenting()
    {
        if (IsDestroyed || !Enabled.Value)
            return;

        var moved = MovedSlot;
        if (moved == null || moved.IsDestroyed)
            return;

        // re-grabbed, the next release runs its own resolve
        if (Carrier?.IsGrabbed == true)
        {
            _lastOutcome = GrabLocale.Regrabbed;
            return;
        }

        if (MagnetHelper.IsSocketed(moved))
        {
            _lastOutcome = GrabLocale.LeftInSocket;
            return;
        }

        if (ParentUnderReceiver.Value && !ReferenceEquals(moved.Parent, _releaseParent))
        {
            _lastOutcome = GrabLocale.LeftUnder(moved.Parent?.SlotName.Value ?? GrabLocale.World.Resolve());
            return;
        }

        var parent = NewParent.Target;
        if (parent == null || parent.IsDestroyed)
            parent = World?.RootSlot;
        if (parent == null)
            return;

        if (ReferenceEquals(moved.Parent, parent))
        {
            _lastOutcome = GrabLocale.AlreadyThere;
            return;
        }

        if (!ReparentGuard.CanReparent(moved, parent))
        {
            _lastOutcome = GrabLocale.Blocked;
            return;
        }

        var undo = SlotTransformUndoBatch.Begin(moved, UndoLocale.File(moved.SlotName.Value));
        moved.SetParent(parent, KeepGlobalTransform.Value);
        InspectorUndo.Record(this, undo?.Commit());
        _lastOutcome = GrabLocale.FiledUnder(parent.SlotName.Value);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, GrabLocale.Moves, MovedSlot?.SlotName.Value is { } moved ? moved : GrabLocale.Nothing);
        InspectorStats.AddRow(ui, GrabLocale.FilesUnder, NewParent.Target?.SlotName.Value is { } under ? under : GrabLocale.WorldRoot);
        InspectorStats.AddRow(ui, GrabLocale.LastRelease, _lastOutcome);
    }
}
