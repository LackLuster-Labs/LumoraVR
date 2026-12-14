// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// drives write local-only, every peer computes bone poses from the replicated body-node transforms
// direct field writes double-send every bone every frame and fight the remote peers computation, shit show -xlinka
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(500)]
public class AvatarPoseDriver : UserRootPart, IAvatarEquippable
{
    public readonly Sync<BodyNode> Node = new();

    // higher = later
    [OldName("EquipOrderPriority_")]
    public readonly Sync<int> EquipPriority_ = new();

    // kept for saved avatars, poses refresh after movement in the component update
    public readonly Sync<bool> RunAfterInputUpdate = new();

    public readonly SyncFieldList<BodyNode> ConflictingNodes_ = new();

    public readonly Sync<bool> IsTracking = new();

    public readonly Sync<bool> SourceIsTracking = new();

    public readonly Sync<bool> SourceIsActive = new();

    // the authored proxy can sit in a different frame from the tracked socket, saved frame changes stay with it and IK
    // reads the tracked rotation back through RotationInOwnFrame - xlinka
    public readonly Sync<floatQ> FrameTurn = new();

    // replicated equip state, drive links below derive from it. a copy starts unworn, not on the original's wearer
    [DontCopy]
    protected readonly SyncRef<AvatarSocket> _objectSlot = null!;
    [DontCopy]
    protected readonly SyncRef<Slot> _source = null!;

    protected readonly FieldDrive<float3> _position = new() { LocalValueOnly = true };
    protected readonly FieldDrive<floatQ> _rotation = new() { LocalValueOnly = true };
    protected readonly FieldDrive<float3> _scale = new() { LocalValueOnly = true };
    protected readonly FieldDrive<bool> _active = new() { LocalValueOnly = true };


    BodyNode IAvatarEquippable.Node => Node.Value;
    public bool IsEquipped => CurrentSocket != null;
    public int EquipPriority => EquipPriority_.Value;
    public AvatarSocket CurrentSocket => (_objectSlot?.Target) ?? null!;
    public IEnumerable<BodyNode> ConflictingNodes => ConflictingNodes_;
    public User AllowedEquipUser { get; private set; } = null!;

    public bool IsEquippedAndActive => IsEquipped && SourceIsActive.Value;

    public bool IsTrackingAndActive => IsTracking.Value && SourceIsActive.Value;

    public bool CanEquip => !Slot.LocalPosition.IsDriven && !Slot.LocalRotation.IsDriven;

    // another drive holds the slot's position or rotation, a socket would move nothing
    internal bool HeldElsewhere
        => Slot != null && (HeldByOther(Slot.LocalPosition.ActiveLink, _position) || HeldByOther(Slot.LocalRotation.ActiveLink, _rotation));

    private static bool HeldByOther(ILinkRef? link, ILinkRef own)
        => link != null && link.IsDriving && !ReferenceEquals(link, own);

    public override void OnInit()
    {
        base.OnInit();
        // BodyNode.NONE might not be enum value 0 so set it explicitly
        Node.Value = BodyNode.NONE;
        FrameTurn.Value = floatQ.Identity;
    }

    public override void OnStart()
    {
        base.OnStart();
        if (UpdateOrder >= -7500 && UpdateOrder < -5000)
            UpdateOrder += 8000;

        EnsureCorrectUpdateOrder();
        RefreshDriveLinks();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // only the owning machine aims the links, other peers get the links as replicated members -xlinka
        RefreshDriveLinks();
    }

    // drive release doesnt go back through the gate, destroy already allowed it
    // a second check refuses the host removing a departed guests body in a Social or Event world, ffs
    public override void OnDestroy()
    {
        using (World?.DataModelPermissions?.EnterSystemBypass())
            ReleaseDriveLinks();
        AllowedEquipUser = null!;
        base.OnDestroy();
    }

    private void EnsureCorrectUpdateOrder(bool updateChildren = true)
    {
        var parent = Slot.Parent;
        while (parent != null)
        {
            var parentNode = parent.GetComponent<AvatarPoseDriver>();
            if (parentNode != null && parentNode != this)
            {
                UpdateOrder = parentNode.UpdateOrder + 10;
                break;
            }
            parent = parent.Parent;
        }

        if (updateChildren)
        {
            foreach (var child in Slot.Children)
            {
                var childNode = child.GetComponent<AvatarPoseDriver>();
                childNode?.EnsureCorrectUpdateOrder(updateChildren: false);
            }
        }
    }

    // only assigns the synced refs, the drive links follow on the machine that owns this
    public void Equip(AvatarSocket slot)
    {
        _objectSlot.Target = slot;
        _source.Target = slot.Slot;
        RefreshDriveLinks();
    }

