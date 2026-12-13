// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// one handle, several tool heads. the handle is what gets held and equipped, presses, the beam and the tip all go to
// the tool at Index. an index past the end clamps, an empty entry or the handle itself leaves it doing nothing
[ComponentCategory("Interaction/Tools")]
public sealed class ToolSelector : ToolItem
{
    public readonly Sync<int> Index = new();
    public readonly SyncRefList<ToolItem> Tools = new();

    // the head told it was equipped, kept so a switch while held unequips the right one
    private ToolItem? _held;
    private Tool? _heldBy;
    // a list that leads back round to this handle would recurse forever without it
    private bool _inside;

    public ToolItem? Current
    {
        get
        {
            int count = Tools.Count;
            if (count == 0)
                return null;
            var tool = Tools[System.Math.Clamp(Index.Value, 0, count - 1)];
            return tool is { IsDestroyed: false } && !ReferenceEquals(tool, this) ? tool : null;
        }
    }

    private ToolItem? Enter()
    {
        if (_inside)
            return null;
        var tool = Current;
        if (tool != null)
            _inside = true;
        return tool;
    }

    public override bool UsesLaser
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.UsesLaser;
            try { return tool.UsesLaser; } finally { _inside = false; }
        }
    }

    public override bool UsesLaserGrip
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.UsesLaserGrip;
            try { return tool.UsesLaserGrip; } finally { _inside = false; }
        }
    }

    public override bool BlocksPrimaryWhenTouching
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.BlocksPrimaryWhenTouching;
            try { return tool.BlocksPrimaryWhenTouching; } finally { _inside = false; }
        }
    }

    public override bool UsesSecondary
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.UsesSecondary;
            try { return tool.UsesSecondary; } finally { _inside = false; }
        }
    }

    public override bool CanUseWhenHolding
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.CanUseWhenHolding;
            try { return tool.CanUseWhenHolding; } finally { _inside = false; }
        }
    }

    public override bool IsInUse
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.IsInUse;
            try { return tool.IsInUse; } finally { _inside = false; }
        }
    }

    public override bool HasTipReference
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.HasTipReference;
            try { return tool.HasTipReference; } finally { _inside = false; }
        }
    }

    // the head's tip in this slot's space, it sits wherever the handle carries it
    public override float3 LocalTip
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.LocalTip;
            try { return Slot.GlobalPointToLocal(tool.Slot.LocalPointToGlobal(tool.LocalTip)); } finally { _inside = false; }
        }
    }

    public override float3 TipForward
    {
        get
        {
            var tool = Enter();
            if (tool == null)
                return base.TipForward;
            try { return tool.TipForward; } finally { _inside = false; }
        }
    }

    public override bool AllowsEquip(User? user)
    {
        if (!base.AllowsEquip(user))
            return false;
        var tool = Enter();
        if (tool == null)
            return true;
        try { return tool.AllowsEquip(user); } finally { _inside = false; }
    }

    public override bool UpdateTool(float primaryStrength, float2 secondaryAxis)
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.UpdateTool(primaryStrength, secondaryAxis); } finally { _inside = false; }
    }

    public override bool IsInteractionTarget(Slot target)
    {
        var tool = Enter();
        if (tool == null)
            return base.IsInteractionTarget(target);
        try { return tool.IsInteractionTarget(target); } finally { _inside = false; }
    }

    public override bool IsMovingTarget(Slot target)
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.IsMovingTarget(target); } finally { _inside = false; }
    }

    public override float3? OverrideTargetPoint(float3 origin, float3 direction)
    {
        var tool = Enter();
        if (tool == null)
            return null;
        try { return tool.OverrideTargetPoint(origin, direction); } finally { _inside = false; }
    }

    public override bool OnPrimaryPress()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnPrimaryPress(); } finally { _inside = false; }
    }

    public override bool OnPrimaryHold()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnPrimaryHold(); } finally { _inside = false; }
    }

    public override bool OnPrimaryRelease()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnPrimaryRelease(); } finally { _inside = false; }
    }

    public override bool OnSecondaryPress()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnSecondaryPress(); } finally { _inside = false; }
    }

    public override bool OnSecondaryHold()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnSecondaryHold(); } finally { _inside = false; }
    }

    public override bool OnSecondaryRelease()
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnSecondaryRelease(); } finally { _inside = false; }
    }

    public override bool OnGrabbing(bool isLaserGrab)
    {
        var tool = Enter();
        if (tool == null)
            return false;
        try { return tool.OnGrabbing(isLaserGrab); } finally { _inside = false; }
    }

    public override IEnumerable<IGrabbable>? GrabCompanions(Grabber grabber, IGrabbable grabbed)
    {
        var tool = Enter();
        if (tool == null)
            return null;
        try { return tool.GrabCompanions(grabber, grabbed); } finally { _inside = false; }
    }

    public override void OnEquipped()
    {
        base.OnEquipped();
        TakeHead();
    }

    public override void OnUnequipped()
    {
        DropHead();
        base.OnUnequipped();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // a list entry pointed somewhere else doesn't count as a change of this component
        Tools.OnChanged += _ => Recheck();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        Recheck();
    }

    // a graph switching heads while it's held, only the machine whose hand holds it hands the hand over
    private void Recheck()
    {
        if (IsDestroyed || _inside)
            return;
        if (ActiveTool is { IsDestroyed: false } hand && hand.Slot is { IsUnderLocalUser: true } && !ReferenceEquals(_held, Current))
        {
            DropHead();
            TakeHead();
        }
    }

    public override void OnDestroy()
    {
        DropHead();
        base.OnDestroy();
    }

    private void TakeHead()
    {
        if (_inside || ActiveTool is not { IsDestroyed: false } hand)
            return;
        // a handle as a head would hand itself round in circles
        var tool = Current;
        if (tool == null || tool is ToolSelector)
            return;
        _held = tool;
        _heldBy = hand;
        tool.SetActiveTool(hand);
        tool.OnEquipped();
    }

    private void DropHead()
    {
        var tool = _held;
        var hand = _heldBy;
        _held = null;
        _heldBy = null;
        if (tool == null || tool.IsDestroyed)
            return;
        tool.OnUnequipped();
        // another hand may have taken the head on its own since, that one keeps it
        if (hand != null && ReferenceEquals(tool.ActiveTool, hand))
            tool.SetActiveTool(null);
    }
}
