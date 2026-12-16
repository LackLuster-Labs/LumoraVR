// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Tools")]
public abstract class ToolItem : Component
{
    private static readonly float[] EquipMenuColor = { 0.30f, 0.22f, 0.12f, 0.92f };
    public readonly SyncRef<Slot> TipReference = new();
    public readonly Sync<bool> BlockGripEquip = new();
    public readonly Sync<bool> BlockRemoteEquip = new();
    public readonly Sync<string> EquipName = new();
    public readonly SyncRef<Tool> OverrideActiveTool = new();

    // equipped = equip link is set (EquipToolItem wires both ways). NOT a parent walk, a merely HELD tool is under
    // the hand too (grabber holder)
    // a parent walk reads grabbed as equipped and locks it out of every equip route ffs -xlinka
    public Tool? ActiveTool => OverrideActiveTool.Target;

    public bool IsEquipped => ActiveTool != null;

    public float3 Tip => Slot.LocalPointToGlobal(LocalTip);

    public virtual Slot? HeldVisual => null;

    // world space. docked tools aim down local -Z like the beam and holder, DefaultLocalTip is Backward * 0.075 on
    // every laser tool, so TipReference's Backward is forward here not its Forward
    // confusing as hell, dont flip it - xlinka
    public virtual float3 TipForward => TipReference.Target?.Backward ?? Slot.Backward;

    public virtual bool HasTipReference => UsesLaser;

    public virtual float3 LocalTip
    {
        get
        {
            if (TipReference.Target == null)
            {
                return DefaultLocalTip;
            }

            if (ReferenceEquals(TipReference.Target.Parent, Slot))
            {
                return TipReference.Target.LocalPosition.Value;
            }

            return Slot.GlobalPointToLocal(TipReference.Target.GlobalPosition);
        }
    }

    protected virtual float3 DefaultLocalTip => float3.Zero;

    public virtual float3 InteractionOrigin => ActiveTool?.Laser?.RayOrigin ?? Tip;

    public virtual float3 InteractionDirection => ActiveTool?.Laser?.RayDirection ?? TipForward;

    public virtual bool UsesLaser => false;

    public virtual bool UsesLaserGrip => false;

    public virtual bool BlocksPrimaryWhenTouching => true;

    public virtual bool UsesSecondary => true;

    public virtual bool CanUseWhenHolding => false;

    public virtual bool IsInUse => ActiveTool?.PrimaryHeld == true;

    public virtual bool AllowsEquip(User? user) => OnRoleList(user);

    // the roles own tool list by type name, no list = any tool. every override ands this in
    protected bool OnRoleList(User? user) => World?.DataModelPermissions?.AllowsTool(user, GetType().Name) != false;

    public override void OnAwake()
    {
        base.OnAwake();
        OverrideActiveTool.CheckRemoteSets((user, _, _) => AllowsEquip(user));
    }

    public override void OnAttach()
    {
        base.OnAttach();
        // BlockWhenWorn doubles as the equipped guard, an equipped tool sits under the user root same as a worn avatar -xlinka
        var grabbable = Slot.GetComponent<Grabbable>() ?? Slot.AttachComponent<Grabbable>();
        grabbable.BlockWhenWorn.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        // restore Activated handlers on every start because events are not saved
        // only the creator adds RayTarget and other peers wait for it to arrive - xlinka
        if (!HookRayTarget())
            Slot.OnComponentAdded += OnPartArrived;
        RecheckColliders();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.OnComponentAdded -= OnPartArrived;
        RecheckColliders();
        base.OnDestroy();
    }