    // settle outputs here while the wearer still owns this
    // left to the update every machine writes a frame later, after the avatar already left its wearer -xlinka
    public void Unequip()
    {
        _objectSlot.Target = null!;
        _source.Target = null!;
        RefreshDriveLinks();
        SetOutput(IsTracking, false);
        SetOutput(SourceIsTracking, false);
    }

    private void RefreshDriveLinks()
    {
        if (Slot == null || IsDestroyed || !MayAimLinks())
            return;

        // assign only when nothing has a target yet, a link restored from a save or from a peer already points at
        // this field so dont re-write it every frame
        if (_source?.Target != null && _objectSlot?.Target != null)
        {
            if (!_position.HasTarget)
                _position.DriveTarget(Slot.LocalPosition);
            if (!_rotation.HasTarget)
                _rotation.DriveTarget(Slot.LocalRotation);

            var objSlot = _objectSlot.Target;
            if (objSlot.DriveScale.Value)
            {
                if (!_scale.HasTarget)
                    _scale.DriveTarget(Slot.LocalScale);
            }
            else if (_scale.HasTarget)
            {
                _scale.ReleaseLink();
            }

            if (objSlot.DriveActive.Value)
            {
                if (!_active.HasTarget)
                    _active.DriveTarget(Slot.ActiveSelf);
            }
            else if (_active.HasTarget)
            {
                _active.ReleaseLink();
            }
        }
        else
        {
            ReleaseDriveLinks();
        }
    }

    private bool MayAimLinks() => Slot.IsUnderLocalUser || IsMintedHere;

    private void ReleaseDriveLinks()
    {
        if (!MayAimLinks())
            return;
        if (_position.HasTarget)
            _position.ReleaseLink();
        if (_rotation.HasTarget)
            _rotation.ReleaseLink();
        if (_scale.HasTarget)
            _scale.ReleaseLink();
        if (_active.HasTarget)
            _active.ReleaseLink();
    }

    public void AllowEquip(User user)
    {
        if (AllowedEquipUser != null && user != AllowedEquipUser)
        {
            throw new InvalidOperationException("This belongs to someone else already");
        }
        AllowedEquipUser = user;
    }

    // runs on every peer, pose via local-only drives. tracking outputs and links are synced, owner writes only
    // a peer with unresolved equip state writing these would release the owner's links -xlinka
    private void RunUpdate()
    {
        var equippingSlot = CurrentSocket;
        bool mine = MayAimLinks();
        if (_source?.Target != null && equippingSlot != null && !equippingSlot.IsDestroyed)
        {
            if (mine && (!_position.HasTarget || !_rotation.HasTarget))
                RefreshDriveLinks();

            var space = equippingSlot.GetFilteredPose(out var position, out var rotation, out var isTracking);

            if (mine)
            {
                SetOutput(IsTracking, isTracking);
                SetOutput(SourceIsTracking, equippingSlot.IsTracking.Value);
                SetOutput(SourceIsActive, equippingSlot.IsActive.Value);
            }

            // pose is user-root-local. full space conversion, not position + rotation composition, so user scale is respected
            var parent = Slot.Parent;
            if (parent != null)
            {
                _position.SetValue(parent.GlobalPointToLocal(space.LocalPointToGlobal(position)));
                _rotation.SetValue(parent.GlobalRotationToLocal(Turned(space.LocalRotationToGlobal(rotation))));
            }
            else
            {
                _position.SetValue(position);
                _rotation.SetValue(Turned(rotation));
            }

            if (_scale.IsLinkValid)
            {
                _scale.SetValue(equippingSlot.Slot.LocalScale.Value);
            }

            if (_active.IsLinkValid)
            {
                _active.SetValue(equippingSlot.Slot.ActiveSelf.Value);
            }
        }
        else if (mine)
        {
            SetOutput(IsTracking, false);
            SetOutput(SourceIsTracking, false);
            ReleaseDriveLinks();
        }
    }

    private bool Turns => FrameTurn.Value != floatQ.Identity;

    private floatQ Turned(in floatQ rotation) => Turns ? rotation * FrameTurn.Value : rotation;

    // the slot's rotation in our frame. a proxy this writes in a package's frame comes back without that turn,
    // anything else as it stands
    public static floatQ RotationInOwnFrame(Slot slot)
    {
        var rotation = slot.GlobalRotation;
        var driver = slot.GetComponent<AvatarPoseDriver>();
        if (driver == null || !driver.Turns || driver._source?.Target == null || driver.CurrentSocket is not { IsDestroyed: false })
            return rotation;
        return rotation * driver.FrameTurn.Value.Inverse;
    }

    // Sync<bool> writes invalidate sync data even when nothing changed, daft, these flip rarely so only write on change
    private static void SetOutput(Sync<bool> field, bool value)
    {
        if (field.Value != value)
            field.Value = value;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        RunUpdate();
    }

}
