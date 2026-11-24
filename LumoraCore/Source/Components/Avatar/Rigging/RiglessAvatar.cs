// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Avatar.IK;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Core.Security;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

internal static class RiglessAvatar
{
    // Tool and Grab are the hand marker's anchor markers, baked under the hand part
    public readonly record struct Marker(Slot? Slot, BodyNode Node, float Radius, Slot? Tool = null, Slot? Grab = null);

    // a mesh with no collider is looked for only on grabbable things whose pivot is this close to the marker
    private const float MeshPivotReach = 3f;

    [ThreadStatic] private static List<IInteractionTarget>? s_targets;

    // the halo against each shape not its pivot, a big box worn from its front face has its middle well outside the halo -xlinka
    public static List<Slot> At(World world, Slot studio, Marker marker, List<Collider> buffer)
    {
        var found = new List<Slot>();
        if (marker.Slot is not { IsDestroyed: false } at || world.RootSlot == null || studio == null)
            return found;
        var centre = at.GlobalPosition;
        float reach = marker.Radius * MathF.Max(MathF.Abs(at.GlobalScale.x), 0.0001f);

        world.CopyCollidersTo(buffer);
        foreach (var collider in buffer)
        {
            var slot = collider?.Slot;
            // floors and walls people stand on are the world, never a prop
            if (slot == null || collider!.IsDestroyed || !collider.Enabled.Value || collider.CharacterCollider.Value
                || !slot.IsActive || IsOff(slot, studio))
                continue;
            if (Touches(slot, collider.GetLocalBounds(), centre, reach))
                Take(found, ItemOf(world, slot), world, studio, buffer);
        }

        // a mesh with no collider at all, on something that can be picked up
        var targets = s_targets ??= new List<IInteractionTarget>();
        world.CopyInteractionTargetsTo(targets);
        foreach (var target in targets)
        {
            if (target is not Grabbable { IsDestroyed: false } grab || !grab.Enabled.Value || grab.Slot is not { IsDestroyed: false, IsActive: true } slot
                || IsOff(slot, studio) || Holds(found, slot)
                || (slot.GlobalPosition - centre).LengthSquared > MeshPivotReach * MeshPivotReach)
                continue;
            if (SlotBoundsHelper.TryComputeLocalBounds(slot, out var bounds) && Touches(slot, bounds, centre, reach))
                Take(found, slot, world, studio, buffer);
        }
        targets.Clear();
        buffer.Clear();
        return found;
    }

    private static bool IsOff(Slot slot, Slot studio) => slot.ActiveUserRoot != null || slot.IsDescendantOf(studio);

    // nearest point of the slot-local box to the halo centre, measured back in the world
    private static bool Touches(Slot slot, in BoundingBox bounds, float3 centre, float reach)
    {
        if (bounds.IsEmpty)
            return false;
        var local = slot.GlobalPointToLocal(centre);
        var nearest = new float3(
            System.Math.Clamp(local.x, bounds.Min.x, bounds.Max.x),
            System.Math.Clamp(local.y, bounds.Min.y, bounds.Max.y),
            System.Math.Clamp(local.z, bounds.Min.z, bounds.Max.z));
        return (slot.LocalPointToGlobal(nearest) - centre).LengthSquared <= reach * reach;
    }

    private static bool Holds(List<Slot> found, Slot slot)
    {
        foreach (var item in found)
            if (ReferenceEquals(item, slot) || slot.IsDescendantOf(item))
                return true;
        return false;
    }

    // two pieces of one thing are that thing, the bigger one wins or the grabbable both sit under -xlinka
    private static void Take(List<Slot> found, Slot? item, World world, Slot studio, List<Collider> colliders)
    {
        if (item == null || Holds(found, item) || !Allowed(item, world, studio, colliders))
            return;
        for (int i = 0; i < found.Count; i++)
        {
            var have = found[i];
            Slot? whole = have.IsDescendantOf(item) ? item : CommonItem(world, have, item);
            if (whole == null || (!ReferenceEquals(whole, item) && !Allowed(whole, world, studio, colliders)))
                continue;
            found[i] = whole;
            for (int j = found.Count - 1; j >= 0; j--)
                if (j != i && (ReferenceEquals(found[j], whole) || found[j].IsDescendantOf(whole)))
                    found.RemoveAt(j);
            return;
        }
        found.Add(item);
    }

    private static Slot? CommonItem(World world, Slot a, Slot b)
    {
        var above = new HashSet<Slot>();
        for (var at = a; at != null; at = at.Parent)
            above.Add(at);
        Slot? common = null;
        for (var at = b; at != null; at = at.Parent)
        {
            if (above.Contains(at))
            {
                common = at;
                break;
            }
        }
        for (var at = common; at != null && !ReferenceEquals(at, world.RootSlot); at = at.Parent)
        {
            if (at.GetComponent<ObjectRoot>() != null || at.GetComponent<Grabbable>() != null)
                return at;
        }
        return null;
    }

