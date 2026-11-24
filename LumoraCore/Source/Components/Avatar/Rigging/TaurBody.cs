// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// Classify from bone geometry and hierarchy; use names only to exclude tails because taur limb names can resemble humanoid ones.
public static class TaurBody
{
    public sealed class Layout
    {
        // carries the persons spine and the front legs, the four-legged chest
        public Slot Junction = null!;
        // where the hind legs branch, the four-legged pelvis
        public Slot RearGirdle = null!;
        // root to ground end, by QuadLimbId
        public readonly Slot[][] Legs = new Slot[QuadLimb.Count][];
        // between the rear girdle and the junction, rear first
        public readonly List<Slot> Barrel = new();
        public readonly List<Slot> Tail = new();
        public float Height;
    }

    // ground band and foot size as shares of the standing height
    private const float GroundBand = 0.12f;
    private const float FootRadius = 0.06f;
    // a paw end this short against the whole leg is a toe under the paw
    private const float ToeShare = 0.15f;

    public static bool Looks(SkeletonBuilder skeleton, HumanoidRig? rig)
        => rig != null && TryFind(skeleton, rig, force: false, out _, out _);

    // a taur map = no head on the four-legged rig and the persons head above its chest
    public static bool IsTaurMap(QuadrupedRig? quad, HumanoidRig? rig)
    {
        if (quad == null || quad.IsDestroyed || rig == null || rig.IsDestroyed)
            return false;
        var chest = quad.TryGetBone(QuadNode.Chest);
        var head = rig.TryGetBone(BodyNode.Head);
        return chest != null && head != null && quad.TryGetBone(QuadNode.Head) == null && head.IsDescendantOf(chest);
    }

