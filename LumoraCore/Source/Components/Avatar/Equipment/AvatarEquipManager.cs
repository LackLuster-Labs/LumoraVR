// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using Lumora.Core.Security;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class AvatarEquipManager : UserRootPart
{
    public readonly SyncRef<Slot> CurrentAvatar = new();
    public readonly SyncRef<UserRoot> UserRoot = new();
    public readonly SyncRef<Slot> DefaultAvatarSlot = new();
    public readonly Sync<bool> IsUsingDefaultAvatar = new();

    // supplies default head/hands/view pieces for empty body-node sockets. AvatarAssembler sets itself on user spawn,
    // null disables auto-fill
    [OldName("EmptySlotHandler")]
    public readonly SyncRef<IAvatarSocketFiller> SocketFiller = new();

    private CancellationTokenSource _fillCts = null!;
    private bool _isFillingEmptySlots;

    // name badge text/colour, NameBadgeDriver pushes these into avatar text components
    [OldName("NameTagText")]
    public readonly Sync<string> BadgeText = new();
    [OldName("NameTagColor")]
    public readonly Sync<color> BadgeColor = new();
    [OldName("NameTagOutline")]
    public readonly Sync<color> BadgeOutline = new();

    public readonly Sync<color> BadgeRim = new();

    // built-in nameplate on/off. NameplateManager reads it live and hides when false or when the avatar brings its
    // own NameBadgeDriver
    public readonly Sync<bool> AutoAddNameBadge = new();

    // why the authority removed this users item, shown on this users machine as "serial|kind|worn|owner|name". only
    // the authority writes it
    public readonly Sync<string> ProtectionNotice = new();
    private static int s_noticeSerial;

    // legacy replicated badge, only kept to clean up sessions or saves carrying one, never written -xlinka
    private readonly SyncRef<Slot> _autoNameBadge = new();

    public readonly SyncRefList<Slot> AvailableAvatars;

    public event Action<Slot> OnAvatarChanged = null!;

    public bool IsEquippingManually { get; private set; }

    public Slot? EquippedAvatar
    {
        get
        {
            var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
            var rootSocket = userRoot?.GetRegisteredComponent<AvatarSocket>(s => s.Node.Value == BodyNode.Root && s.HasEquipped);
            return (rootSocket?.Equipped.Target as AvatarForm)?.Slot;
        }
    }

    private Slot? _rigsOf;
    private int _rigsSearchedAt = -1;
    private QuadrupedRig? _quadRig;
    private HumanoidRig? _humanRig;
    private bool _humanFound;

    public Slot? AvatarHead
    {
        get
        {
            var avatar = EquippedAvatar;
            if (avatar == null || avatar.IsDestroyed || !avatar.IsActive)
                return null;
            RigsOf(avatar);
            return _quadRig?.TryGetBone(QuadNode.Head) ?? HumanoidRigOf(avatar)?.TryGetBone(BodyNode.Head);
        }
    }

    internal HumanoidRig? WornHumanoidRig
    {
        get
        {
            var avatar = EquippedAvatar;
            if (avatar == null || avatar.IsDestroyed)
                return null;
            RigsOf(avatar);
            return HumanoidRigOf(avatar);
        }
    }

    private void RigsOf(Slot avatar)
    {
        int structure = Slot.StructureEpoch;
        if (structure == _rigsSearchedAt && ReferenceEquals(avatar, _rigsOf))
            return;
        _rigsOf = avatar;
        _rigsSearchedAt = structure;
        _quadRig = OwnParts.Component<QuadrupedRig>(avatar);
        _humanRig = null;
        _humanFound = false;
    }

    private HumanoidRig? HumanoidRigOf(Slot avatar)
    {
        if (!_humanFound)
        {
            _humanRig = OwnParts.Component<HumanoidRig>(avatar);
            _humanFound = true;
        }
        return _humanRig;
    }

    public AvatarEquipManager()
    {
        AvailableAvatars = new SyncRefList<Slot>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        BadgeColor.Value = color.White;
        BadgeOutline.Value = color.Black;
        BadgeRim.Value = UngrantedRim;
        AutoAddNameBadge.Value = true;
        BadgeText.OnChanged += _ => UpdateBadges();
        BadgeColor.OnChanged += _ => UpdateBadges();
        BadgeOutline.OnChanged += _ => UpdateBadges();
        // the host keeps these off the record it proved, see PushDisplayName
        BadgeText.MarkHostKept();
        BadgeColor.MarkHostKept();
        BadgeRim.MarkHostKept();
        ProtectionNotice.MarkHostOnly();
        ProtectionNotice.OnChanged += ShowProtectionNotice;
        Logger.Debug($"AvatarEquipManager: Awake on slot '{Slot.SlotName.Value}'");
    }

    internal void PostProtectionNotice(string kind, bool worn, string owner, string name)
    {
        int serial = Interlocked.Increment(ref s_noticeSerial);
        ProtectionNotice.Value = $"{serial}|{kind}|{(worn ? 1 : 0)}|{owner}|{name}";
    }

    private void ShowProtectionNotice(string value)
    {
        if (string.IsNullOrEmpty(value) || World == null || Slot?.ActiveUserRoot?.ActiveUser != World.LocalUser)
            return;
        var parts = value.Split('|', 5);
        if (parts.Length < 5)
            return;
        bool worn = parts[2] == "1";
        string owner = ItemSeals.NameOf(World, parts[3]);
        string name = parts[4];
        var title = worn ? ProtectionLocale.TakenOffTitle : ProtectionLocale.TakenOutTitle;
        var text = parts[1] switch
        {
            SealKeeper.KindBroken => worn ? ProtectionLocale.TakenOffBroken
                : ProtectionLocale.TakenOutBroken(name),
            SealKeeper.KindStripped => ProtectionLocale.TakenOutStripped(name, owner),
            _ => ProtectionLocale.TakenOffSealed(owner),
        };
        ItemSeals.Tell(World, title, text);
    }

    public void UpdateBadges()
    {
        if (Slot == null || World?.IsAuthority != true)
            return;

        foreach (var assigner in OwnParts.Components<NameBadgeDriver>(Slot))
        {
            assigner.UpdateBadge(this);
        }
    }

    // runs on every peer, the plate is local and built from already replicated state -xlinka
    private void EnsureNameplate()
    {
        if (Slot == null || World == null)
            return;

        TrackDisplayName();
        DestroyLegacyBadge();

        var existing = Slot.FindChild(NameplateManager.RootSlotName, recursive: false);
        if (existing != null && !existing.IsDestroyed)
        {
            if (existing.GetComponent<NameplateManager>() != null)
                return;
            // stray root with no manager, a half-built plate from a torn-down equip or a same-name orphan from an old
            // tree, reclaim the name
            existing.Destroy();
        }

        var root = Slot.AddLocalSlot(NameplateManager.RootSlotName);
        root.Persistent.Value = false;
        root.AttachComponent<NameplateManager>();
    }

    private void DestroyLegacyBadge()
    {
        if (World?.IsAuthority != true)
            return;

        var tracked = _autoNameBadge.Target;
        if (tracked != null && !tracked.IsDestroyed)
            tracked.Destroy();
        if (_autoNameBadge.Target != null)
            _autoNameBadge.Target = null!;

        foreach (var child in Slot.Children)
        {
            if (child == null || child.IsDestroyed || child.IsLocalElement)
                continue;
            if (child.SlotName.Value != LegacyBadgeSlotName)
                continue;
            if (child.GetComponent<NameBadgeDriver>() == null)
                continue;
            child.Destroy();
            break;
        }
    }

    private const string LegacyBadgeSlotName = "Name Badge";

    private User _nameSource = null!;
    private Action<IChangeable> _nameChanged = null!;

    private void TrackDisplayName()
    {
        var user = UserRoot.Target?.ActiveUser ?? Slot?.ActiveUserRoot?.ActiveUser;
        if (ReferenceEquals(user, _nameSource))
        {
            PushDisplayName();
            return;
        }

        UntrackDisplayName();
        if (user == null || user.IsDestroyed)
            return;

        _nameSource = user;
        _nameChanged = _ => PushDisplayName();
        user.UserName.Changed += _nameChanged;
        user.AccountId.Changed += _nameChanged;
        user.NameColor.Changed += _nameChanged;
        user.IsSupporter.Changed += _nameChanged;
        user.SupporterColor.Changed += _nameChanged;
        user.IsStaff.Changed += _nameChanged;
        user.Titles.Changed += _nameChanged;
        PushDisplayName();
    }

    private void PushDisplayName()
    {
        if (World?.IsAuthority != true || _nameSource == null || _nameSource.IsDestroyed)
            return;
        // a card the host proves after the join changes these on a body that is the wearers. the host keeps them, as
        // its own upkeep on the manager it built, or the person boundary refused every later change - xlinka
        using var keep = World.DataModelPermissions?.EnterOwnUpkeep(this) ?? default;
        var name = _nameSource.UserName.Value ?? string.Empty;
        if (BadgeText.Value != name)
            BadgeText.Value = name;

        var user = _nameSource;
        var ink = NameplateLook.InkFor(user.IsGuest, user.NameColor.Value);
        if (!BadgeColor.Value.Equals(ink))
            BadgeColor.Value = ink;

        color rim = UngrantedRim;
        if (!user.IsGuest && Nexus.Cloud.Cdn.StaffTitles.First(user.Titles.Value) is { } title)
            rim = StaffTitleLook.Of(title).Rim;
        else if (!user.IsGuest && user.IsStaff.Value)
            rim = NameplateTheme.StaffRim;
        else if (!user.IsGuest && user.IsSupporter.Value)
            rim = user.SupporterColor.Value.a > 0f ? user.SupporterColor.Value : NameplateTheme.SupporterAccent;
        if (!BadgeRim.Value.Equals(rim))
            BadgeRim.Value = rim;
    }

    private static readonly color UngrantedRim = new color(0.14f, 0.15f, 0.19f, 0.85f);

    private void UntrackDisplayName()
    {
        if (_nameSource != null && !_nameSource.IsDestroyed && _nameChanged != null)
        {
            _nameSource.UserName.Changed -= _nameChanged;
            _nameSource.AccountId.Changed -= _nameChanged;
            _nameSource.NameColor.Changed -= _nameChanged;
            _nameSource.IsSupporter.Changed -= _nameChanged;
            _nameSource.SupporterColor.Changed -= _nameChanged;
            _nameSource.IsStaff.Changed -= _nameChanged;
            _nameSource.Titles.Changed -= _nameChanged;
        }
        _nameSource = null!;
        _nameChanged = null!;
    }

    public override void OnDestroy()
    {
        UntrackDisplayName();
        _rigsOf = null;
        base.OnDestroy();
    }

    public override void OnInit()
    {
        base.OnInit();
        IsUsingDefaultAvatar.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        ResolveUserRoot();
        EnsureRootObjectSlot();

        // no-op if the handler isnt attached yet, UserSpawnPoint sets it after attach, EquipDefaultAvatar can
        // re-trigger -xlinka
        FillEmptySockets();
        EnsureNameplate();
        AvatarArrival.Ensure(this);
        Chat.ChatBubble.Ensure(this);
    }

    public bool Equip(Slot target, bool isManualEquip = false, bool forceDestroyOld = false, bool isFillingEmptySlot = false)
    {
        if (target == null || target.IsDestroyed || EquipBlock.Blocks(target))
            return false;

        ResolveUserRoot();
        var userRoot = UserRoot.Target ?? Slot.ActiveUserRoot;
        if (userRoot == null)
        {
            Logger.Warn("AvatarEquipManager: Cannot equip, no user root");
            return false;
        }

        if (ItemSeals.Judge(target, ItemSeals.AccountOf(userRoot.ActiveUser), SealRule.Equip, out var sealRefusal) == SealVerdict.Refused)
        {
            Logger.Log($"AvatarEquipManager: '{target.SlotName.Value}' not equipped: {sealRefusal}");
            return false;
        }

        IsEquippingManually = isManualEquip;
        EnsureRootObjectSlot();

        var equipObjects = new List<IAvatarEquippable>();
        var quadrupedIk = QuadrupedIK.ActiveOn(target);
        CollectEquippableObjects(target, equipObjects,
            quadrupedIk != null ? null : OwnParts.Component<AvatarIK>(target));
        if (equipObjects.Count == 0)
        {
            Logger.Warn($"AvatarEquipManager: No equippable IAvatarEquippable found on '{target.SlotName.Value}'");
            return false;
        }

        // Root last, its callback must see the new head and limb proxies
        // tree order within a priority so two parts for one socket resolve the same way every time
        var treeOrder = new Dictionary<IAvatarEquippable, int>(equipObjects.Count);
        for (int i = 0; i < equipObjects.Count; i++)
            treeOrder[equipObjects[i]] = i;
        equipObjects.Sort((a, b) => a.EquipPriority != b.EquipPriority
            ? a.EquipPriority.CompareTo(b.EquipPriority)
            : treeOrder[a].CompareTo(treeOrder[b]));

        var objectSlots = new List<AvatarSocket>();
        var seenNodes = new HashSet<BodyNode>();
        foreach (var s in userRoot.GetRegisteredComponents<AvatarSocket>())
        {
            if (seenNodes.Add(s.Node.Value))
                objectSlots.Add(s);
        }

        var pairs = new List<(AvatarSocket objSlot, IAvatarEquippable obj)>();
        var unequipped = new HashSet<IAvatarEquippable>();

        foreach (var obj in equipObjects)
        {
            for (int i = 0; i < objectSlots.Count; i++)
            {
                var objSlot = objectSlots[i];
                if (!objSlot.PreEquip(obj, unequipped)) continue;
                pairs.Add((objSlot, obj));
                objectSlots.RemoveAt(i);
                break;
            }
        }

        if (pairs.Count == 0)
        {
            Logger.Warn($"AvatarEquipManager: No body-node slots matched on '{target.SlotName.Value}'");
            return false;
        }

        // a full-hand piece unequips the controller slot and the like so unequip every exclusive node the incoming
        // objects declare
        var exclusiveNodes = new HashSet<BodyNode>();
        foreach (var (_, obj) in pairs)
        {
            foreach (var node in obj.ConflictingNodes)
                exclusiveNodes.Add(node);
        }
        if (quadrupedIk != null)
        {
            exclusiveNodes.Add(BodyNode.LeftHand);
            exclusiveNodes.Add(BodyNode.RightHand);
            exclusiveNodes.Add(BodyNode.LeftFoot);
            exclusiveNodes.Add(BodyNode.RightFoot);
        }
        foreach (var node in exclusiveNodes)
        {
            for (int i = objectSlots.Count - 1; i >= 0; i--)
            {
                if (objectSlots[i].Node.Value == node)
                    objectSlots[i].Unequip(unequipped);
            }
        }

        foreach (var dq in unequipped)
        {
            if (dq is not Component dqc || dqc.Slot == null || dqc.Slot.IsDestroyed)
                continue;

            bool underManager = dqc.Slot.IsDescendantOf(Slot);
            if (dq is AvatarForm && !forceDestroyOld)
            {
                if (underManager)
                    LeaveStanding(dqc.Slot);
                continue;
            }

            // an avatar's own part stays in its avatar, worn or standing. moved out to the root it's a lone proxy or
            // bone forever and the avatar is one part short -xlinka
            if (dq is not AvatarForm && dqc.Slot.GetComponentInParents<AvatarForm>() != null)
                continue;

            // a default piece goes away on unequip anyway. moved out first it sat at the world root as the worlds own,
            // and in a Social world its wearer's pose write there was refused like a world edit - xlinka
            if (underManager && dqc.Slot.GetComponent<DiscardOnUnequip>() != null)
            {
                if (forceDestroyOld)
                    dqc.Slot.Destroy();
                continue;
            }

            // reparent keeping the world pose, keeping the local numbers drops it near the world origin
            if (underManager)
                dqc.Slot.SetParent(World.RootSlot, preserveGlobalTransform: true);

            if (forceDestroyOld)
                dqc.Slot.Destroy();
        }

        foreach (var (objSlot, obj) in pairs)
        {
            // imported wrappers can hold the only grab, and the body leaves the wrapper when worn -xlinka
            if (obj is AvatarForm form && form.Slot.GetComponent<Grabbable>() == null)
            {
                var grab = form.Slot.AttachComponent<Grabbable>();
                grab.BlockWhenWorn.Value = true;
            }
            objSlot.Equip(obj);
        }

        // reparent under the manager so an unequipped tree doesn't leak into the world. AvatarForm.Equip reparents
        // itself, this is for non-root targets
        if (target != Slot && !target.IsDescendantOf(Slot))
        {
            target.SetParent(Slot);
        }

        bool fullAvatar = pairs.Exists(p => p.obj is AvatarForm);
        if (fullAvatar)
        {
            CurrentAvatar.Target = target;
            IsUsingDefaultAvatar.Value = false;
            if (!AvailableAvatars.Contains(target))
                AvailableAvatars.Add(target);
        }

        if (!isFillingEmptySlot)
        {
            FillEmptySockets(objectSlots);
        }

        EnsureNameplate();

        Logger.Debug($"AvatarEquipManager: Equipped {pairs.Count} object(s) from '{target.SlotName.Value}'");
        if (fullAvatar)
            OnAvatarChanged?.Invoke(target);
        return true;
    }

    // authority only. Equipped/SocketFiller replicate so without the gate every client sees empty slots and spawns
    // duplicate fucking defaults
    public void FillEmptySockets(List<AvatarSocket> candidateSlots = null!)
    {
        if (World?.IsAuthority != true) return;
        if (_isFillingEmptySlots) return;
        if (SocketFiller.Target == null) return;

        var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
        if (userRoot == null) return;

        // untracked user, pieces spawn at authored defaults and snap on the first head pose. desktop reports true at once
        if (!userRoot.ReceivedFirstPositionalData)
        {
            Slot?.RunInUpdates(10, () =>
            {
                if (!IsDestroyed)
                    FillEmptySockets(candidateSlots);
            });
            return;
        }

        _fillCts?.Cancel();
        _fillCts?.Dispose();
        _fillCts = new CancellationTokenSource();
        var token = _fillCts.Token;

        candidateSlots ??= userRoot.GetRegisteredComponents<AvatarSocket>();
        _isFillingEmptySlots = true;
        try
        {
            foreach (var slot in candidateSlots)
            {
                if (slot == null || slot.IsDestroyed) continue;
                if (slot.HasEquipped) continue;
                // worn avatars own part goes here from the wearers machine via OfferSocket. a default on top leaves
                // the grey head stuck on a joiners favourite -xlinka
                if (FreePartFor(slot) != null) continue;
                if (QuadrupedIK.ActiveOn(EquippedAvatar) is { } fourLegged
                    && (((slot.Node.Value == BodyNode.LeftHand || slot.Node.Value == BodyNode.RightHand) && !fourLegged.WearsHands)
                        || slot.Node.Value == BodyNode.LeftFoot || slot.Node.Value == BodyNode.RightFoot))
                    continue;
                var handler = SocketFiller.Target;
                if (handler == null) break;
                // default pieces are the authority filling a users empty socket, made at the world root and put on
                // the user
                // a Social/Event freeze refuses that like a world edit so bypass the gate for the worlds own filler
                // into a body the authority built -xlinka
                using (ReferenceID.IsAuthorityID && handler is Component { ReferenceID.IsAuthorityID: true } ? World.DataModelPermissions?.EnterSystemBypass() : null)
                    _ = handler.FillSocket(slot.Node.Value, this, token);
            }
        }
        finally
        {
            _isFillingEmptySlots = false;
        }
    }

    public bool CanEquip(IAvatarEquippable avatarObject)
    {
        if (avatarObject == null) return false;
        if (avatarObject.IsEquipped) return false;
        if (avatarObject is Component c)
        {
            if (c.Slot == null || c.Slot.IsDestroyed) return false;
            // already under a user = already worn. except one left loose on this users own root to be put on, where
            // props cant come in
            if (c.Slot.ActiveUserRoot != null && !IsLooseOnOwnRoot(c.Slot)) return false;
        }
        if (Slot.ActiveUserRoot == null) return false;
        return true;
    }

    // a part the avatar IK reads goes to the driver it reads, any other driver would grab the socket first in tree
    // order and leave the solver reading a proxy nothing moves -xlinka
    private void CollectEquippableObjects(Slot slot, List<IAvatarEquippable> output, AvatarIK? ik)
    {
        if (slot == null || slot.IsDestroyed) return;

        foreach (var c in slot.Components)
        {
            if (c is IAvatarEquippable obj && CanEquip(obj) && !KeptOutOfSockets(c, slot, ik))
                output.Add(obj);
        }
        foreach (var child in slot.Children)
        {
            if (!OwnParts.IsBody(child))
                CollectEquippableObjects(child, output, ik);
        }
    }

    private static bool KeptOutOfSockets(Component c, Slot slot, AvatarIK? ik)
        => c is AvatarPoseDriver pose
           && ((slot.GetComponentInParents<QuadrupedIK>() is { Enabled.Value: true } quad && quad.KeepsOutOfSockets(pose))
               || (ik?.PoseDriverFor(pose.Node.Value) is { IsDestroyed: false } read && !ReferenceEquals(read, pose)));

    // head/controller sockets appear after the body arrives and an equip can land first, late ones get the part here -xlinka
    internal void OfferSocket(AvatarSocket socket)
    {
        if (socket == null || socket.IsDestroyed)
            return;
        // a default piece yields to the avatar's own part, same as at equip
        if (socket.Equipped.Target is Component held && !IsDefaultPiece(held))
            return;
        var part = FreePartFor(socket);
        if (part != null && socket.PreEquip(part, null!))
            socket.Equip(part);
    }

    internal static bool IsDefaultPiece(Component part) => part.Slot?.GetComponent<DiscardOnUnequip>() != null;

    // in no socket, or its socket now holds something else
    private static bool Unplaced(IAvatarEquippable part)
        => part.CurrentSocket is not { IsDestroyed: false } socket || !ReferenceEquals(socket.Equipped.Target, part);

    private IAvatarEquippable? FreePartFor(AvatarSocket socket)
    {
        var node = socket.Node.Value;
        if (node == BodyNode.NONE || node == BodyNode.Root)
            return null;
        var avatar = EquippedAvatar;
        if (avatar == null || avatar.IsDestroyed)
            return null;
        var quadrupedIk = QuadrupedIK.ActiveOn(avatar);
        if (quadrupedIk != null && node is BodyNode.LeftFoot or BodyNode.RightFoot)
            return null;
        // four legs without hands of their own take their unseen hand here, nothing else
        if (quadrupedIk != null && !quadrupedIk.WearsHands && node is BodyNode.LeftHand or BodyNode.RightHand)
            return quadrupedIk.InvisibleHand(node) is { IsDestroyed: false } hand && Unplaced(hand) && !quadrupedIk.KeepsOutOfSockets(hand) ? hand : null;
        var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
        if (userRoot != null)
        {
            foreach (var worn in userRoot.GetRegisteredComponents<AvatarSocket>())
            {
                if (worn.Equipped.Target is not Component { IsDestroyed: false } on || on.Slot == null || !on.Slot.IsDescendantOf(avatar))
                    continue;
                foreach (var conflict in worn.Equipped.Target.ConflictingNodes)
                {
                    if (conflict == node)
                        return null;
                }
            }
        }
        IAvatarEquippable? best = null;
        FindFreePart(avatar, node, quadrupedIk != null ? null : OwnParts.Component<AvatarIK>(avatar), ref best);
        return best;
    }

    private static void FindFreePart(Slot slot, BodyNode node, AvatarIK? ik, ref IAvatarEquippable? best)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        foreach (var c in slot.Components)
        {
            if (c is IAvatarEquippable part && !c.IsDestroyed && part.Node == node && Unplaced(part) && !KeptOutOfSockets(c, slot, ik)
                && (best == null || part.EquipPriority < best.EquipPriority))
                best = part;
        }
        foreach (var child in slot.Children)
        {
            if (!OwnParts.IsBody(child))
                FindFreePart(child, node, ik, ref best);
        }
    }

    private void EnsureRootObjectSlot()
    {
        if (Slot == null || Slot.ActiveUserRoot == null) return;

        var existing = Slot.GetComponent<AvatarSocket>();
        if (existing == null || existing.Node.Value != BodyNode.Root)
        {
            var rootObjSlot = Slot.AttachComponent<AvatarSocket>();
            rootObjSlot.Node.Value = BodyNode.Root;
        }
    }

    public void UnequipCurrentAvatar()
    {
        _fillCts?.Cancel();
        var avatarSlot = EquippedAvatar ?? CurrentAvatar.Target;
        if (avatarSlot == null || avatarSlot.IsDestroyed)
        {
            CurrentAvatar.Target = null!;
            ResetAvatarPresentation();
            return;
        }

        Logger.Debug($"AvatarEquipManager: Unequipping '{avatarSlot.SlotName.Value}'");

        // unequip every socket whose equipped object is under this tree so OnUnequip fires and pose-node drives release
        // on all peers
        var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
        if (userRoot != null)
        {
            var unequipped = new HashSet<IAvatarEquippable>();
            foreach (var objSlot in userRoot.GetRegisteredComponents<AvatarSocket>())
            {
                if (objSlot.Equipped?.Target is Component equipped && equipped.Slot != null &&
                    (equipped.Slot == avatarSlot || equipped.Slot.IsDescendantOf(avatarSlot)))
                {
                    objSlot.Unequip(unequipped);
                }
            }
        }
        else
        {
            ReleaseAvatarTracking(avatarSlot);
        }

        var avatarRoot = avatarSlot.GetComponent<AvatarForm>();
        if (avatarRoot != null)
            avatarRoot.IsActive.Value = false;

        if (userRoot != null && avatarSlot.ActiveUserRoot == userRoot)
            LeaveStanding(avatarSlot);

        CurrentAvatar.Target = null!;
        ResetAvatarPresentation();
    }

    // transform before the move, moving ends this users hold and a later write is foreign
    // leaving this users hierarchy needs the spawn right which the host checks, without it its parked under the
    // manager -xlinka
    private void LeaveStanding(Slot avatar)
    {
        var world = World;
        var root = world?.RootSlot;
        if (world == null || root == null || avatar == null || avatar.IsDestroyed)
            return;

        var local = world.LocalUser;
        if (local != null && avatar.IsMintedHere
            && world.DataModelPermissions?.AllowsDomain(local, DataModelPermissionDomain.Spawn) == false)
        {
            avatar.ActiveSelf.Value = false;
            return;
        }

        var position = avatar.GlobalPosition;
        var rotation = avatar.GlobalRotation;
        var scale = avatar.GlobalScale;
        avatar.LocalPosition.Value = root.GlobalPointToLocal(position);
        avatar.LocalRotation.Value = root.GlobalRotationToLocal(rotation);
        avatar.LocalScale.Value = root.GlobalScaleToLocal(scale);
        avatar.SetParent(root);
    }

    public void EquipDefaultAvatar()
    {
        Logger.Debug("AvatarEquipManager: Equipping default avatar via SocketFiller");

        UnequipCurrentAvatar();
        ResolveUserRoot();
        FillEmptySockets();
        IsUsingDefaultAvatar.Value = true;
    }

    public void RemoveAvatar(Slot avatarSlot)
    {
        if (avatarSlot == null) return;

        if (CurrentAvatar.Target == avatarSlot)
            EquipDefaultAvatar();

        if (avatarSlot == DefaultAvatarSlot.Target) return;

        AvailableAvatars.Remove(avatarSlot);
        avatarSlot.Destroy();
        Logger.Debug("AvatarEquipManager: Removed avatar");
    }

    public int GetAvatarIndex(Slot avatarSlot)
    {
        for (int i = 0; i < AvailableAvatars.Count; i++)
        {
            if (AvailableAvatars[i] == avatarSlot)
                return i;
        }
        return -1;
    }

    public void CycleNextAvatar()
    {
        if (AvailableAvatars.Count == 0)
        {
            EquipDefaultAvatar();
            return;
        }
        int currentIndex = GetAvatarIndex(CurrentAvatar.Target);
        int nextIndex = (currentIndex + 1) % AvailableAvatars.Count;
        EquipAvatar(AvailableAvatars[nextIndex]!);
    }

    public void CyclePreviousAvatar()
    {
        if (AvailableAvatars.Count == 0)
        {
            EquipDefaultAvatar();
            return;
        }
        int currentIndex = GetAvatarIndex(CurrentAvatar.Target);
        int prevIndex = currentIndex - 1;
        if (prevIndex < 0) prevIndex = AvailableAvatars.Count - 1;
        EquipAvatar(AvailableAvatars[prevIndex]!);
    }

    private bool MayWearInPlace(Slot avatar)
    {
        var world = World;
        var local = world?.LocalUser;
        if (world == null || local == null)
            return true;
        var permissions = world.DataModelPermissions;
        // a frozen world is frozen for the authority too, so only this user's own avatar goes on in place
        // wearing the world's avatar in place gets refused halfway through -xlinka
        if (permissions is { Enabled: true, SocialLock: true })
        {
            byte owner = avatar.ReferenceID.GetUserByte();
            return avatar.IsUnderLocalUser || (!world.IsAuthority && avatar.IsMintedHere)
                || (RefIDConstants.IsValidUserByte(owner) && local.HoldsByte(owner));
        }
        if (world.IsAuthority || avatar.IsMintedHere || avatar.IsUnderLocalUser)
            return true;
        if (permissions == null || !permissions.Enabled)
            return true;
        var role = permissions.GetRole(local);
        return role != null && role.Allows(
            DataModelPermissionAction.Write | DataModelPermissionAction.ReferenceWrite | DataModelPermissionAction.Create,
            ownsTarget: false);
    }

    // with Spawn where the original stands, without it under this users own root which the host accepts without Spawn -xlinka
    private Slot? WearableCopyOf(Slot avatar)
    {
        var world = World;
        var root = UserRoot.Target?.Slot;
        if (world == null || root == null || root.IsDestroyed)
            return null;
        bool spawn = world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) != false;
        // allocated as this users own, hosts byte included. left to the parents the hosts copy of a world avatar is
        // the worlds again
        using var own = spawn ? world.EnterSpawnAllocation() : world.EnterLocalUserAllocation();
        var copy = avatar.Duplicate(spawn ? avatar.Parent ?? world.RootSlot : root, preserveGlobalTransform: true);
        Logger.Debug($"AvatarEquipManager: wearing a copy of '{avatar.SlotName.Value}', which is not this user's to edit.");
        return copy;
    }

    // for callers refused Spawn, loads under this users root in own byte which the host accepts
    // taken off it gets parked out of sight by LeaveStanding -xlinka
    public Slot? LoadToWear(Persistence.DataTreeDictionary tree, string name, Action<Slot?> whenDone)
    {
        ResolveUserRoot();
        var world = World;
        var root = UserRoot.Target?.Slot;
        if (world == null || tree == null || root == null || root.IsDestroyed)
            return null;
        Slot? slot = null;
        try
        {
            using (world.EnterLocalUserAllocation())
                slot = root.AddSlot(string.IsNullOrWhiteSpace(name) ? "Avatar" : name);
            var loading = slot;
            var wearer = UserRoot.Target;
            slot.LoadObjectStaged(tree, world.EnterLocalUserAllocation, started => Inventory.RestorePlacement(started, tree, wearer), loaded =>
            {
                if (loaded == null && !loading.IsDestroyed)
                    loading.Destroy();
                whenDone(loaded);
            });
            return slot;
        }
        catch (Exception ex)
        {
            Logger.Warn($"AvatarEquipManager: '{name}' did not load to wear: {ex.Message}");
            if (slot != null && !slot.IsDestroyed)
                slot.Destroy();
            return null;
        }
    }

    // under this users root, not in a hand and not worn, what LoadToWear and a no-Spawn copy leave there to be put on
    private bool IsLooseOnOwnRoot(Slot avatar)
        => ReferenceEquals(avatar.ActiveUserRoot, UserRoot.Target) && avatar.GetComponentInParents<Interaction.Grabber>() == null
            && !(CurrentAvatar.Target is { } worn && (ReferenceEquals(avatar, worn) || avatar.IsDescendantOf(worn)));

    // why the last EquipAvatar on this machine failed, local only. empty when it went on or a seal refused, the seal shows its own
    public LocaleText Refusal { get; private set; }

    private bool Refuse(in LocaleText why)
    {
        Refusal = why;
        return false;
    }

    // replaceCurrent destroys the worn avatar instead of leaving it standing, inventory equips replace or every swap
    // leaves a body behind
    // putting on one already standing in the world leaves the old one there -xlinka
    public bool EquipAvatar(Slot avatarSlot, bool replaceCurrent = false, bool byHand = false)
    {
        Refusal = default;
        bool on = PutOn(avatarSlot, replaceCurrent, byHand);
        // a click that does nothing leaves the person guessing
        if (!on && byHand && !Refusal.IsEmpty && ReferenceEquals(UserRoot.Target?.ActiveUser ?? World?.LocalUser, World?.LocalUser))
            ToolNotice.Say(World, AvatarWearLocale.WouldNotGoOn.Resolve(), Refusal.Resolve());
        return on;
    }

    private bool PutOn(Slot avatarSlot, bool replaceCurrent, bool byHand)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return false;
        if (EquipBlock.Blocks(avatarSlot))
        {
            Logger.Log($"AvatarEquipManager: '{avatarSlot.SlotName.Value}' not equipped: it carries an equip block");
            return Refuse(AvatarWearLocale.WhyBlocked);
        }

        ResolveUserRoot();
        if (UserRoot.Target == null)
        {
            Logger.Warn("AvatarEquipManager: Cannot equip avatar without a UserRoot");
            return Refuse(AvatarWearLocale.NoBody);
        }

        // sealed avatar, non-owners refused here on the wearers machine before anything gets touched
        // claimed owner goes on unchecked since the seal, account or key service might not be ready. authority
        // removes a failed seal -xlinka
        var wearer = UserRoot.Target.ActiveUser ?? World?.LocalUser;
        var sealVerdict = ItemSeals.Judge(avatarSlot, ItemSeals.AccountOf(wearer), SealRule.Equip, out _, out var blocking);
        if (sealVerdict == SealVerdict.Refused)
        {
            if (ReferenceEquals(wearer, World?.LocalUser))
                ItemSeals.TellRefused(World, sealVerdict, blocking);
            return false;
        }

        // an import and its inventory item is a wrapper round the avatar, the real root is the slot with the
        // AvatarForm
        // wearing the wrapper stacks a second form, IK and face set over the inner ones, a right mess, so the inner
        // avatar goes on and an emptied wrapper goes too -xlinka
        Slot? wrapper = null;
        var inner = avatarSlot.GetComponent<AvatarForm>() == null
            ? OwnParts.Component<AvatarForm>(avatarSlot)?.Slot
            : WornWrapperInner(avatarSlot);
        if (inner is { IsDestroyed: false } && !ReferenceEquals(inner, avatarSlot))
        {
            wrapper = avatarSlot;
            avatarSlot = inner;
        }
        // clicking a standing avatar from the menu or touch equips the form itself, inside the item it was spawned or
        // imported in
        // that item is still its wrapper, otherwise it sits at the root empty under the avatars name forever -xlinka
        else if (avatarSlot.GetComponent<AvatarForm>() != null && avatarSlot.Parent is { IsDestroyed: false } around
                 && !ReferenceEquals(around, World?.RootSlot) && around.GetComponent<ObjectRoot>() != null
                 && around.GetComponentInParents<AvatarForm>() == null && around.ActiveUserRoot == null)
        {
            wrapper = around;
        }

        if (EquippedAvatar == avatarSlot)
            return true;
        if (avatarSlot.ActiveUserRoot != null && !IsLooseOnOwnRoot(avatarSlot))
            return Refuse(AvatarWearLocale.WhyTaken);
        // without the swap right only the worlds own avatars go on, anything brought in stays off -xlinka
        if (!avatarSlot.ReferenceID.IsAuthorityID && ReferenceEquals(wearer, World?.LocalUser)
            && World?.DataModelPermissions?.AllowsFeature(wearer, DataModelPermissionFeature.SwapAvatar) == false)
        {
            Logger.Log($"AvatarEquipManager: '{avatarSlot.SlotName.Value}' not equipped: this role can't swap avatars here");
            return Refuse(AvatarWearLocale.WorldDecides);
        }

        // read before the copy, a copy stands under the user where no seal over the original reaches
        var sealOver = ItemSeals.Over(avatarSlot);

        if (!MayWearInPlace(avatarSlot))
        {
            Slot? copy;
            using (ItemSeals.Wearing())
                copy = WearableCopyOf(avatarSlot);
            if (copy == null)
                return Refuse(AvatarWearLocale.WhyNoCopy);
            avatarSlot = copy;
        }

        // seal over it goes with it, a wrappers or one further up, signed or pending. leave it behind and the avatar
        // goes on and off bare and anyone can jump in and save it
        // for a copy the original slot keeps its own. only the seals owner gets this far -xlinka
        ItemSeals.CarryOnto(sealOver, avatarSlot);

        if (avatarSlot.GetComponent<AvatarForm>() == null)
            avatarSlot.AttachComponent<AvatarForm>();
        DropExtraForms(avatarSlot);

        // rigged avatars get IK, unrigged trees equip as plain pose-node compositions
        var skeleton = OwnParts.Component<SkeletonBuilder>(avatarSlot);
        var rig = OwnParts.Component<HumanoidRig>(avatarSlot);
        if (skeleton != null && (rig != null || OwnParts.Component<QuadrupedRig>(avatarSlot) != null))
        {
            // a taken-off avatar still holds the pose it was worn in and everything below reads the rig -xlinka
            if (avatarSlot.GetComponent<AvatarIK>() is { Enabled.Value: true } restIk)
                restIk.ApplyRestPose();

            // a root spawned tilted, saved in a hand, or set down on its side stands up first. the equip zeroes its
            // turn under the wearer and the facing and measuring below read the body against the worlds up -xlinka
            StandRootUp(avatarSlot);
            AvatarCalibration.StandUpInRoot(avatarSlot);
            using var measured = new UprightCarry(avatarSlot, UserRoot.Target.PersonUp);

            // root frame must face the body, equip resets this slot to identity so a stale frame wears the avatar
            // yawed off
            // four legs = quadruped solver INSTEAD. same bones, same phase, unstable dispatch sort, pose flickers like shit
            (OwnParts.Component<QuadrupedRig>(avatarSlot))
                ?.LogGirdleSpan("before-TryAttachFor");
            var quadrupedIk = QuadrupedIK.TryAttachFor(avatarSlot, skeleton, rig);
            quadrupedIk?.Rig.Target?.LogGirdleSpan("after-TryAttachFor");
            AvatarIK? avatarIk = null;
            if (quadrupedIk != null)
            {
                if (!quadrupedIk.SetupFromAvatar(UserRoot.Target, equipTracking: false))
                {
                    Logger.Warn("AvatarEquipManager: quadruped IK setup failed");
                    return Refuse(quadrupedIk.Rig.Target is { } legs && !IK.QuadrupedIKSolver.HasSpine(legs) ? AvatarWearLocale.WhySpine : AvatarWearLocale.WhyFourLegs);
                }
            }
            else if (rig != null)
            {
                AvatarCalibration.AlignAvatarFacing(avatarSlot, rig);

                avatarIk = avatarSlot.GetComponent<AvatarIK>() ?? avatarSlot.AttachComponent<AvatarIK>();
                if (!avatarIk.SetupFromAvatar(UserRoot.Target, equipTracking: false))
                {
                    Logger.Warn("AvatarEquipManager: Avatar IK setup failed");
                    return Refuse(AvatarWearLocale.WhyBody);
                }
                if (byHand)
                    avatarIk.NoteWornByHand();
            }
            else
            {
                Logger.Warn("AvatarEquipManager: avatar has no usable rig");
                return Refuse(AvatarWearLocale.WhyNoRig);
            }

            // an Animator left on the rig by an older import pins every bone to its clip frame, sod that, the IK owns them
            Animator.StandDownOnRig(avatarSlot);

            // not on quadrupeds, HumanoidRig stays attached, hands are front paws and the poser fights the solver
            // planting paws -xlinka
            // a taurs hands are human ones so they get one
            if ((quadrupedIk == null || quadrupedIk.WearsHands) && rig != null)
            {
                foreach (var side in new[] { Chirality.Left, Chirality.Right })
                {
                    if (rig.HandPoserReady(side, out var why))
                        EnsureHandPoser(rig, side);
                    else
                        Logger.Log($"AvatarEquipManager: no hand poser on the {side.ToString().ToLowerInvariant()} hand of '{avatarSlot.SlotName.Value}': {why}");
                }
            }

            // coarse body colliders for grab/point on every equip path, not just import. idempotent, skips bones that have one
            if (avatarIk != null)
                avatarIk.GenerateBodyColliders();
            else
                quadrupedIk?.GenerateBodyColliders();

            if (rig != null)
                SetUpFaceOnce(avatarSlot);

        }

        var spanRig = OwnParts.Component<QuadrupedRig>(avatarSlot);
        spanRig?.LogGirdleSpan("before-Equip");
        var replaced = replaceCurrent ? EquippedAvatar ?? CurrentAvatar.Target : null;
        UnequipCurrentAvatar();
        bool equipped = Equip(avatarSlot, isManualEquip: true);
        if (!equipped)
            Refusal = AvatarWearLocale.WhyNoParts;
        // only after the new one is on so a failed equip leaves the old one standing
        // an in-place worn avatar this user cant delete, another users, stays where unequipped -xlinka
        if (equipped && replaced != null && !replaced.IsDestroyed && !ReferenceEquals(replaced, avatarSlot)
            && !avatarSlot.IsDescendantOf(replaced) && replaced.MayDestroy())
            replaced.Destroy();
        if (equipped)
        {
            var quad = QuadrupedIK.ActiveOn(avatarSlot);
            FitBodyColliderToAvatar(quad);
            if (quad != null)
                quad.FitTrackingSpace();
            if (wrapper != null && !wrapper.IsDestroyed && !avatarSlot.IsDescendantOf(wrapper) && wrapper.MayDestroy()
                && ObjectAssetHolders.TakeAlong(wrapper, avatarSlot, IsPoseProxy))
                wrapper.Destroy();
        }
        spanRig?.LogGirdleSpan("after-Equip");
        return equipped;
    }

    private static void StandRootUp(Slot avatar)
    {
        var rotation = avatar.GlobalRotation;
        float3 standing = rotation * float3.Up;
        if (standing.LengthSquared < 1e-8f || float3.Dot(standing.Normalized, float3.Up) > 0.99996f)
            return;
        avatar.GlobalRotation = (CharacterMotion.Swing(standing.Normalized, float3.Up, rotation * float3.Backward) * rotation).Normalized;
    }

    // measured in +Y upright, an avatar lined up with the wearers turned gravity gets rotated upright for it and
    // Dispose puts its frame back
    private readonly struct UprightCarry : IDisposable
    {
        private readonly Slot? _slot;
        private readonly floatQ _back;

        public UprightCarry(Slot slot, float3 wearerUp)
        {
            _slot = null;
            _back = floatQ.Identity;
            var rotation = slot.GlobalRotation;
            float3 standing = rotation * float3.Up;
            if (float3.Dot(wearerUp, float3.Up) > 0.9999f || float3.Dot(standing, wearerUp) < 0.7f)
                return;
            var carry = CharacterMotion.Swing(standing, float3.Up, rotation * float3.Backward);
            slot.GlobalRotation = (carry * rotation).Normalized;
            _slot = slot;
            _back = carry.Inverse;
        }

        public void Dispose()
        {
            if (_slot is { IsDestroyed: false })
                _slot.GlobalRotation = (_back * _slot.GlobalRotation).Normalized;
        }
    }

    private static Slot? WornWrapperInner(Slot slot)
    {
        Slot? inner = null;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(slot))
        {
            Slot? top = null;
            for (var at = skeleton.Slot; at != null && !ReferenceEquals(at, slot); at = at.Parent)
            {
                if (at.GetComponent<AvatarForm>() != null)
                    top = at;
            }
            if (top == null || (inner != null && !ReferenceEquals(inner, top)))
                return null;
            inner = top;
        }
        return inner;
    }

    // older imports carry a second AvatarForm at scale 1 beside the first. the socket takes the second, the avatar
    // goes on at raw model size and the IK, menu and user scale read the first and find it unworn. bloody mess -xlinka
    private static void DropExtraForms(Slot avatar)
    {
        var forms = new List<AvatarForm>(avatar.GetComponents<AvatarForm>());
        for (int i = 1; i < forms.Count; i++)
        {
            if (avatar.MayRemoveComponentQuietly(forms[i]))
                forms[i].Destroy();
        }
    }

    // pose proxy an older equip left on a wrapper
    private static bool IsPoseProxy(Slot child) => child.GetComponent<AvatarPoseDriver>() != null;

    private void FitBodyColliderToAvatar(QuadrupedIK? quadrupedIk)
    {
        var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
        if (userRoot?.Slot == null || userRoot.Slot.IsDestroyed)
            return;

        CapsuleCollider? capsule = null;
        foreach (var candidate in userRoot.Slot.GetComponents<CapsuleCollider>())
        {
            if (candidate.Type.Value == Lumora.Core.Physics.ColliderType.CharacterOnly)
            {
                capsule = candidate;
                break;
            }
        }
        if (capsule == null)
            return;

        float height = HumanCapsuleHeight;
        float radius = HumanCapsuleRadius;

        if (quadrupedIk != null && quadrupedIk.TryGetBodyMetrics(out float standHeight, out _, out float width))
        {
            height = MathF.Max(standHeight, 0.2f);
            // half the shoulder width, floored so a narrow animal still has a body, capped at half the height so the
            // capsule never gets wider than it's tall
            radius = System.Math.Clamp(width * 0.5f, 0.1f, height * 0.5f);
        }

        capsule.Height.Value = height;
        capsule.Radius.Value = radius;
        capsule.Offset.Value = new float3(0f, height * 0.5f, 0f);

        Logger.Debug($"AvatarEquipManager: body capsule fitted to {(quadrupedIk != null ? "quadruped" : "humanoid")} "
                 + $"height={height:F2} radius={radius:F2}");
    }

    // neutral tracking frame and collider when no custom form is worn
    private void ResetAvatarPresentation()
    {
        var userRoot = UserRoot.Target ?? Slot?.ActiveUserRoot;
        userRoot?.SetAvatarTrackingOffset(float3.Zero);
        FitBodyColliderToAvatar(null);
    }

    private const float HumanCapsuleHeight = 1.8f;
    private const float HumanCapsuleRadius = 0.275f;

    // once per avatar, never every equip. a builder deleting a face part means it and re-adding it on each equip
    // would undo that. one saved before the mark existed counts as set up if it already carries any face part -xlinka
    private static void SetUpFaceOnce(Slot avatarSlot)
    {
        var form = avatarSlot?.GetComponent<AvatarForm>();
        if (form == null || form.IsDestroyed || form.FaceSetUp.Value)
            return;
        bool savedBeforeMark = !form.FaceSetUp.ValueCameFromData && form.IsActive.ValueCameFromData;
        if (!savedBeforeMark || !HasAnyFacePart(avatarSlot!))
            AttachFaceDrivers(avatarSlot!, eyes: true);
        form.FaceSetUp.Value = true;
    }

    internal static void SetUpFace(Slot avatarSlot, bool eyes)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return;
        AttachFaceDrivers(avatarSlot, eyes);
        var form = avatarSlot.GetComponent<AvatarForm>() ?? avatarSlot.AttachComponent<AvatarForm>();
        form.FaceSetUp.Value = true;
    }

    private static bool HasAnyFacePart(Slot avatarSlot)
        => HasOwn<BlinkDriver>(avatarSlot) || HasOwn<EyeGazeDriver>(avatarSlot) || HasOwn<EyeExpressionDriver>(avatarSlot)
           || HasOwn<MouthExpressionDriver>(avatarSlot) || HasOwn<LipSyncAnalyzer>(avatarSlot) || HasOwn<VisemeWeightDriver>(avatarSlot)
           || HasOwn<BreathingDriver>(avatarSlot) || HasOwn<VoiceJawDriver>(avatarSlot);

    // every driver attaches unconditionally and resolves its own targets, never gate on eye bones
    // blink is blendshapes only, gaze handles both, most avatars face shapes carry no eye bones -xlinka
    private static void AttachFaceDrivers(Slot avatarSlot, bool eyes)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return;

        // a face part anywhere in the avatars tree wins, a second at the root taps the microphone twice -xlinka
        if (eyes && !HasOwn<BlinkDriver>(avatarSlot))
            avatarSlot.AttachComponent<BlinkDriver>();
        if (eyes && !HasOwn<EyeGazeDriver>(avatarSlot))
            avatarSlot.AttachComponent<EyeGazeDriver>();
        if (eyes && !HasOwn<EyeExpressionDriver>(avatarSlot))
            avatarSlot.AttachComponent<EyeExpressionDriver>();

        // mouth/lip blendshapes from replicated face tracking, rests when untracked
        if (!HasOwn<MouthExpressionDriver>(avatarSlot))
            avatarSlot.AttachComponent<MouthExpressionDriver>();

        if (!HasOwn<LipSyncAnalyzer>(avatarSlot))
            avatarSlot.AttachComponent<LipSyncAnalyzer>();
        if (!HasOwn<VisemeWeightDriver>(avatarSlot))
            avatarSlot.AttachComponent<VisemeWeightDriver>();

        // breath blendshape (chest/belly rise) on the bone breathing's rhythm, no-op without a breath shape -xlinka
        if (avatarSlot.GetComponent<BreathingDriver>() == null)
            avatarSlot.AttachComponent<BreathingDriver>();
    }

    // on the avatar's slot, or below it but not inside another avatar carried along
    private static bool HasOwn<T>(Slot avatarSlot) where T : Component
    {
        if (avatarSlot.GetComponent<T>() != null)
            return true;
        foreach (var part in OwnParts.Components<T>(avatarSlot))
        {
            if (ReferenceEquals(OwnParts.Above<AvatarForm>(part.Slot)?.Slot, avatarSlot))
                return true;
        }
        return false;
    }

    private static void EnsureHandPoser(HumanoidRig rig, Chirality side)
    {
        var wrist = rig.TryGetBone(side.HandNode());
        if (wrist == null)
            return;

        foreach (var comp in wrist.Components)
            if (comp is HandPoseDriver)
                return;

        var idle = HandPosePresets.GetShared(rig.Slot, HandPoseShape.Idle);
        var fist = HandPosePresets.GetShared(rig.Slot, HandPoseShape.Fist);

        var grip = wrist.AttachComponent<HandPoseBlend>();
        grip.A.Target = idle;
        grip.B.Target = fist;

        var multiplexer = wrist.AttachComponent<HandPoseMultiplexer>();
        multiplexer.Sources.Add(null);
        multiplexer.Sources.Add(grip);

        var poser = wrist.AttachComponent<HandPoseDriver>();
        poser.Side.Value = side;
        poser.HandRoot.Target = wrist;
        poser.PoseSource.Target = multiplexer;
        poser.GripBlend.Target = grip;

        var binder = wrist.AttachComponent<HandPoseBinder>();
        binder.Side.Value = side;
        binder.TargetPoser.Target = poser;
        binder.TargetMultiplexer.Target = multiplexer;
    }

    public bool CanEquipAvatar(Slot avatarSlot)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed)
            return false;
        return OwnParts.Component<SkeletonBuilder>(avatarSlot) != null
            && OwnParts.Component<HumanoidRig>(avatarSlot) != null;
    }

    public async void ImportAndEquipAvatar(string filePath, LocalDB localDB = null!)
    {
        try
        {
            var importSlot = Slot.AddSlot("ImportedAvatar");
            var result = await ModelImporter.ImportAvatarAsync(filePath, importSlot, localDB);

            if (result.Success && result.RootSlot != null)
            {
                Logger.Debug("AvatarEquipManager: Avatar imported - calibrate via the avatar studio, then equip");
            }
            else
            {
                Logger.Error($"AvatarEquipManager: Failed to import avatar: {result.ErrorMessage}");
                importSlot.Destroy();
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"AvatarEquipManager: Exception importing avatar: {ex.Message}");
        }
    }

    private void ResolveUserRoot()
    {
        if (UserRoot.Target != null) return;
        UserRoot.Target = Slot?.ActiveUserRoot ?? Slot?.GetComponentInParent<UserRoot>()!;
    }

    private static void ReleaseAvatarTracking(Slot avatarSlot)
    {
        if (avatarSlot == null || avatarSlot.IsDestroyed) return;

        var unequipped = new HashSet<IAvatarEquippable>();
        foreach (var poseNode in OwnParts.Components<AvatarPoseDriver>(avatarSlot))
        {
            poseNode.CurrentSocket?.Unequip(unequipped);
        }
    }
}