    private static bool Allowed(Slot item, World world, Slot studio, List<Collider> colliders)
    {
        if (item.IsDestroyed || ReferenceEquals(item, world.RootSlot) || IsOff(item, studio) || studio.IsDescendantOf(item))
            return false;
        // an avatar already, or a body the studio rigs the usual way
        if (OwnParts.Above<AvatarForm>(item) != null || OwnParts.Component<AvatarForm>(item) != null
            || OwnParts.Above<AvatarIK>(item) != null || OwnParts.Component<AvatarIK>(item) != null
            || OwnParts.Above<QuadrupedIK>(item) != null || OwnParts.Component<QuadrupedIK>(item) != null
            || OwnParts.Above<QuadrupedRig>(item) != null || OwnParts.Component<QuadrupedRig>(item) != null
            || OwnParts.Above<HumanoidRig>(item) is { } over && IsBody(over))
            return false;
        foreach (var rig in OwnParts.Components<HumanoidRig>(item))
            if (IsBody(rig))
                return false;
        // something people stand on under it, a whole place not a thing to wear
        foreach (var collider in colliders)
        {
            if (collider is { IsDestroyed: false } && collider.CharacterCollider.Value && collider.Slot is { } under
                && (ReferenceEquals(under, item) || under.IsDescendantOf(item)))
                return false;
        }
        if (ItemSeals.Judge(item, ItemSeals.AccountOf(world.LocalUser), SealRule.Equip, out _) == SealVerdict.Refused)
            return false;
        // this machine has to be able to move it out of where it stands
        return item.ParentSlotRef.IsWriteAllowedQuietly();
    }

    private static Slot? ItemOf(World world, Slot slot)
    {
        for (var at = slot; at != null && !ReferenceEquals(at, world.RootSlot); at = at.Parent)
        {
            if (at.GetComponent<ObjectRoot>() != null || at.GetComponent<Grabbable>() != null)
                return at;
        }
        return slot;
    }

    // half the required bones or more is a body with something missing, the rig report's business, not a prop
    internal static bool IsBody(HumanoidRig rig)
    {
        if (rig == null || rig.IsDestroyed)
            return false;
        if (rig.IsHumanoid)
            return true;
        int mapped = 0;
        foreach (var node in HumanoidRig.RequiredBones)
            if (rig.Bones.ContainsKey(node))
                mapped++;
        return mapped * 2 >= HumanoidRig.RequiredBones.Length;
    }

    public static Slot? Build(World world, Slot studio, IReadOnlyList<Marker> markers)
    {
        var buffer = new List<Collider>();
        var parts = new List<(Marker Marker, List<Slot> Items)>();
        var taken = new List<Slot>();
        foreach (var marker in markers)
        {
            var items = At(world, studio, marker, buffer);
            // one thing goes to one part, the first marker that found it keeps it, so the head wins
            items.RemoveAll(item => Overlaps(item, taken));
            taken.AddRange(items);
            parts.Add((marker, items));
        }
        if (parts.Count == 0 || parts[0].Items.Count == 0)
        {
            LumoraLogger.Warn("AvatarStudio: nothing at the head marker - put the head object on it");
            return null;
        }

        var avatar = world.AddSpawnSlot(world.RootSlot, parts[0].Items[0].SlotName.Value is { Length: > 0 } name ? name : "Avatar");
        avatar.GlobalPosition = studio.GlobalPosition;
        avatar.GlobalRotation = studio.GlobalRotation;
        var form = avatar.AttachComponent<AvatarForm>();
        // nothing on it reads face shapes and there's no skeleton to guess legs from
        form.FaceSetUp.Value = true;
        form.BodyType.Value = AvatarBodyType.Biped;

        foreach (var (marker, items) in parts)
        {
            if (items.Count == 0 || marker.Slot is not { IsDestroyed: false } at)
                continue;
            var part = avatar.AddSlot(marker.Node.ToString());
            part.GlobalPosition = at.GlobalPosition;
            part.GlobalRotation = at.GlobalRotation;
            part.AttachComponent<AvatarPoseDriver>().Node.Value = marker.Node;
            foreach (var item in items)
            {
                foreach (var grab in new List<Grabbable>(OwnParts.Components<Grabbable>(item)))
                    grab.Destroy();
                foreach (var root in new List<ObjectRoot>(OwnParts.Components<ObjectRoot>(item)))
                    root.Destroy();
                // the studio maps a rig onto every skeleton it meets looking for a body. on a part that rig would send
                // the whole avatar through the body IK at equip
                foreach (var rig in new List<HumanoidRig>(OwnParts.Components<HumanoidRig>(item)))
                    rig.Destroy();
                item.SetParent(part, preserveGlobalTransform: true);
            }
            // the wearer would look out from inside it
            if (marker.Node == BodyNode.Head)
                part.AttachComponent<LocalViewOverride>().HideFromOwnView();
            else if (marker.Node is BodyNode.LeftHand or BodyNode.RightHand)
                BakeHand(part, marker);
        }

        var whole = avatar.AttachComponent<Grabbable>();
        whole.BlockWhenWorn.Value = true;
        form.EnsureEquipTarget();
        LumoraLogger.Debug($"AvatarStudio: made '{avatar.SlotName.Value}' with no rig from {parts.FindAll(p => p.Items.Count > 0).Count} part(s)");
        return avatar;
    }

