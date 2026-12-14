// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;

namespace Lumora.Core.Components.Interaction;

// this save filter is not a security boundary; tools and inspectors can clear it
// mid-grab saves would persist hand-relative placement
// restore the prior Persistent flag and reassert on load because that flag itself is not saved - xlinka
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public class GrabSaveBlock : GrabEventBehaviour, ICustomInspectorUI
{
    // skip world saves while carried
    public readonly Sync<bool> BlockWhileHeld;

    // skip world saves always, carried or not
    public readonly Sync<bool> BlockWorldSave;

    public readonly Sync<bool> BlockInventorySave;

    private bool _suppressed;
    private bool _restoreValue = true;
    private bool _hookedSlot;
    private bool _writeFailureLogged;

    public GrabSaveBlock()
    {
        BlockWhileHeld = new Sync<bool>(this, true);
        BlockWorldSave = new Sync<bool>(this, false);
        BlockInventorySave = new Sync<bool>(this, true);
    }

    public static bool BlocksInventorySave(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsDestroyed; current = current.Parent)
        {
            foreach (var block in current.GetComponents<GrabSaveBlock>())
            {
                if (!block.IsDestroyed && block.Enabled.Value && block.BlockInventorySave.Value)
                    return true;
            }
        }
        return false;
    }

    public bool IsSuppressing => _suppressed;

    public override void OnStart()
    {
        base.OnStart();
        var slot = Slot;
        if (slot != null && !_hookedSlot)
        {
            slot.PersistentChanged += OnSlotPersistentChanged;
            _hookedSlot = true;
        }
        BlockWhileHeld.OnValueChange += _ => Apply();
        BlockWorldSave.OnValueChange += _ => Apply();
        Apply();
    }

    public override void OnDestroy()
    {
        var slot = Slot;
        if (_hookedSlot && slot != null)
            slot.PersistentChanged -= OnSlotPersistentChanged;
        _hookedSlot = false;
        Restore();
        base.OnDestroy();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        Apply();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Apply();
    }

    protected override void OnGrabbed(Grabbable carrier) => Apply();

    protected override void OnReleased(Grabbable carrier) => Apply();

    private bool ShouldSuppress
    {
        get
        {
            if (IsDestroyed || !Enabled.Value)
                return false;
            if (BlockWorldSave.Value)
                return true;
            return BlockWhileHeld.Value && IsHeldLocally;
        }
    }

    private void Apply()
    {
        if (ShouldSuppress)
            Suppress();
        else
            Restore();
    }

    private void Suppress()
    {
        var slot = Slot;
        if (_suppressed || slot == null || slot.IsDestroyed)
            return;
        // protected slots are forced saveable, fighting it is a write the next MarkProtected undoes
        if (slot.ForcedPersistent)
            return;

        _restoreValue = slot.Persistent.Value;
        _suppressed = true;
        if (_restoreValue)
            Write(slot, false);
    }

    private void Restore()
    {
        var slot = Slot;
        if (!_suppressed)
            return;
        _suppressed = false;
        if (slot == null || slot.IsDestroyed || slot.ForcedPersistent)
            return;
        if (slot.Persistent.Value != _restoreValue)
            Write(slot, _restoreValue);
    }

    // holding doesnt grant this write, a grab passes through the grab surface and this isnt on it
    // a refusal is normal in foreign content, reported once and dropped, never thrown into a release
    private void Write(Slot slot, bool value)
    {
        try
        {
            slot.Persistent.Value = value;
        }
        catch (Exception ex)
        {
            if (_writeFailureLogged)
                return;
            _writeFailureLogged = true;
            Logging.Logger.Warn($"GrabSaveBlock on {ParentHierarchyToString()} could not set Persistent: {ex.Message}");
        }
    }

    // only reacts to the flag coming back ON so re-clearing it can't loop through here
    private void OnSlotPersistentChanged(Slot slot)
    {
        if (slot == null || !slot.Persistent.Value || !_suppressed)
            return;
        // turned back on while suppressed, restore to true later and clear it again now
        _restoreValue = true;
        Write(slot, false);
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var slot = Slot;
        var state = slot == null || slot.IsDestroyed
            ? GrabLocale.NoSlot
            : slot.ForcedPersistent ? GrabLocale.ProtectedSlot
            : slot.Persistent.Value ? GrabLocale.InSaves : GrabLocale.OutOfSaves;
        InspectorStats.AddRow(ui, GrabLocale.SlotRow, state);
        InspectorStats.AddRow(ui, GrabLocale.Reason,
            !_suppressed ? GrabLocale.NotBlocking : BlockWorldSave.Value ? GrabLocale.Always : GrabLocale.Held);
        InspectorStats.AddRow(ui, GrabLocale.Inventory, BlockInventorySave.Value ? GrabLocale.Refused : GrabLocale.Allowed);
        InspectorStats.AddRow(ui, GrabLocale.Carrier, Carrier?.Slot?.SlotName.Value is { } carrier ? carrier : GrabLocale.None);
    }
}