    // the tool or anything under it, its colliders stay off the character layer
    internal static bool Carries(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsRootSlot; current = current.Parent)
        {
            if (current.GetComponent<ToolItem>() is { IsDestroyed: false })
                return true;
        }
        return false;
    }

    // a collider that came before this tool, or a saved one, took the character layer. both look again - xlinka
    private void RecheckColliders()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;
        foreach (var collider in Slot.GetComponentsInChildren<Collider>())
        {
            collider.MarkChangeDirty();
            RigidBody.Above(collider.Slot)?.MarkCollidersDirty();
        }
    }

    private RayTarget? _hookedTarget;

    private bool HookRayTarget()
    {
        var target = Slot.GetComponent<RayTarget>();
        if (target == null && IsMintedHere)
        {
            target = Slot.AttachComponent<RayTarget>();
            target.HoverRadius.Value = 0.025f;
        }
        if (target == null)
            return false;
        if (ReferenceEquals(target, _hookedTarget))
            return true;
        if (IsMintedHere)
        {
            // saved tools can carry a forced 0.15, repair exactly that. other radii, 0 for collider-only included,
            // stay as set -xlinka
            if (target.HoverRadius.Value == 0.15f && target.HoverRadius.IsWriteAllowedQuietly())
                target.HoverRadius.Value = 0.025f;
            if (target.InteractionPriority.Value < 10)
                target.InteractionPriority.Value = 10;
        }
        _hookedTarget = target;
        target.Activated += _ => ConfirmEquip();
        return true;
    }

    private void OnPartArrived(Slot slot, Component component)
    {
        if (component is RayTarget && !IsDestroyed && HookRayTarget())
            Slot.OnComponentAdded -= OnPartArrived;
    }

    private void ConfirmEquip()
    {
        if (IsEquipped || BlockRemoteEquip.Value || IsDestroyed)
            return;
        // held items equip through the held-object menu not touch, the equip code has to release the grab or the
        // grabber points at a docked slot -xlinka
        if (Slot.GetComponent<Grabbable>()?.IsGrabbed == true)
            return;

        var userRootSlot = World?.LocalUser?.Root?.Slot;
        if (userRootSlot == null)
            return;

        if (!AllowsEquip(World?.LocalUser))
        {
            ToolNotice.Refused(World, EquipName.Value);
            return;
        }

        // owner hand = right on desktop (holds the menu), pointing hand in VR. same as the avatar equip confirm, the
        // wrong hand means no camera freeze and the menu edge-closes -xlinka
        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        var rayTarget = Slot.GetComponent<RayTarget>();
        HandTool? owner = null;
        foreach (var hand in OwnParts.Components<HandTool>(userRootSlot))
        {
            bool isOwner = vr
                ? (hand.Laser != null && ReferenceEquals(hand.Laser.CurrentRayTarget, rayTarget))
                : hand.Side.Value == Input.Chirality.Right;
            if (!isOwner)
                continue;
            owner = hand;
            break;
        }
        if (owner == null)
            return;

        var menu = UI.ContextMenuSystem.Of(userRootSlot);
        if (menu == null)
        {
            owner.EquipToolItem(this);
            return;
        }
        if (menu.IsShown)
            return;

        string name = string.IsNullOrWhiteSpace(EquipName.Value) ? Slot.SlotName.Value ?? "Tool" : EquipName.Value;
        var ctx = new UI.ContextMenuContext { Target = Slot, Pointer = owner.Laser?.Slot, Side = owner.Side.Value };
        var hand2 = owner;
        menu.OpenConfirm(InteractionLocale.EquipQuestion(name).Resolve(), InteractionLocale.EquipTool.Resolve(), EquipMenuColor, () => hand2.EquipToolItem(this), ctx,
            UI.RingColour.EquipTool, "wrench");
    }

    internal void SetActiveTool(Tool? tool)
    {
        OverrideActiveTool.Target = tool!;
    }

    public virtual bool UpdateTool(float primaryStrength, float2 secondaryAxis)
    {
        return false;
    }

    public virtual bool IsInteractionTarget(Slot target)
    {
        return true;
    }

    public virtual bool IsMovingTarget(Slot target)
    {
        return false;
    }

    public virtual float3? OverrideTargetPoint(float3 origin, float3 direction)
    {
        return null;
    }

    public virtual bool OnPrimaryPress()
    {
        return false;
    }

    public virtual bool OnPrimaryHold()
    {
        return false;
    }

    public virtual bool OnPrimaryRelease()
    {
        return false;
    }

    public virtual bool OnSecondaryPress()
    {
        return false;
    }

    public virtual bool OnSecondaryHold()
    {
        return false;
    }

    public virtual bool OnSecondaryRelease()
    {
        return false;
    }

    public virtual bool OnGrabbing(bool isLaserGrab)
    {
        return false;
    }

    public virtual IEnumerable<IGrabbable>? GrabCompanions(Grabber grabber, IGrabbable grabbed)
    {
        return null;
    }

    public virtual void OnEquipped()
    {
    }

    public virtual void OnUnequipped()
    {
    }
}