    private static bool Overlaps(Slot item, List<Slot> taken)
    {
        foreach (var other in taken)
            if (ReferenceEquals(other, item) || item.IsDescendantOf(other) || other.IsDescendantOf(item))
                return true;
        return false;
    }

    // the hand part stands where the controller is held, so it is the grip. tool and grab anchors keep the offsets the
    // markers had from it
    private static void BakeHand(Slot part, in Marker marker)
    {
        bool left = marker.Node == BodyNode.LeftHand;
        var grip = part.AddSlot(left ? "LeftHandGrip" : "RightHandGrip");
        grip.AttachComponent<AvatarReferencePoint>().Kind.Value = left ? AvatarReferenceKind.LeftHandGrip : AvatarReferenceKind.RightHandGrip;
        Anchor(part, marker.Tool, left ? AvatarReferenceKind.LeftHandToolAnchor : AvatarReferenceKind.RightHandToolAnchor);
        Anchor(part, marker.Grab, left ? AvatarReferenceKind.LeftHandGrabAnchor : AvatarReferenceKind.RightHandGrabAnchor);
    }

    private static void Anchor(Slot part, Slot? from, AvatarReferenceKind kind)
    {
        if (from == null || from.IsDestroyed)
            return;
        var slot = part.AddSlot(kind.ToString());
        slot.LocalPosition.Value = part.GlobalPointToLocal(from.GlobalPosition);
        slot.LocalRotation.Value = (part.GlobalRotation.Inverse * from.GlobalRotation).Normalized;
        slot.AttachComponent<AvatarReferencePoint>().Kind.Value = kind;
    }

    // HEAD ALIGN
    // with no head bone the head things stand in for it, centre on the middle of them and square up with the axes they carry

    // sideways only, how high and how deep the eyes sit inside a box is the makers call
    public static void CenterSideways(Slot marker, List<Slot> items)
    {
        if (marker == null || marker.IsDestroyed || items.Count == 0)
            return;
        var box = BoundingBox.Empty;
        foreach (var item in items)
        {
            if (SlotBoundsHelper.TryComputeWorldBounds(item, out var bounds))
                box.Encapsulate(bounds);
            else
                box.Encapsulate(item.GlobalPosition);
        }
        if (box.IsEmpty)
            return;
        float sideways = marker.GlobalPointToLocal(box.Center).x;
        marker.GlobalPosition = marker.LocalPointToGlobal(new float3(sideways, 0f, 0f));
    }

    // the head things' axes nearest to fromWorld, added up, so one odd piece can't decide it alone
    public static void SnapAxis(Slot marker, List<Slot> items, float3 fromWorld, bool flattenLocalY, bool flattenLocalZ)
    {
        if (marker == null || marker.IsDestroyed || items.Count == 0 || fromWorld.LengthSquared < 1e-8f)
            return;
        fromWorld = fromWorld.Normalized;
        var sum = float3.Zero;
        foreach (var item in items)
            sum += ClosestAxis(item, fromWorld);
        if (sum.LengthSquared < 1e-8f)
            return;
        var local = marker.GlobalDirectionToLocal(sum.Normalized);
        if (flattenLocalY) local.y = 0f;
        if (flattenLocalZ) local.z = 0f;
        var toWorld = marker.LocalDirectionToGlobal(local);
        if (toWorld.LengthSquared < 1e-8f)
            return;
        marker.GlobalRotation = (FabrikSolver.FromToRotation(fromWorld, toWorld.Normalized) * marker.GlobalRotation).Normalized;
    }

    private static float3 ClosestAxis(Slot slot, float3 worldDir)
    {
        var rotation = slot.GlobalRotation;
        float3 best = worldDir;
        float bestDot = -1f;
        foreach (var axis in new[] { float3.Right, float3.Up, float3.Forward })
        {
            var world = rotation * axis;
            float dot = float3.Dot(world, worldDir);
            if (MathF.Abs(dot) > bestDot)
            {
                bestDot = MathF.Abs(dot);
                best = dot < 0f ? -world : world;
            }
        }
        return best.LengthSquared > 1e-8f ? best.Normalized : worldDir;
    }
}
