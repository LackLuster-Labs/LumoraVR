// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarForm : Component, IAvatarEquippable
{
    public readonly SyncRef<UserRoot> Owner = new();
    public readonly Sync<bool> IsActive = new();

    public readonly Sync<float3> Scale = new();
    // 1 is a valid authored/calibrated scale, imported package avatars included
    // a new model keeps its unit-conversion transform until IK fits it
    public readonly Sync<bool> HasEquipScale = new();

    // face parts go on once, first time it's worn, and the mark saves with it so a part deleted after that stays
    // deleted -xlinka
    public readonly Sync<bool> FaceSetUp = new();

    // two legs or four, settled once by the studio, import or first equip and kept so equip never guesses again and a
    // wrong guess can be fixed in the studio
    public readonly Sync<AvatarBodyType> BodyType = new();

    public BodyNode Node => BodyNode.Root;
    public int EquipPriority => int.MaxValue;
    public bool IsEquipped => CurrentSocket is { } socket && ReferenceEquals(socket.Equipped.Target, this);

    public UserRoot? Wearer
    {
        get
        {
            var socket = CurrentSocket;
            return socket != null && ReferenceEquals(socket.Equipped.Target, this) ? socket.Slot?.ActiveUserRoot : null;
        }
    }

    public AvatarSocket CurrentSocket
    {
        get
        {
            // equipped, this slot is reparented under AvatarSocket.Slot, so walk parents for it
            var current = Slot?.Parent;
            while (current != null)
            {
                var objSlot = current.GetComponent<AvatarSocket>();
                if (objSlot != null && objSlot.Node.Value == BodyNode.Root)
                    return objSlot;
                current = current.Parent;
            }
            return null!;
        }
    }

    public IEnumerable<BodyNode> ConflictingNodes
    {
        get { yield break; }
    }

    public User AllowedEquipUser { get; private set; } = null!;

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveUserRootChanged += OnActiveUserRootChanged;
        Owner.OnTargetChange += OnOwnerChanged;
    }

    public override void OnInit()
    {
        base.OnInit();
        IsActive.Value = true;
        Scale.Value = float3.One;
    }

    // CLICK-TO-EQUIP
    // re-wired in OnStart since RayTarget.Activated is a plain C# event and fuck all survives a save and reload
    // -xlinka
    private RayTarget _equipTarget = null!;

    public override void OnStart()
    {
        base.OnStart();
        EnsureEquipTarget();
    }

    public void EnsureEquipTarget()
    {
        if (Slot == null || Slot.IsDestroyed || _equipTarget != null)
            return;

        if (Slot.ActiveUserRoot != null)
            return;

        // no hover ball, the laser reaches this target through the body colliders walking up from the hit
        // a 0.5 m ball at the root sits at the feet and eats every bloody grab and point near the avatar -xlinka
        var target = Slot.GetComponent<RayTarget>() ?? Slot.AttachComponent<RayTarget>();
        target.HoverRadius.Value = 0f;
        // beats the root Grabbable for the laser hover so LEFT-click (use/interact) lands here
        // grab is GRIP/right-click and finds the Grabbable by walking parents, unaffected
        target.InteractionPriority.Value = 10;
        target.Activated += OnEquipRayActivated;
        _equipTarget = target;
    }

    private void OnEquipRayActivated(float3 _) => ConfirmEquip();

    // taken off and left standing its an offer again. a machine that first saw it worn never hooked the target
    // target already exists, built by the first machine to see it in the world -xlinka
    private void OnActiveUserRootChanged(Slot _)
    {
        if (_equipTarget != null || Slot == null || Slot.IsDestroyed || Slot.ActiveUserRoot != null)
            return;
        if (Slot.GetComponent<RayTarget>() != null)
            EnsureEquipTarget();
    }

    private void OnOwnerChanged(SyncRef<UserRoot> owner)
    {
        if (owner.Target == null)
            return;
        World?.RunSynchronously(() =>
        {
            if (!IsDestroyed && Owner.Target != null && Slot is { IsDestroyed: false } avatar)
                Gizmos.GizmoHelper.DismissWithin(avatar);
        });
    }

    private void ConfirmEquip()
    {
        var avatar = Slot;
        if (avatar == null || avatar.IsDestroyed)
            return;

        if (IsEquipped || avatar.ActiveUserRoot != null || EquipBlock.Blocks(avatar))
            return;

        var userRootSlot = World?.LocalUser?.Root?.Slot;
        var menu = UI.ContextMenuSystem.Of(userRootSlot);
        if (userRootSlot == null || menu == null)
        {
            TryEquip();
            return;
        }

        // activation keeps firing while the laser sits on the avatar and re-opening rebuilds the whole menu visual
        // every fucking frame
        if (menu.IsShown)
            return;

        // anchor to the menus owner hand, camera freeze, mouse aim and opening-press guard all key off context.Side
        // desktop right hand, VR the hand whose laser is on the avatar. wrong hand and the menu edge-closes on mouse
        // move
        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        var ctx = new UI.ContextMenuContext { Target = avatar };
        foreach (var hand in OwnParts.Components<HandTool>(userRootSlot))
        {
            bool isOwner = vr
                ? (hand.Laser != null && ReferenceEquals(hand.Laser.CurrentRayTarget, _equipTarget))
                : hand.Side.Value == Chirality.Right;
            if (!isOwner)
                continue;
            ctx.Pointer = hand.Laser?.Slot;
            ctx.Side = hand.Side.Value;
            break;
        }

        menu.OpenConfirm(AvatarLocale.EquipQuestion.Resolve(), AvatarLocale.Equip.Resolve(), new[] { 0.14f, 0.30f, 0.18f, 0.92f }, TryEquip, ctx,
            UI.RingColour.EquipAvatar, "avatar");
    }

    private void TryEquip()
    {
        var avatar = Slot;
        if (avatar == null || avatar.IsDestroyed)
            return;

        var userRoot = World?.LocalUser?.Root;
        if (userRoot == null)
        {
            Logging.Logger.Warn("AvatarForm: no local user root to equip onto");
            return;
        }
        var manager = userRoot.GetRegisteredComponent<AvatarEquipManager>()
                      ?? OwnParts.Component<AvatarEquipManager>(userRoot.Slot)
                      ?? userRoot.Slot.AttachComponent<AvatarEquipManager>();
        if (manager.UserRoot.Target == null)
            manager.UserRoot.Target = userRoot;
        manager.EquipAvatar(avatar, byHand: true);
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveUserRootChanged -= OnActiveUserRootChanged;
        if (_equipTarget != null && !_equipTarget.IsDestroyed)
            _equipTarget.Activated -= OnEquipRayActivated;
        _equipTarget = null!;
        base.OnDestroy();
    }

    public void Equip(AvatarSocket slot)
    {
        if (slot == null || slot.Slot == null) return;

        Slot.SetParent(slot.Slot);
        Slot.LocalPosition.Value = float3.Zero;
        Slot.LocalRotation.Value = floatQ.Identity;
        // restore package scale even at One. older saves lack the flag so still recognize non-unit calibration
        var sc = Scale.Value;
        bool calibrated = HasEquipScale.Value || System.MathF.Abs(sc.x - 1f) > 1e-5f
                       || System.MathF.Abs(sc.y - 1f) > 1e-5f
                       || System.MathF.Abs(sc.z - 1f) > 1e-5f;
        if (calibrated)
            Slot.LocalScale.Value = sc;

        Owner.Target = slot.Slot.ActiveUserRoot;
        Slot.ActiveSelf.Value = true;
        IsActive.Value = true;
    }

    public void SetEquipScale(float3 scale)
    {
        Scale.Value = scale;
        HasEquipScale.Value = true;
    }

    public void Unequip()
    {
        Owner.Target = null!;
        IsActive.Value = false;
    }

    public void AllowEquip(User user)
    {
        if (AllowedEquipUser != null && user != AllowedEquipUser)
            throw new System.InvalidOperationException("This belongs to someone else already");
        AllowedEquipUser = user;
    }
}