    public static bool Populate(QuadrupedRig quad, SkeletonBuilder skeleton, HumanoidRig rig, bool force)
    {
        if (quad == null || quad.IsDestroyed)
            return false;
        if (!TryFind(skeleton, rig, force, out var layout, out string why))
        {
            LumoraLogger.Debug("TaurBody: no taur layout, " + why);
            return false;
        }

        var map = new Dictionary<QuadNode, Slot>
        {
            [QuadNode.Chest] = layout.Junction,
            [QuadNode.Pelvis] = layout.RearGirdle,
        };
        for (int i = 0; i < layout.Barrel.Count && i < 4; i++)
            map[QuadNode.Spine0 + i] = layout.Barrel[i];
        for (int i = 0; i < layout.Tail.Count && i < 8; i++)
            map[QuadNode.Tail0 + i] = layout.Tail[i];
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (!MapLeg((QuadLimbId)i, layout.Legs[i], map))
            {
                LumoraLogger.Debug($"TaurBody: {(QuadLimbId)i} has no knee between root and ground");
                return false;
            }
        }
        quad.PopulateFromMap(map, System.Math.Min(layout.Tail.Count, 8));
        return quad.IsQuadruped;
    }

    // root, knee, maybe a cannon, the paw at the ground, and a toe when the last bone is a short stub under it
    private static bool MapLeg(QuadLimbId id, Slot[] chain, Dictionary<QuadNode, Slot> map)
    {
        if (chain == null || chain.Length < 3)
            return false;
        float total = 0f;
        for (int i = 0; i + 1 < chain.Length; i++)
            total += float3.Distance(chain[i].GlobalPosition, chain[i + 1].GlobalPosition);
        int paw = chain.Length - 1;
        if (chain.Length >= 4 && float3.Distance(chain[^1].GlobalPosition, chain[^2].GlobalPosition) < total * ToeShare)
            paw = chain.Length - 2;
        if (paw < 2)
            return false;
        map[QuadLimb.Segment(id, QuadLimb.SegUpper)] = chain[0];
        map[QuadLimb.Segment(id, QuadLimb.SegLower)] = chain[1];
        if (paw >= 3)
            map[QuadLimb.Segment(id, QuadLimb.SegCannon)] = chain[paw - 1];
        map[QuadLimb.Segment(id, QuadLimb.SegPaw)] = chain[paw];
        if (paw < chain.Length - 1)
            map[QuadLimb.Segment(id, QuadLimb.SegToe)] = chain[^1];
        return true;
    }

    // force means the studio said taur, take the four longest grounded limbs instead of refusing a fifth
    public static bool TryFind(SkeletonBuilder skeleton, HumanoidRig rig, bool force, out Layout layout, out string why)
    {
        layout = new Layout();
        why = "";
        if (skeleton == null || !skeleton.IsBuilt.Value || skeleton.BoneCount < 12 || rig == null)
        {
            why = "no skeleton or humanoid rig";
            return false;
        }

        var head = rig.TryGetBone(BodyNode.Head);
        var leftHand = rig.TryGetBone(BodyNode.LeftHand);
        var rightHand = rig.TryGetBone(BodyNode.RightHand);
        var leftUpper = rig.TryGetBone(BodyNode.LeftUpperArm);
        var rightUpper = rig.TryGetBone(BodyNode.RightUpperArm);
        if (head == null || leftHand == null || rightHand == null || leftUpper == null || rightUpper == null)
        {
            why = "the humanoid rig has no head and two arms";
            return false;
        }

        var bones = new HashSet<Slot>();
        for (int i = 0; i < skeleton.BoneCount && i < skeleton.BoneSlots.Count; i++)
        {
            var b = skeleton.BoneSlots[i];
            if (b != null && !b.IsDestroyed)
                bones.Add(b);
        }
        if (!bones.Contains(head))
        {
            why = "the head is not a skinned bone";
            return false;
        }

        float floor = float.MaxValue, top = float.MinValue;
        foreach (var b in bones)
        {
            float y = b.GlobalPosition.y;
            floor = MathF.Min(floor, y);
            top = MathF.Max(top, y);
        }
        float height = top - floor;
        if (height < 1e-3f)
        {
            why = "flat skeleton";
            return false;
        }
        layout.Height = height;

        // the person's own parts never count as legs
        var upper = new HashSet<Slot>();
        AddSubtree(head, bones, upper);
        AddSubtree(ArmRoot(rig, BodyNode.LeftShoulder, leftUpper), bones, upper);
        AddSubtree(ArmRoot(rig, BodyNode.RightShoulder, rightUpper), bones, upper);

        float band = height * GroundBand;
        if (leftHand.GlobalPosition.y - floor < band * 2f || rightHand.GlobalPosition.y - floor < band * 2f)
        {
            why = "the hands reach the ground";
            return false;
        }

        // grounded ends, grouped into feet
        var grounded = new List<Slot>();
        foreach (var b in bones)
        {
            if (upper.Contains(b) || b.GlobalPosition.y - floor > band || HasBoneChild(b, bones))
                continue;
            if ((b.SlotName.Value ?? "").ToLowerInvariant().Contains("tail", StringComparison.Ordinal))
                continue;
            grounded.Add(b);
        }
        var cluster = new Dictionary<Slot, int>();
        var clusterOf = new List<List<Slot>>();
        float footRadius = height * FootRadius;
        foreach (var leaf in grounded)
        {
            int found = -1;
            for (int c = 0; c < clusterOf.Count && found < 0; c++)
            {
                foreach (var other in clusterOf[c])
                {
                    if (Flat(leaf.GlobalPosition - other.GlobalPosition).Length < footRadius)
                    {
                        found = c;
                        break;
                    }
                }
            }
            if (found < 0)
            {
                found = clusterOf.Count;
                clusterOf.Add(new List<Slot>());
            }
            clusterOf[found].Add(leaf);
            cluster[leaf] = found;
        }
        if (clusterOf.Count < 4 || clusterOf.Count > 30 || (!force && clusterOf.Count != 4))
        {
            why = $"{clusterOf.Count} grounded limb ends, a taur stands on four";
            return false;
        }

        // which feet each bone carries
        var masks = new Dictionary<Slot, ulong>();
        foreach (var leaf in grounded)
        {
            ulong bit = 1UL << System.Math.Min(cluster[leaf], 63);
            for (var s = leaf; s != null && bones.Contains(s); s = s.Parent)
                masks[s] = masks.TryGetValue(s, out var m) ? m | bit : bit;
        }

        // each foot's leg runs up until its parent carries another foot
        var legs = new List<(Slot[] Chain, Slot Girdle, float Length)>();
        for (int c = 0; c < clusterOf.Count; c++)
        {
            Slot tip = clusterOf[c][0];
            foreach (var leaf in clusterOf[c])
                if (leaf.GlobalPosition.y < tip.GlobalPosition.y)
                    tip = leaf;
            ulong own = 1UL << System.Math.Min(c, 63);
            var chain = new List<Slot> { tip };
            var at = tip;
            while (at.Parent != null && bones.Contains(at.Parent) && (Mask(masks, at.Parent) & ~own) == 0)
            {
                at = at.Parent;
                chain.Add(at);
            }
            if (at.Parent == null || !bones.Contains(at.Parent))
            {
                why = $"leg '{tip.SlotName.Value}' runs to the skeleton root";
                return false;
            }
            chain.Reverse();
            float length = 0f;
            for (int i = 0; i + 1 < chain.Count; i++)
                length += float3.Distance(chain[i].GlobalPosition, chain[i + 1].GlobalPosition);
            legs.Add((chain.ToArray(), at.Parent, length));
        }
        if (legs.Count > 4)
        {
            legs.Sort((a, b) => b.Length.CompareTo(a.Length));
            legs.RemoveRange(4, legs.Count - 4);
        }

        // the junction, walking down from the head its the first bone that also carries feet
        Slot? junction = null;
        for (var child = head; child.Parent != null && bones.Contains(child.Parent); child = child.Parent)
        {
            var parent = child.Parent;
            if ((Mask(masks, parent) & ~Mask(masks, child)) != 0)
            {
                junction = parent;
                break;
            }
        }
        if (junction == null)
        {
            why = "nothing above the head carries legs";
            return false;
        }

        // front pair hangs off the junction, the rear pair off a girdle further back
        var front = new List<(Slot[] Chain, Slot Girdle, float Length)>();
        var rear = new List<(Slot[] Chain, Slot Girdle, float Length)>();
        foreach (var leg in legs)
        {
            if (leg.Girdle == junction)
                front.Add(leg);
            else
                rear.Add(leg);
        }
        if (front.Count != 2 || rear.Count != 2)
        {
            why = $"{front.Count} legs hang off the junction '{junction.SlotName.Value}' and {rear.Count} off other bones";
            return false;
        }
        var rearGirdle = CommonAncestor(rear[0].Chain[0], rear[1].Chain[0]);
        if (rearGirdle == null || rearGirdle == junction)
        {
            why = "the hind legs share no girdle";
            return false;
        }

        // the barrel joins the two girdles through the hierarchy, either way round
        var barrel = new List<Slot>();
        if (rearGirdle.IsDescendantOf(junction))
        {
            for (var s = rearGirdle.Parent; s != null && s != junction; s = s.Parent)
                barrel.Add(s);
        }
        else if (junction.IsDescendantOf(rearGirdle))
        {
            var path = new List<Slot>();
            for (var s = junction.Parent; s != null && s != rearGirdle; s = s.Parent)
                path.Add(s);
            path.Reverse();
            barrel.AddRange(path);
        }
        else
        {
            why = "the junction and the hind girdle are on separate branches";
            return false;
        }
        // hind end under the junction, no barrel bone can also carry the person
        if (rearGirdle.IsDescendantOf(junction) && IsOnHeadPath(barrel, head))
        {
            why = "the barrel runs through the person";
            return false;
        }

        // a person stands up off the junction, head well above it and both arms off the spine above it
        float3 rise = head.GlobalPosition - junction.GlobalPosition;
        if (rise.y < height * 0.25f || Flat(rise).Length > rise.y)
        {
            why = "the head is not above the junction";
            return false;
        }
        if (!leftUpper.IsDescendantOf(junction) || !rightUpper.IsDescendantOf(junction))
        {
            why = "the arms do not hang off the person's spine";
            return false;
        }
        float span = Flat(junction.GlobalPosition - rearGirdle.GlobalPosition).Length;
        if (span < height * 0.12f)
        {
            why = "the girdles stand on top of each other";
            return false;
        }

        // sides from the bodys own axis, front minus rear
        float3 frontCentre = (front[0].Chain[0].GlobalPosition + front[1].Chain[0].GlobalPosition) * 0.5f;
        float3 rearCentre = (rear[0].Chain[0].GlobalPosition + rear[1].Chain[0].GlobalPosition) * 0.5f;
        float3 forward = Flat(frontCentre - rearCentre);
        if (forward.LengthSquared < 1e-8f)
        {
            why = "no body axis";
            return false;
        }
        forward = forward.Normalized;
        float3 right = float3.Cross(forward, float3.Up).Normalized;
        if (!AssignSides(front, frontCentre, right, QuadLimbId.FrontLeft, QuadLimbId.FrontRight, layout)
            || !AssignSides(rear, rearCentre, right, QuadLimbId.RearLeft, QuadLimbId.RearRight, layout))
        {
            why = "a pair of legs is not left and right of the body";
            return false;
        }

        layout.Junction = junction;
        layout.RearGirdle = rearGirdle;
        layout.Barrel.AddRange(barrel);
        FindTail(rearGirdle, bones, layout.Tail);
        return true;
    }

    private static bool AssignSides(List<(Slot[] Chain, Slot Girdle, float Length)> pair, float3 centre, float3 right,
        QuadLimbId left, QuadLimbId rightId, Layout layout)
    {
        float a = float3.Dot(pair[0].Chain[0].GlobalPosition - centre, right);
        float b = float3.Dot(pair[1].Chain[0].GlobalPosition - centre, right);
        if (MathF.Abs(a - b) < 1e-4f)
            return false;
        bool firstLeft = a < b;
        layout.Legs[(int)left] = firstLeft ? pair[0].Chain : pair[1].Chain;
        layout.Legs[(int)rightId] = firstLeft ? pair[1].Chain : pair[0].Chain;
        return true;
    }

    private static void FindTail(Slot rearGirdle, HashSet<Slot> bones, List<Slot> into)
    {
        Slot? at = null;
        foreach (var child in rearGirdle.Children)
        {
            if (bones.Contains(child) && (child.SlotName.Value ?? "").ToLowerInvariant().Contains("tail", StringComparison.Ordinal))
            {
                at = child;
                break;
            }
        }
        while (at != null && into.Count < 8)
        {
            into.Add(at);
            Slot? next = null;
            foreach (var child in at.Children)
            {
                if (bones.Contains(child))
                {
                    next = child;
                    break;
                }
            }
            at = next;
        }
    }

    private static bool IsOnHeadPath(List<Slot> barrel, Slot head)
    {
        foreach (var b in barrel)
            if (head.IsDescendantOf(b))
                return true;
        return false;
    }

    private static Slot ArmRoot(HumanoidRig rig, BodyNode shoulderNode, Slot upperArm)
    {
        var shoulder = rig.TryGetBone(shoulderNode);
        return shoulder != null && upperArm.IsDescendantOf(shoulder) ? shoulder : upperArm;
    }

    private static void AddSubtree(Slot root, HashSet<Slot> bones, HashSet<Slot> into)
    {
        if (root == null || !into.Add(root))
            return;
        foreach (var child in root.Children)
            if (bones.Contains(child))
                AddSubtree(child, bones, into);
    }

    private static bool HasBoneChild(Slot b, HashSet<Slot> bones)
    {
        foreach (var child in b.Children)
            if (bones.Contains(child))
                return true;
        return false;
    }

    private static ulong Mask(Dictionary<Slot, ulong> masks, Slot s) => masks.TryGetValue(s, out var m) ? m : 0UL;

    private static Slot? CommonAncestor(Slot a, Slot b)
    {
        var seen = new HashSet<Slot>();
        for (var s = a.Parent; s != null; s = s.Parent)
            seen.Add(s);
        for (var s = b.Parent; s != null; s = s.Parent)
            if (seen.Contains(s))
                return s;
        return null;
    }

    private static float3 Flat(float3 v) => new(v.x, 0f, v.z);
}
