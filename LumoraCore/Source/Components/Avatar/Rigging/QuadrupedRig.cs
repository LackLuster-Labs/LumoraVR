// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// presence is the quadruped flag, a rig-kind field on HumanoidRig reorders MemberIndex on saved avatars
// forward is Sync<float3> + Sync<bool>, float3? has no SyncCoder entry and DataTreeCoder refuses it on save ffs
// map is a SyncObjectDictionary, a plain local dictionary comes back empty on a remote peer -xlinka
[ComponentCategory("Users/Avatar")]
public class QuadrupedRig : Component
{
    public readonly SyncObjectDictionary<QuadNode, SyncRef<Slot>> Bones = new();

    public readonly Sync<float3> ForwardAxis = new();

    public readonly Sync<bool> HasForwardAxis = new();

    public readonly Sync<int> TailBoneCount = new();

    // segments a limb can't solve without
    private static readonly int[] RequiredSegments = { QuadLimb.SegUpper, QuadLimb.SegLower, QuadLimb.SegPaw };

    public Slot TryGetBone(QuadNode node)
    {
        if (Bones.TryGetValue(node, out var reference) && reference.Target != null)
            return reference.Target!;
        return null!;
    }

    public Slot this[QuadNode node]
    {
        get => TryGetBone(node);
        set
        {
            if (value != null)
                SetBone(node, value);
            else
                Bones.Remove(node);
        }
    }

    private void SetBone(QuadNode node, Slot bone) => Bones.GetOrAdd(node).Target = bone;

    public Slot TryGetLimbBone(QuadLimbId limb, int segment)
        => TryGetBone(QuadLimb.Segment(limb, segment));

    // usable with upper, lower and paw. scapula, cannon and toe are optional
    public bool HasLimb(QuadLimbId limb)
    {
        for (int i = 0; i < RequiredSegments.Length; i++)
        {
            if (TryGetLimbBone(limb, RequiredSegments[i]) == null)
                return false;
        }
        return true;
    }

    public bool IsQuadruped
    {
        get
        {
            if (TryGetBone(QuadNode.Pelvis) == null || TryGetBone(QuadNode.Chest) == null)
                return false;
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                if (!HasLimb((QuadLimbId)i))
                    return false;
            }
            return true;
        }
    }

    // POPULATION

    public void PopulateFromSkeleton(SkeletonBuilder skeleton)
    {
        if (skeleton == null || !skeleton.IsBuilt.Value)
        {
            LumoraLogger.Warn("QuadrupedRig: Cannot populate from null or unbuilt skeleton");
            return;
        }

        // <NOIK> means two things on an animal. some models carry a humanoid rig next to the animal one and
        // tag the real legs so humanoid IK skips them, then the tagged bones and everything below are the
        // legs and untagged chains are ignored
        // otherwise the tag just keeps IK off a bone, same as on a humanoid
        // body bones can come from either, a rig with no tags still has to work - xlinka
        var anatomical = new HashSet<Slot>();
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            if (skeleton.BoneSlots[i] is { } tagged && HumanoidRig.IsExcludedFromIK(skeleton.BoneNames[i]))
                MarkSubtree(tagged, anatomical);
        }
        bool hasTaggedAnatomy = HoldsLegs(skeleton, anatomical);

        System.Array.Clear(_statedEnd, 0, _statedEnd.Length);
        var slots = new List<Slot>();
        var classified = new Dictionary<Slot, QuadNode>();
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            var boneSlot = skeleton.BoneSlots[i];
            if (boneSlot == null || (!hasTaggedAnatomy && HumanoidRig.IsExcludedFromIK(skeleton.BoneNames[i])))
                continue;

            var node = ClassifyBoneName(skeleton.BoneNames[i], out bool guessedEnd);
            slots.Add(boneSlot);
            classified[boneSlot] = node;
            if (!guessedEnd && QuadLimb.IsLimbNode(node))
                _statedEnd[(int)QuadLimb.LimbOf(node)] = true;
        }

        // pass 2 is depth-sorted so a parent is settled before its children read it, first match wins so a second
        // claim cant clobber a filled node. ties keep the skeleton's order, an unstable sort picked between two
        // bones at one depth differently from run to run
        var depth = new Dictionary<Slot, int>(slots.Count);
        var order = new Dictionary<Slot, int>(slots.Count);
        for (int i = 0; i < slots.Count; i++)
        {
            depth[slots[i]] = SlotDepth(slots[i]);
            order[slots[i]] = i;
        }
        slots.Sort((a, b) =>
        {
            int byDepth = depth[a].CompareTo(depth[b]);
            return byDepth != 0 ? byDepth : order[a].CompareTo(order[b]);
        });

        int tail = 0;
        foreach (var slot in slots)
        {
            var node = classified[slot];
            if (node == QuadNode.NONE)
                continue;

            if (Bones.ContainsKey(node) && QuadLimb.IsLimbNode(node))
            {
                var limb = QuadLimb.LimbOf(node);
                int seg = (int)node - (int)QuadLimb.Base(limb);
                var pushed = QuadNode.NONE;
                for (int next = seg + 1; next <= QuadLimb.SegToe; next++)
                {
                    var candidate = QuadLimb.Segment(limb, next);
                    if (!Bones.ContainsKey(candidate))
                    {
                        pushed = candidate;
                        break;
                    }
                }
                if (pushed == QuadNode.NONE)
                    continue;
                LumoraLogger.Debug($"QuadrupedRig: '{slot.SlotName.Value}' wanted {node} which was taken; "
                               + $"pushed down the chain to {pushed}");
                node = pushed;
            }
            else if (Bones.ContainsKey(node))
            {
                continue;
            }

            // a proxy limb chain for the humanoid rig must never claim an animal leg, its shallower than the anatomy
            // and pass 2 takes shallowest first so a foxs front-left upper leg ends up a biped passthrough bone. ffs
            // -xlinka
            if (hasTaggedAnatomy && QuadLimb.IsLimbNode(node) && !anatomical.Contains(slot))
                continue;

            SetBone(node, slot);
            if (node >= QuadNode.Tail0 && node <= QuadNode.Tail7)
                tail++;
        }

        tail = TailFromTree(slots, classified);
        TailBoneCount.Value = tail;

        if (!AdoptPawReferences())
            ResolveSidesGeometrically();

        FixGirdleAnchors();
        SpineFromTree();

        if (TryComputeForward(out var forward, out var measured))
            StoreForward(forward);

        LumoraLogger.Debug(
            $"QuadrupedRig: populated {Bones.Count} bones ({tail} tail), IsQuadruped={IsQuadruped}, "
            + $"forward={(HasForwardAxis.Value ? BodyForward.ToString() : "none")}");
        SnapshotAuthoredPose();

        LumoraLogger.Debug("QuadrupedRig: " + DescribeForward(in measured));
        LogGirdleSpan("populate");
        DumpRig();
    }

    // three legs or more among these bones, a leg being two of upper, lower and foot
    private static bool HoldsLegs(SkeletonBuilder skeleton, HashSet<Slot> bones)
    {
        if (bones.Count < 6)
            return false;
        var parts = new Dictionary<QuadLimbId, int>();
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            if (skeleton.BoneSlots[i] is not { } slot || !bones.Contains(slot))
                continue;
            var node = ClassifyBoneName(skeleton.BoneNames[i], out _);
            if (!QuadLimb.IsLimbNode(node))
                continue;
            var limb = QuadLimb.LimbOf(node);
            int segment = (int)node - (int)QuadLimb.Base(limb);
            if (segment is QuadLimb.SegUpper or QuadLimb.SegLower or QuadLimb.SegPaw)
                parts[limb] = (parts.TryGetValue(limb, out int had) ? had : 0) | 1 << segment;
        }
        int legs = 0;
        foreach (int had in parts.Values)
        {
            if (System.Numerics.BitOperations.PopCount((uint)had) >= 2)
                legs++;
        }
        return legs >= 3;
    }

    // true when the <NOIK> bones are the animals real legs, read from the bone map so every machine agrees
    private bool TagsAreAnatomy
    {
        get
        {
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                for (int segment = QuadLimb.SegScapula; segment <= QuadLimb.SegPaw; segment++)
                {
                    if (HumanoidRig.IsExcludedFromIK(TryGetLimbBone((QuadLimbId)i, segment)?.SlotName.Value))
                        return true;
                }
            }
            return false;
        }
    }

    // <NOIK> in the name keeps IK off a bone and it just follows its parent, except where the tag marks the real legs
    public bool LeavesOut(Slot? bone)
        => bone != null && HumanoidRig.IsExcludedFromIK(bone.SlotName.Value) && !TagsAreAnatomy;

    // map from the layout not the names, taur front legs are named like a persons
    // paw references still re-key the corners. forward = front girdle minus rear, no votes, the map knows which end
    // is which -xlinka
    public void PopulateFromMap(IReadOnlyDictionary<QuadNode, Slot> map, int tailCount)
    {
        Bones.Clear();
        foreach (var pair in map)
        {
            if (pair.Value != null && !pair.Value.IsDestroyed)
                SetBone(pair.Key, pair.Value);
        }
        for (int i = 0; i < QuadLimb.Count; i++)
            _statedEnd[i] = true;
        TailBoneCount.Value = tailCount;
        AdoptPawReferences();
        if (TryGetGirdle(front: true, out float3 front, out _, out _, out _)
            && TryGetGirdle(front: false, out float3 rear, out _, out _, out _))
        {
            float3 axis = front - rear;
            axis.y = 0f;
            if (axis.LengthSquared > 1e-8f)
                StoreForward(axis.Normalized);
        }
        SnapshotAuthoredPose();
        LumoraLogger.Debug($"QuadrupedRig: mapped {Bones.Count} bones from the layout, IsQuadruped={IsQuadruped}, forward={BodyForward}");
        DumpRig();
    }

    private const char NewLine = (char)10;
    private const char Quote = (char)39;

    private void DumpRig()
    {
        if (!LumoraLogger.EnableDebug)
            return;
        var sb = new System.Text.StringBuilder();
        sb.Append("QuadrupedRig DUMP: ").Append(Bones.Count).Append(" bones, IsQuadruped=").Append(IsQuadruped);

        void Line(string label, Slot? bone)
        {
            sb.Append(NewLine).Append("  ").Append(label.PadRight(22));
            if (bone == null || bone.IsDestroyed)
            {
                sb.Append("(unmapped)");
                return;
            }
            var g = bone.GlobalPosition;
            var l = bone.LocalPosition.Value;
            sb.Append(Quote).Append(bone.SlotName.Value).Append(Quote)
              .Append(" world=(").Append(g.x.ToString("F3")).Append(", ").Append(g.y.ToString("F3")).Append(", ").Append(g.z.ToString("F3")).Append(')')
              .Append(" local=(").Append(l.x.ToString("F3")).Append(", ").Append(l.y.ToString("F3")).Append(", ").Append(l.z.ToString("F3")).Append(')')
              .Append(" parent='").Append(bone.Parent?.SlotName.Value ?? "none").Append(Quote);
        }

        sb.Append(NewLine).Append(" SPINE");
        Line("Pelvis", TryGetBone(QuadNode.Pelvis));
        Line("Spine0", TryGetBone(QuadNode.Spine0));
        Line("Spine1", TryGetBone(QuadNode.Spine1));
        Line("Spine2", TryGetBone(QuadNode.Spine2));
        Line("Spine3", TryGetBone(QuadNode.Spine3));
        Line("Chest", TryGetBone(QuadNode.Chest));

        sb.Append(NewLine).Append(" NECK");
        Line("Neck0", TryGetBone(QuadNode.Neck0));
        Line("Neck1", TryGetBone(QuadNode.Neck1));
        Line("Neck2", TryGetBone(QuadNode.Neck2));
        Line("Head", TryGetBone(QuadNode.Head));
        Line("Jaw", TryGetBone(QuadNode.Jaw));

        string[] segNames = { "Scapula", "Upper", "Lower", "Cannon", "Paw", "Toe" };
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var id = (QuadLimbId)i;
            sb.Append(NewLine).Append(" ").Append(QuadLimb.Name(id))
              .Append(_statedEnd[i] ? " (end STATED by name)" : " (end guessed)");
            for (int seg = 0; seg < QuadLimb.SegmentsPerLimb; seg++)
                Line(segNames[seg], TryGetLimbBone(id, seg));
        }

        sb.Append(NewLine).Append(" GIRDLES");
        if (TryGetGirdle(front: true, out float3 fc, out float ft, out _, out _)
            && TryGetGirdle(front: false, out float3 rc, out float rt, out _, out _))
        {
            float3 span = fc - rc;
            float3 flat = new float3(span.x, 0f, span.z);
            sb.Append(NewLine).Append("  front centre=(").Append(fc.x.ToString("F3")).Append(", ").Append(fc.y.ToString("F3")).Append(", ").Append(fc.z.ToString("F3"))
              .Append(") track=").Append(ft.ToString("F3"));
            sb.Append(NewLine).Append("  rear  centre=(").Append(rc.x.ToString("F3")).Append(", ").Append(rc.y.ToString("F3")).Append(", ").Append(rc.z.ToString("F3"))
              .Append(") track=").Append(rt.ToString("F3"));
            sb.Append(NewLine).Append("  separation horizontal=").Append(flat.Length.ToString("F3"))
              .Append(" vertical=").Append((fc.y - rc.y).ToString("F3"))
              .Append("  (a standing quadruped has the two girdles at similar heights)");
        }
        else
        {
            sb.Append(NewLine).Append("  one or both girdles unresolved");
        }

        var root = Slot;
        if (root != null && !root.IsDestroyed)
        {
            var rp = root.GlobalPosition;
            sb.Append(NewLine).Append(" ROOT '").Append(root.SlotName.Value).Append("' world=(")
              .Append(rp.x.ToString("F3")).Append(", ").Append(rp.y.ToString("F3")).Append(", ").Append(rp.z.ToString("F3"))
              .Append(") scale=").Append(root.GlobalScale.x.ToString("F3"));
        }

        LumoraLogger.Debug(sb.ToString());
    }

    private readonly bool[] _statedEnd = new bool[QuadLimb.Count];

    // the tail down the bone tree from its first tail bone, a root bone and an unnumbered one both read as the first
    // and the second got dropped, a gap in the middle of the chain. returns how many
    private int TailFromTree(List<Slot> byDepth, Dictionary<Slot, QuadNode> classified)
    {
        Slot? start = null;
        foreach (var slot in byDepth)
        {
            var node = classified[slot];
            if (node >= QuadNode.Tail0 && node <= QuadNode.Tail7)
            {
                start = slot;
                break;
            }
        }
        for (var node = QuadNode.Tail0; node <= QuadNode.Tail7; node++)
            Bones.Remove(node);
        int count = 0;
        for (var bone = start; bone != null && count <= QuadNode.Tail7 - QuadNode.Tail0; count++)
        {
            SetBone(QuadNode.Tail0 + count, bone);
            Slot? next = null;
            int most = -1;
            foreach (var child in bone.Children)
            {
                if (!classified.TryGetValue(child, out var kind) || kind < QuadNode.Tail0 || kind > QuadNode.Tail7)
                    continue;
                int size = SubtreeSize(child);
                if (size > most)
                {
                    most = size;
                    next = child;
                }
            }
            bone = next;
        }
        return count;
    }

    private static int SubtreeSize(Slot slot)
    {
        int size = 1;
        foreach (var child in slot.Children)
            size += SubtreeSize(child);
        return size;
    }

    // choose spine bones on the path between girdles so similarly named accessory chains cannot win - xlinka
    private void SpineFromTree()
    {
        var pelvis = TryGetBone(QuadNode.Pelvis);
        var chest = TryGetBone(QuadNode.Chest);
        if (pelvis == null || chest == null || pelvis == chest)
            return;
        var path = new List<Slot>();
        bool chestFirst = pelvis.IsDescendantOf(chest);
        if (!chestFirst && !chest.IsDescendantOf(pelvis))
            return;
        var top = chestFirst ? chest : pelvis;
        for (var bone = (chestFirst ? pelvis : chest).Parent; bone != null && bone != top; bone = bone.Parent)
        {
            if (!LeavesOut(bone))
                path.Add(bone);
        }
        if (!chestFirst)
            path.Reverse();
        for (var node = QuadNode.Spine0; node <= QuadNode.Spine3; node++)
            Bones.Remove(node);
        // pelvis end first, more than four keeps the four nearest the pelvis, the solver walks the tree anyway
        for (int i = 0; i < path.Count && i <= QuadNode.Spine3 - QuadNode.Spine0; i++)
            SetBone(QuadNode.Spine0 + i, path[i]);
    }

    private static void MarkSubtree(Slot root, HashSet<Slot> into)
    {
        if (root == null || root.IsDestroyed || !into.Add(root))
            return;
        foreach (var child in root.Children)
            MarkSubtree(child, into);
    }

    private static int SlotDepth(Slot slot)
    {
        int depth = 0;
        var cursor = slot?.Parent;
        while (cursor != null)
        {
            depth++;
            cursor = cursor.Parent;
        }
        return depth;
    }

    public static QuadNode ClassifyBoneName(string name, out bool ambiguous)
    {
        ambiguous = false;
        if (string.IsNullOrWhiteSpace(name))
            return QuadNode.NONE;

        string n = name.ToLowerInvariant();

        // author tags like <NOIK> or <color=...> are markup, strip them before matching or "<noik> thigh.l" reads as
        // a helper bone because it contains "ik", and no segment -xlinka
        n = StripTags(n);

        // twist/helper bones are never IK targets. "ik" has to be a whole token, loose it eats any name with those
        // two letters
        if (n.Contains("twist") || n.Contains("helper") || HasToken(n, "ik") || HasToken(n, "roll"))
            return QuadNode.NONE;

        // centre line first, no side, a limb word would catch them otherwise
        if (Has(n, "jaw", "mandible", "chin"))
            return QuadNode.Jaw;
        if (Has(n, "head", "skull", "cranium"))
            return QuadNode.Head;
        if (Has(n, "tail"))
            return TailIndexed(n);
        if (Has(n, "neck", "cervical"))
            return NeckIndexed(n);
        if (Has(n, "chest", "ribcage", "thorax", "withers", "upperbody"))
            return QuadNode.Chest;
        // sided hip is a limb bone, "HipDip.L" carries the left thigh. as pelvis it loses the real one and leaves
        // that hip unsolved -xlinka
        bool sidedHip = Has(n, "hip") && (EndsWithSide(n, 'l') || EndsWithSide(n, 'r'));
        if (!sidedHip && Has(n, "pelvis", "hips", "hip", "croup", "sacrum", "root"))
            return n.Contains("root") && !n.Contains("hip") ? QuadNode.Root : QuadNode.Pelvis;
        if (Has(n, "spine", "back", "lumbar", "thoracic"))
            return SpineIndexed(n);

        int segment = ClassifySegment(n);
        if (segment < 0)
            return QuadNode.NONE;

        bool front = LooksFront(n, segment, out bool statedEnd);
        bool left = LooksLeft(n);
        ambiguous = !statedEnd;

        var limb = front
            ? (left ? QuadLimbId.FrontLeft : QuadLimbId.FrontRight)
            : (left ? QuadLimbId.RearLeft : QuadLimbId.RearRight);
        return QuadLimb.Segment(limb, segment);
    }

    private static string StripTags(string n)
    {
        if (n.IndexOf('<') < 0)
            return n;
        var sb = new System.Text.StringBuilder(n.Length);
        int depth = 0;
        foreach (char c in n)
        {
            if (c == '<') { depth++; continue; }
            if (c == '>') { if (depth > 0) depth--; continue; }
            if (depth == 0) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    // word delimited by non-letters, "ik" matches "hand.ik" and "ik_target", not "noik" or "spike"
    private static bool HasToken(string n, string word)
    {
        int from = 0;
        while (true)
        {
            int at = n.IndexOf(word, from, StringComparison.Ordinal);
            if (at < 0)
                return false;
            bool leftOk = at == 0 || !char.IsLetter(n[at - 1]);
            int end = at + word.Length;
            bool rightOk = end >= n.Length || !char.IsLetter(n[end]);
            if (leftOk && rightOk)
                return true;
            from = at + 1;
        }
    }

    private static bool Has(string n, params string[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            if (n.Contains(words[i], StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static int ClassifySegment(string n)
    {
        if (Has(n, "toe", "digit", "phalanx", "phalange"))
            return QuadLimb.SegToe;
        if (Has(n, "paw", "hoof", "foot", "hand", "ankle", "wrist"))
            return QuadLimb.SegPaw;
        if (Has(n, "cannon", "metacarpal", "metatarsal", "pastern", "metapodium"))
            return QuadLimb.SegCannon;
        if (Has(n, "hock", "tarsus", "carpus", "shin", "tibia", "radius", "ulna", "calf", "forearm", "lowerleg", "lowerarm", "knee", "elbow"))
            return QuadLimb.SegLower;
        if (Has(n, "thigh", "femur", "humerus", "upperleg", "upperarm", "upperlimb"))
            return QuadLimb.SegUpper;
        // hip bones arent chain segments, as a rear scapula the solvers swing moves the hip and the rear roots split
        // 20 cm
        // QuadrupedIK.SymmetriseGirdles levels the hip through the thighs parent, outside the solve -xlinka
        if (Has(n, "scapula", "clavicle", "shoulder", "collar"))
            return QuadLimb.SegScapula;
        // bare "leg"/"arm" = upper segment, topology sorts it
        if (Has(n, "leg", "arm", "limb"))
            return QuadLimb.SegUpper;
        return -1;
    }

    private static bool LooksFront(string n, int segment) => LooksFront(n, segment, out _);

    // `stated` = the name states which end, vs a fall-through guess. only the guess can be overruled by the geometric
    // pass -xlinka
    private static bool LooksFront(string n, int segment, out bool stated)
    {
        stated = true;
        if (Has(n, "front", "fore", "anterior"))
            return true;
        if (Has(n, "rear", "hind", "back", "posterior"))
            return false;

        // leading "f." / "b.", paw and toe bones abbreviate this way when the parent has the limb word, "F.ToeOut1.L"
        // under ForePaw
        // start only and followed by a separator so a name merely starting with those letters doesnt match
        if (StartsWithSideTag(n, 'f'))
            return true;
        if (StartsWithSideTag(n, 'b'))
            return false;
        // no fore/hind word, go by limb anatomy names
        if (Has(n, "humerus", "radius", "ulna", "carpus", "metacarpal", "scapula", "clavicle", "forearm", "hand", "arm"))
            return true;
        if (Has(n, "femur", "tibia", "fibula", "tarsus", "hock", "metatarsal", "thigh", "shin", "calf"))
            return false;

        // only branch the geometry may overrule
        stated = false;
        return segment <= QuadLimb.SegUpper;
    }

    private static bool StartsWithSideTag(string n, char tag)
        => n.Length >= 2 && char.ToLowerInvariant(n[0]) == tag
           && (n[1] == '.' || n[1] == '_' || n[1] == '-');

    private static bool LooksLeft(string n)
    {
        // suffix forms first, ".l", "_l", "-l", " l", what Blender rigs use, then the spelled-out word
        // never a loose "l", it matches "pelvis"
        if (EndsWithSide(n, 'l'))
            return true;
        if (EndsWithSide(n, 'r'))
            return false;
        if (Has(n, "left"))
            return true;
        if (Has(n, "right"))
            return false;
        return true;
    }

    private static bool EndsWithSide(string n, char side)
    {
        for (int i = n.Length - 1; i >= 1; i--)
        {
            char c = n[i];
            if (char.IsDigit(c) || c == '.' || c == '_' || c == '-' || c == ' ')
                continue;
            return char.ToLowerInvariant(c) == side
                   && (n[i - 1] == '.' || n[i - 1] == '_' || n[i - 1] == '-' || n[i - 1] == ' ');
        }
        return false;
    }

    private static QuadNode SpineIndexed(string n) => (QuadNode)((int)QuadNode.Spine0 + ChainIndex(n, 3));

    private static QuadNode NeckIndexed(string n) => (QuadNode)((int)QuadNode.Neck0 + ChainIndex(n, 2));

    private static QuadNode TailIndexed(string n) => (QuadNode)((int)QuadNode.Tail0 + ChainIndex(n, 7));

    // trailing digits pick the chain position, "Spine.002" -> 2, unnumbered = 0 and pass 2s first match keeps the
    // shallowest there
    private static int ChainIndex(string n, int max)
    {
        int end = n.Length;
        int start = end;
        while (start > 0 && char.IsDigit(n[start - 1]))
            start--;
        if (start == end)
            return 0;
        if (!int.TryParse(n.AsSpan(start, end - start), out int value))
            return 0;
        // Blender numbers duplicates from .001, so a chain usually reads 0,1,2 with the root unnumbered
        return System.Math.Clamp(value, 0, max);
    }

    private bool AdoptPawReferences()
    {
        var refs = new Slot?[QuadLimb.Count];
        var host = Slot;
        if (host == null || host.IsDestroyed)
            return false;

        foreach (var point in OwnParts.Components<AvatarReferencePoint>(host))
        {
            if (point == null || point.IsDestroyed || point.Slot == null)
                continue;
            switch (point.Kind.Value)
            {
                case AvatarReferenceKind.FrontLeftPaw: refs[(int)QuadLimbId.FrontLeft] ??= point.Slot; break;
                case AvatarReferenceKind.FrontRightPaw: refs[(int)QuadLimbId.FrontRight] ??= point.Slot; break;
                case AvatarReferenceKind.RearLeftPaw: refs[(int)QuadLimbId.RearLeft] ??= point.Slot; break;
                case AvatarReferenceKind.RearRightPaw: refs[(int)QuadLimbId.RearRight] ??= point.Slot; break;
            }
        }

        var chains = new Slot?[QuadLimb.Count][];
        var paws = new Slot?[QuadLimb.Count];
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (refs[i] == null || refs[i]!.IsDestroyed)
                return false;

            var limb = (QuadLimbId)i;
            chains[i] = new Slot?[QuadLimb.SegmentsPerLimb];
            for (int seg = 0; seg < QuadLimb.SegmentsPerLimb; seg++)
                chains[i][seg] = TryGetLimbBone(limb, seg);

            paws[i] = TryGetLimbBone(limb, QuadLimb.SegPaw)
                      ?? TryGetLimbBone(limb, QuadLimb.SegCannon)
                      ?? TryGetLimbBone(limb, QuadLimb.SegLower);
            if (paws[i] == null || paws[i]!.IsDestroyed)
                return false;
        }

        // corner -> the limb currently holding the nearest paw
        var take = new int[QuadLimb.Count];
        var used = new bool[QuadLimb.Count];
        for (int corner = 0; corner < QuadLimb.Count; corner++)
        {
            float best = float.MaxValue;
            int pick = -1;
            for (int limb = 0; limb < QuadLimb.Count; limb++)
            {
                if (used[limb])
                    continue;
                float d = (paws[limb]!.GlobalPosition - refs[corner]!.GlobalPosition).LengthSquared;
                if (d < best)
                {
                    best = d;
                    pick = limb;
                }
            }
            if (pick < 0)
                return false;
            take[corner] = pick;
            used[pick] = true;
        }

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            for (int seg = 0; seg < QuadLimb.SegmentsPerLimb; seg++)
                Bones.Remove(QuadLimb.Segment((QuadLimbId)i, seg));
        }
        var moves = new System.Text.StringBuilder();
        for (int corner = 0; corner < QuadLimb.Count; corner++)
        {
            int from = take[corner];
            for (int seg = 0; seg < QuadLimb.SegmentsPerLimb; seg++)
            {
                var bone = chains[from][seg];
                if (bone != null && !bone.IsDestroyed)
                    SetBone(QuadLimb.Segment((QuadLimbId)corner, seg), bone);
            }
            _statedEnd[corner] = true;
            if (corner > 0) moves.Append(", ");
            moves.Append((QuadLimbId)from).Append("->").Append((QuadLimbId)corner);
        }

        LumoraLogger.Debug($"QuadrupedRig: limbs keyed from the authored paw references; {moves}");
        return true;
    }

    // rigs may ship a humanoid proxy chain beside the real anatomy, why not, so girdles come from limb root midpoints
    // only replaces a mapping measurably worse than the candidate -xlinka
    private void FixGirdleAnchors()
    {
        if (!TryGetGirdle(front: true, out float3 frontCentre, out _, out _, out _))
            return;
        if (!TryGetGirdle(front: false, out float3 rearCentre, out _, out _, out _))
            return;

        Reanchor(QuadNode.Chest, LimbBranchPoint(QuadLimbId.FrontLeft, QuadLimbId.FrontRight), frontCentre, "chest");
        Reanchor(QuadNode.Pelvis, LimbBranchPoint(QuadLimbId.RearLeft, QuadLimbId.RearRight), rearCentre, "pelvis");
    }

    private void Reanchor(QuadNode node, Slot? candidate, float3 girdle, string label)
    {
        if (candidate == null || candidate.IsDestroyed)
            return;

        var current = TryGetBone(node);
        if (current != null && !current.IsDestroyed)
        {
            float now = (current.GlobalPosition - girdle).LengthSquared;
            float then = (candidate.GlobalPosition - girdle).LengthSquared;
            if (now <= then)
                return;

            LumoraLogger.Debug(
                $"QuadrupedRig: {label} re-anchored from '{current.SlotName.Value}' to '{candidate.SlotName.Value}'; "
                + $"it sat {MathF.Sqrt(now):F3} from its girdle and the branch point sits {MathF.Sqrt(then):F3}");
        }

        // never two nodes on one slot, the spine chain gets a zero-length segment
        for (var spine = QuadNode.Spine0; spine <= QuadNode.Spine3; spine++)
        {
            if (TryGetBone(spine) == candidate)
                Bones.Remove(spine);
        }

        SetBone(node, candidate);
    }

    // common ancestor bone of a limb pair
    private Slot? LimbBranchPoint(QuadLimbId a, QuadLimbId b)
    {
        var left = FirstMappedSegment(a);
        var right = FirstMappedSegment(b);
        if (left == null || right == null)
            return null;

        var seen = new HashSet<Slot>();
        for (var s = left.Parent; s != null && seen.Count < 32; s = s.Parent)
            seen.Add(s);
        for (var s = right.Parent; s != null; s = s.Parent)
        {
            if (seen.Contains(s) && !LeavesOut(s))
                return s;
        }
        return null;
    }

    private Slot? FirstMappedSegment(QuadLimbId limb)
    {
        for (int seg = 0; seg < QuadLimb.SegmentsPerLimb; seg++)
        {
            var bone = TryGetLimbBone(limb, seg);
            if (bone != null && !bone.IsDestroyed)
                return bone;
        }
        return null;
    }

    public void LogGirdleSpan(string stage)
    {
        if (!LumoraLogger.EnableDebug)
            return;
        if (!TryGetGirdle(front: true, out float3 front, out float frontTrack, out _, out _)
            || !TryGetGirdle(front: false, out float3 rear, out float rearTrack, out _, out _))
        {
            LumoraLogger.Debug($"QuadrupedRig SPAN [{stage}]: girdles unresolved");
            return;
        }

        float3 gap = front - rear;
        gap.y = 0f;
        float scale = Slot != null && !Slot.IsDestroyed ? Slot.GlobalScale.x : 1f;
        LumoraLogger.Debug($"QuadrupedRig SPAN [{stage}] rig#{ReferenceID} on '{Slot?.SlotName.Value}' "
                       + $"bones={Bones.Count} drivenFL={Driven(LimbRoot(QuadLimbId.FrontLeft))} "
                       + $"drivenRL={Driven(LimbRoot(QuadLimbId.RearLeft))} "
                       + $"frontRoot='{LimbRoot(QuadLimbId.FrontLeft)?.SlotName.Value}' "
                       + $"rearRoot='{LimbRoot(QuadLimbId.RearLeft)?.SlotName.Value}': "
                       + $"horiz={gap.Length:F3} vert={(front.y - rear.y):F3} "
                       + $"front={front} rear={rear} tracks={frontTrack:F3}/{rearTrack:F3} rootScale={scale:F3}");
    }

    // authored pose, captured before anything writes these bones. a packages orphaned drive links overwrite the bones
    // and releasing the links doesnt restore it -xlinka
    private readonly Dictionary<Slot, (float3 Position, floatQ Rotation)> _authoredPose = new();

    private void SnapshotAuthoredPose()
    {
        _authoredPose.Clear();
        foreach (var bone in GetPoseBones())
            _authoredPose[bone] = (bone.LocalPosition.Value, bone.LocalRotation.Value);
    }

    // includes connecting bones up to the shared skeleton root, never the avatar slot
    internal HashSet<Slot> GetPoseBones()
    {
        var mapped = new HashSet<Slot>();
        foreach (var node in Bones.Keys)
        {
            var bone = TryGetBone(node);
            if (bone != null && !bone.IsDestroyed)
                mapped.Add(bone);
        }
        var result = new HashSet<Slot>(mapped);
        Slot? common = null;
        foreach (var bone in mapped)
        {
            if (common == null)
                common = bone;
            while (common != null)
            {
                bool contains = false;
                for (var ancestor = bone; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (ancestor != common)
                        continue;
                    contains = true;
                    break;
                }
                if (contains)
                    break;
                common = common.Parent;
            }
        }
        foreach (var bone in mapped)
        {
            if (bone == common)
                continue;
            for (var parent = bone.Parent; parent != null; parent = parent.Parent)
            {
                if (parent == Slot)
                    break;
                if (!LeavesOut(parent))
                    result.Add(parent);
                if (parent == common)
                    break;
            }
        }
        return result;
    }

    // skips driven bones, writes through a live link are silent no-ops
    // forced, a locally driven bone reads authored here and a plain set skips it so peers keep the saved value
    // -xlinka
    public int RestoreAuthoredPose()
    {
        int restored = 0;
        // real writes, on someone elses body theyre refused and theirs to make -xlinka
        bool theirs = Slot?.ActiveUserRoot?.ActiveUser is { } wearer && wearer != World?.LocalUser;
        foreach (var pair in _authoredPose)
        {
            var bone = pair.Key;
            if (bone == null || bone.IsDestroyed)
                continue;
            if (bone.LocalPosition.IsDriven || bone.LocalRotation.IsDriven)
                continue;

            if (!theirs)
            {
                bone.LocalPosition.ForceSet(pair.Value.Position);
                bone.LocalRotation.ForceSet(pair.Value.Rotation);
            }
            restored++;
        }
        return restored;
    }

    // reports what DRIVES this bones transform, a driver moves it with no pose-writing call site involved -xlinka
    private static string Driven(Slot? bone)
    {
        if (bone == null || bone.IsDestroyed)
            return "n/a";
        return $"{(bone.LocalPosition.IsDriven ? "P" : "-")}{(bone.LocalRotation.IsDriven ? "R" : "-")}{(bone.LocalScale.IsDriven ? "S" : "-")}";
    }

    // GEOMETRY

    public void ResolveSidesGeometrically()
    {
        var roots = new Slot?[QuadLimb.Count];
        var chains = new Slot?[QuadLimb.Count][];
        int mapped = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var limb = (QuadLimbId)i;
            chains[i] = new Slot?[QuadLimb.SegmentsPerLimb];
            for (int s = 0; s < QuadLimb.SegmentsPerLimb; s++)
                chains[i][s] = TryGetLimbBone(limb, s);
            roots[i] = chains[i][QuadLimb.SegUpper] ?? chains[i][QuadLimb.SegScapula];
            if (roots[i] != null && !roots[i]!.IsDestroyed)
                mapped++;
        }

        // needs all four corners, with three the centroid sits off to one side and the 2/2 split cant be checked so
        // leave the labels alone
        if (mapped < QuadLimb.Count)
        {
            LumoraLogger.Warn($"QuadrupedRig: geometric side resolve skipped, only {mapped}/4 limb roots mapped; "
                            + $"keeping authored labels ({DescribeRoots(roots)})");
            return;
        }

        float3 centre = float3.Zero;
        for (int i = 0; i < QuadLimb.Count; i++)
            centre += roots[i]!.GlobalPosition;
        centre /= QuadLimb.Count;

        Span<float3> candidates = stackalloc float3[2];
        int candidateCount = 0;

        var pelvis = TryGetBone(QuadNode.Pelvis);
        var chest = TryGetBone(QuadNode.Chest);
        if (pelvis != null && chest != null && !pelvis.IsDestroyed && !chest.IsDestroyed)
        {
            float3 spine = chest.GlobalPosition - pelvis.GlobalPosition;
            spine.y = 0f;
            if (spine.LengthSquared > 1e-8f)
                candidates[candidateCount++] = spine.Normalized;
        }

        if (TrySpreadAxis(roots, centre, out float3 spread))
            candidates[candidateCount++] = spread;

        float3 forward = float3.Zero;
        float3 right = float3.Zero;
        var target = new QuadLimbId[QuadLimb.Count];
        bool haveSplit = false;

        for (int c = 0; c < candidateCount && !haveSplit; c++)
        {
            float3 axis = candidates[c];

            // sign from the same vote as TryComputeForward so the re-key and stored forward cant differ on the head
            // end
            // only markers past the limb spread count, a Head bone over a girdle is noise. chest-pelvis is last
            // resort -xlinka
            float minProj = float.MaxValue, maxProj = float.MinValue;
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                float t = float3.Dot(roots[i]!.GlobalPosition - centre, axis);
                minProj = MathF.Min(minProj, t);
                maxProj = MathF.Max(maxProj, t);
            }
            var probe = default(ForwardMeasurement);
            int signVote = VoteSign(axis, centre, MathF.Max((maxProj - minProj) * 0.5f, 1e-3f), ref probe);
            if (signVote < 0)
            {
                axis = -axis;
            }
            else if (signVote == 0
                     && pelvis != null && chest != null && !pelvis.IsDestroyed && !chest.IsDestroyed)
            {
                float3 sign = chest.GlobalPosition - pelvis.GlobalPosition;
                sign.y = 0f;
                if (sign.LengthSquared > 1e-8f && float3.Dot(sign.Normalized, axis) < 0f)
                    axis = -axis;
            }

            float3 axisRight = float3.Cross(axis, float3.Up);
            if (axisRight.LengthSquared < 1e-8f)
                continue;
            axisRight = axisRight.Normalized;

            int frontCount = 0, leftCount = 0;
            var attempt = new QuadLimbId[QuadLimb.Count];
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                float3 offset = roots[i]!.GlobalPosition - centre;
                bool front = float3.Dot(offset, axis) > 0f;
                bool left = float3.Dot(offset, axisRight) < 0f;
                if (front) frontCount++;
                if (left) leftCount++;
                attempt[i] = front
                    ? (left ? QuadLimbId.FrontLeft : QuadLimbId.FrontRight)
                    : (left ? QuadLimbId.RearLeft : QuadLimbId.RearRight);
            }

            if (frontCount != 2 || leftCount != 2)
                continue;

            bool contradictsNames = false;
            for (int i = 0; i < QuadLimb.Count && !contradictsNames; i++)
            {
                if (_statedEnd[i] && QuadLimb.IsFront(attempt[i]) != QuadLimb.IsFront((QuadLimbId)i))
                    contradictsNames = true;
            }
            if (contradictsNames)
                continue;

            var used = new bool[QuadLimb.Count];
            bool permutation = true;
            for (int i = 0; i < QuadLimb.Count && permutation; i++)
            {
                if (used[(int)attempt[i]])
                    permutation = false;
                else
                    used[(int)attempt[i]] = true;
            }
            if (!permutation)
                continue;

            forward = axis;
            right = axisRight;
            attempt.CopyTo(target, 0);
            haveSplit = true;
        }

        if (!haveSplit)
        {
            int stated = 0;
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                if (_statedEnd[i]) stated++;
            }
            LumoraLogger.Warn("QuadrupedRig: no body axis split the limbs two-and-two without contradicting the "
                            + $"names, keeping authored labels; {stated}/4 limbs named an end; "
                            + $"centre={centre} ({DescribeRoots(roots)})");
            return;
        }

        bool changed = false;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (target[i] != (QuadLimbId)i)
                changed = true;
        }

        if (!changed)
            return;

        var moves = new System.Text.StringBuilder();
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (i > 0) moves.Append(", ");
            moves.Append((QuadLimbId)i).Append("->").Append(target[i]);
        }
        LumoraLogger.Debug($"QuadrupedRig: re-keying limbs from geometry, forward={forward} right={right}; {moves}; "
                       + DescribeRoots(roots));

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            for (int s = 0; s < QuadLimb.SegmentsPerLimb; s++)
                Bones.Remove(QuadLimb.Segment((QuadLimbId)i, s));
        }
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            for (int s = 0; s < QuadLimb.SegmentsPerLimb; s++)
            {
                var bone = chains[i][s];
                if (bone != null && !bone.IsDestroyed)
                    SetBone(QuadLimb.Segment(target[i], s), bone);
            }
        }

        LumoraLogger.Debug("QuadrupedRig: limb re-key applied");
    }

    // refused when the spreads are close, a square rig gives no axis and a coin flip swaps the animal end for end
    // -xlinka
    private static bool TrySpreadAxis(Slot?[] roots, float3 centre, out float3 axis)
    {
        axis = float3.Zero;

        float cxx = 0f, cxz = 0f, czz = 0f;
        for (int i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (root == null || root.IsDestroyed)
                continue;
            float3 d = root.GlobalPosition - centre;
            cxx += d.x * d.x;
            cxz += d.x * d.z;
            czz += d.z * d.z;
        }

        float trace = cxx + czz;
        float det = cxx * czz - cxz * cxz;
        float disc = trace * trace - 4f * det;
        if (disc < 0f)
            disc = 0f;
        float rootDisc = MathF.Sqrt(disc);
        float major = (trace + rootDisc) * 0.5f;
        float minor = (trace - rootDisc) * 0.5f;
        if (major < 1e-8f || major < minor * 1.15f)
            return false;

        float theta = 0.5f * MathF.Atan2(2f * cxz, cxx - czz);
        axis = new float3(MathF.Cos(theta), 0f, MathF.Sin(theta));
        return axis.LengthSquared > 1e-8f;
    }

    private static string DescribeRoots(Slot?[] roots)
    {
        var report = new System.Text.StringBuilder();
        for (int i = 0; i < roots.Length; i++)
        {
            if (i > 0) report.Append(", ");
            var r = roots[i];
            report.Append((QuadLimbId)i).Append('=');
            report.Append(r == null || r.IsDestroyed ? "UNMAPPED" : $"'{r.SlotName.Value}'@{r.GlobalPosition}");
        }
        return report.ToString();
    }

    // measured forward. HumanoidRig.GuessForwardAxis cant serve a quadruped, front legs classify as legs, no arm line
    // on a horizontal spine its up, head minus hips, is near forward and the cross degenerates
    // a null forward is silent, consumers return early and the avatar solves backward with no fucking error -xlinka
    public bool TryComputeForward(out float3 forward)
        => TryComputeForward(out forward, out _);

    public struct ForwardMeasurement
    {
        public bool Valid;
        public bool FromGirdles;
        public float3 FrontCentre;
        public float3 RearCentre;
        public float3 Axis;
        public float3 Forward;
        public int HeadVote;
        public int TailVote;
        public int ToeVote;
        public int ToeCount;
        public string FrontLeft, FrontRight, RearLeft, RearRight, Head, Tail, Chest, Pelvis;
    }

    public bool TryComputeForward(out float3 forward, out ForwardMeasurement m)
    {
        forward = float3.Backward;
        m = default;
        m.Chest = BoneName(TryGetBone(QuadNode.Chest));
        m.Pelvis = BoneName(TryGetBone(QuadNode.Pelvis));

        // girdle midpoints, no single mismapped bone can turn this line. chest minus pelvis only for a missing leg, a
        // Pelvis bone standing at the shoulders makes that line vertical
        float3 frontCentre, rearCentre;
        if (TryGetGirdle(front: true, out frontCentre, out _, out _, out _)
            && TryGetGirdle(front: false, out rearCentre, out _, out _, out _))
        {
            m.FromGirdles = true;
            m.FrontLeft = BoneName(LimbRoot(QuadLimbId.FrontLeft));
            m.FrontRight = BoneName(LimbRoot(QuadLimbId.FrontRight));
            m.RearLeft = BoneName(LimbRoot(QuadLimbId.RearLeft));
            m.RearRight = BoneName(LimbRoot(QuadLimbId.RearRight));
        }
        else
        {
            var pelvisBone = TryGetBone(QuadNode.Pelvis);
            var chestBone = TryGetBone(QuadNode.Chest);
            if (pelvisBone == null || chestBone == null)
                return false;
            frontCentre = chestBone.GlobalPosition;
            rearCentre = pelvisBone.GlobalPosition;
        }
        m.FrontCentre = frontCentre;
        m.RearCentre = rearCentre;

        float3 axis = frontCentre - rearCentre;
        axis.y = 0f;
        if (axis.LengthSquared < 1e-8f)
            return false;
        float halfSpan = axis.Length * 0.5f;
        axis = axis.Normalized;
        m.Axis = axis;

        int vote = VoteSign(axis, (frontCentre + rearCentre) * 0.5f, halfSpan, ref m);

        forward = vote < 0 ? -axis : axis;
        m.Forward = forward;
        m.Valid = true;
        return true;
    }

    // marker between the girdles doesnt get a vote, a Head bone on an upright proxy chain reads sign off mm of offset
    // tie leaves the axis as the limb names keyed it, front minus rear -xlinka
    private int VoteSign(float3 axis, float3 mid, float halfSpan, ref ForwardMeasurement m)
    {
        float beyond = halfSpan * 1.02f;
        int vote = 0;

        var head = TryGetBone(QuadNode.Head) ?? TryGetBone(QuadNode.Neck0);
        m.Head = BoneName(head);
        if (head != null && !head.IsDestroyed)
        {
            float t = float3.Dot(head.GlobalPosition - mid, axis);
            if (t > beyond) m.HeadVote = 2;
            else if (t < -beyond) m.HeadVote = -2;
            vote += m.HeadVote;
        }

        var tailBone = TryGetBone(QuadNode.Tail0) ?? TryGetBone(QuadNode.Tail1) ?? TryGetBone(QuadNode.Tail2);
        m.Tail = BoneName(tailBone);
        if (tailBone != null && !tailBone.IsDestroyed)
        {
            float t = float3.Dot(tailBone.GlobalPosition - mid, axis);
            if (t < -beyond) m.TailVote = 2;
            else if (t > beyond) m.TailVote = -2;
            vote += m.TailVote;
        }

        float3 toeSum = float3.Zero;
        int toeCount = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            var paw = TryGetLimbBone((QuadLimbId)i, QuadLimb.SegPaw);
            var toe = TryGetLimbBone((QuadLimbId)i, QuadLimb.SegToe);
            if (paw == null || toe == null || paw.IsDestroyed || toe.IsDestroyed)
                continue;
            float3 d = toe.GlobalPosition - paw.GlobalPosition;
            d.y = 0f;
            if (d.LengthSquared < 1e-8f)
                continue;
            toeSum += d.Normalized;
            toeCount++;
        }
        m.ToeCount = toeCount;
        if (toeCount > 0 && toeSum.LengthSquared > 1e-8f)
        {
            m.ToeVote = float3.Dot(toeSum.Normalized, axis) >= 0f ? 1 : -1;
            vote += m.ToeVote;
        }

        return vote;
    }

    private static string BoneName(Slot? bone)
        => bone == null || bone.IsDestroyed ? "<none>" : bone.SlotName.Value;

    public string DescribeForward(in ForwardMeasurement m)
    {
        if (!m.Valid)
            return "forward: no measurement (girdles and chest/pelvis both unavailable)";

        var sb = new System.Text.StringBuilder();
        if (m.FromGirdles)
        {
            sb.Append($"forward from girdles: front=('{m.FrontLeft}', '{m.FrontRight}') centre {m.FrontCentre}, ")
              .Append($"rear=('{m.RearLeft}', '{m.RearRight}') centre {m.RearCentre}");
        }
        else
        {
            sb.Append($"forward from chest-pelvis FALLBACK: chest {m.FrontCentre}, pelvis {m.RearCentre}");
        }
        sb.Append($"; axis={m.Axis}; votes: head '{m.Head}' {m.HeadVote:+0;-0;0}, tail '{m.Tail}' {m.TailVote:+0;-0;0}, ")
          .Append($"toes({m.ToeCount}) {m.ToeVote:+0;-0;0} -> forward={m.Forward}");
        var slot = Slot;
        if (slot != null && !slot.IsDestroyed)
            sb.Append($" rootLocal={slot.GlobalRotation.Inverse * m.Forward}");
        sb.Append($"; Chest='{m.Chest}' Pelvis='{m.Pelvis}' Head='{m.Head}'");
        return sb.ToString();
    }

    // ForwardAxis is root-local, never world
    // a save holding a world vector is rewritten by AlignAvatarFacing on every equip -xlinka
    private void StoreForward(float3 worldForward)
    {
        var slot = Slot;
        float3 local = slot != null && !slot.IsDestroyed
            ? slot.GlobalRotation.Inverse * worldForward
            : worldForward;
        if (local.LengthSquared < 1e-8f)
            return;
        ForwardAxis.Value = local.Normalized;
        HasForwardAxis.Value = true;
    }

    public float3 BodyForward
    {
        get
        {
            var slot = Slot;
            if (HasForwardAxis.Value && ForwardAxis.Value.LengthSquared > 1e-8f && slot != null && !slot.IsDestroyed)
            {
                float3 world = slot.GlobalRotation * ForwardAxis.Value;
                world.y = 0f;
                if (world.LengthSquared > 1e-8f)
                    return world.Normalized;
            }
            return TryComputeForward(out var f) ? f : float3.Backward;
        }
    }

    public bool TryGetGirdle(bool front, out float3 centre, out float trackWidth, out float3 leftRoot, out float3 rightRoot)
    {
        centre = float3.Zero;
        trackWidth = 0f;
        leftRoot = float3.Zero;
        rightRoot = float3.Zero;

        var left = LimbRoot(front ? QuadLimbId.FrontLeft : QuadLimbId.RearLeft);
        var right = LimbRoot(front ? QuadLimbId.FrontRight : QuadLimbId.RearRight);
        if (left == null || right == null || left.IsDestroyed || right.IsDestroyed)
            return false;

        leftRoot = left.GlobalPosition;
        rightRoot = right.GlobalPosition;
        centre = (leftRoot + rightRoot) * 0.5f;
        trackWidth = float3.Distance(leftRoot, rightRoot);
        return true;
    }

    private Slot? LimbRoot(QuadLimbId limb)
        => TryGetLimbBone(limb, QuadLimb.SegUpper) ?? TryGetLimbBone(limb, QuadLimb.SegScapula);

    // DETECTION

    // horizontal spine is required, an anthro biped with tail and digitigrade legs hits every other signal -xlinka
    public static int ScoreQuadruped(SkeletonBuilder skeleton, HumanoidRig? rig)
    {
        if (skeleton == null || !skeleton.IsBuilt.Value || skeleton.BoneCount < 8)
            return 0;

        // the gate, measured from the rig if there is one else from names
        Slot? head = rig?.TryGetBone(BodyNode.Head);
        Slot? hips = rig?.TryGetBone(BodyNode.Hips);
        if (head == null || hips == null)
        {
            head = FindByWords(skeleton, "head", "skull");
            hips = FindByWords(skeleton, "pelvis", "hips", "croup");
        }
        if (head == null || hips == null || head.IsDestroyed || hips.IsDestroyed)
            return 0;

        float3 spineLine = head.GlobalPosition - hips.GlobalPosition;
        float span = spineLine.Length;
        if (span < 1e-4f)
            return 0;
        float verticality = MathF.Abs(spineLine.y) / span;
        bool horizontalSpine = verticality < 0.5f;

        int vocabularyCount = CountVocabulary(skeleton);
        bool decisiveAnatomy = vocabularyCount >= 4 && CountGroundedLimbTips(skeleton) >= 4;

        if (!horizontalSpine && !decisiveAnatomy)
            return 0;

        int score = 4;

        // vocabulary is on most quadruped rigs, absent on most bipeds, never enough alone, hence the gate
        int vocabulary = vocabularyCount;
        if (vocabulary >= 4)
            score += 2;
        else if (vocabulary >= 2)
            score += 1;

        // four distal bones near one horizontal plane = standing on four legs
        if (CountGroundedLimbTips(skeleton) >= 4)
            score += 2;

        return score;
    }

    private static int CountVocabulary(SkeletonBuilder skeleton)
    {
        int vocabulary = 0;
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            string n = (skeleton.BoneNames[i] ?? string.Empty).ToLowerInvariant();
            if (n.Length == 0)
                continue;
            // humanoid forearm, forehead and finger bones say nothing about legs
            if (n.Contains("forearm", StringComparison.Ordinal) || n.Contains("forehead", StringComparison.Ordinal))
                continue;
            if (Has(n, "hock", "carpus", "tarsus", "scapula", "femur", "humerus", "cannon", "pastern"))
                vocabulary++;
            else if (Has(n, "fore", "hind", "frontleg", "rearleg", "paw", "hoof"))
                vocabulary++;
        }
        return vocabulary;
    }

    public static bool LooksQuadruped(SkeletonBuilder skeleton, HumanoidRig? rig)
        => ScoreQuadruped(skeleton, rig) >= 6;

    private static Slot? FindByWords(SkeletonBuilder skeleton, params string[] words)
    {
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            string n = (skeleton.BoneNames[i] ?? string.Empty).ToLowerInvariant();
            if (n.Length > 0 && Has(n, words))
                return skeleton.BoneSlots[i];
        }
        return null;
    }

    private static int CountGroundedLimbTips(SkeletonBuilder skeleton)
    {
        var tips = new List<float3>();
        float lowest = float.MaxValue;
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            string n = (skeleton.BoneNames[i] ?? string.Empty).ToLowerInvariant();
            var slot = skeleton.BoneSlots[i];
            if (slot == null || slot.IsDestroyed || n.Length == 0)
                continue;
            if (!IsLimbEnd(n))
                continue;
            if (n.Contains("tail", StringComparison.Ordinal))
                continue;
            // one per limb, toes under a foot count as that foot or a bipeds two feet read as four legs
            bool underEnd = false;
            for (var up = slot.Parent; up != null && !underEnd; up = up.Parent)
                underEnd = IsLimbEnd((up.SlotName.Value ?? string.Empty).ToLowerInvariant());
            if (underEnd)
                continue;
            var p = slot.GlobalPosition;
            tips.Add(p);
            if (p.y < lowest)
                lowest = p.y;
        }

        if (tips.Count < 4)
            return tips.Count;

        float spread = 0f;
        for (int i = 0; i < tips.Count; i++)
        {
            for (int j = i + 1; j < tips.Count; j++)
                spread = MathF.Max(spread, float3.Distance(tips[i], tips[j]));
        }
        float band = MathF.Max(spread * 0.15f, 1e-3f);
        // a second chain beside the skinned one ends in the same spot, one limb not two
        float samePlace = spread * 0.06f;

        int grounded = 0;
        for (int i = 0; i < tips.Count; i++)
        {
            if (tips[i].y - lowest > band)
                continue;
            bool again = false;
            for (int j = 0; j < i && !again; j++)
                again = tips[j].y - lowest <= band && float3.Distance(tips[i], tips[j]) <= samePlace;
            if (!again)
                grounded++;
        }
        return grounded;
    }

    private static bool IsLimbEnd(string name) => Has(name, "paw", "hoof", "foot", "toe", "hand");

    // FACING

    public void AlignAvatarFacing()
    {
        const float Deg = 180f / MathF.PI;

        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        if (!TryComputeForward(out float3 forward, out var measured))
        {
            LumoraLogger.Warn("QuadrupedRig: facing not aligned, " + DescribeForward(in measured));
            return;
        }

        float3 rootForward = FlatRootForward(slot);
        if (rootForward.LengthSquared < 1e-8f)
            return;

        float angle = SignedYaw(rootForward, forward);
        LumoraLogger.Debug($"QuadrupedRig: {DescribeForward(in measured)}; root forward={rootForward}, off by {angle * Deg:F1} deg");

        if (MathF.Abs(angle) < 0.5f * (MathF.PI / 180f))
        {
            StoreForward(forward);
            return;
        }

        // driven root or child, the write dies silently in BeginModification so refuse and name the slot
        // stored forward stays right, solver and gait keep working without the frame turn -xlinka
        string? blocker = FindDrivenTransform(slot);
        if (blocker != null)
        {
            LumoraLogger.Warn($"QuadrupedRig: root frame NOT yawed ({angle * Deg:F1} deg wanted); {blocker} is driven, "
                            + "so the frame turn or its counter-restore would be dropped silently");
            StoreForward(forward);
            return;
        }

        var children = new List<Slot>(slot.Children);
        var keepPos = new float3[children.Count];
        var keepRot = new floatQ[children.Count];
        for (int i = 0; i < children.Count; i++)
        {
            keepPos[i] = children[i].GlobalPosition;
            keepRot[i] = children[i].GlobalRotation;
        }

        slot.GlobalRotation = floatQ.AxisAngleRad(float3.Up, angle) * slot.GlobalRotation;

        for (int i = 0; i < children.Count; i++)
        {
            children[i].GlobalPosition = keepPos[i];
            children[i].GlobalRotation = keepRot[i];
        }

        float3 rootAfter = FlatRootForward(slot);
        float residual = TryComputeForward(out float3 forwardAfter, out _)
            ? SignedYaw(rootAfter, forwardAfter)
            : float.NaN;

        float worstTurn = 0f, worstShift = 0f;
        string worstChild = "<none>";
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i].IsDestroyed)
                continue;
            float turn = AngleBetween(keepRot[i], children[i].GlobalRotation);
            float shift = float3.Distance(keepPos[i], children[i].GlobalPosition);
            if (turn > worstTurn || shift > worstShift)
                worstChild = children[i].SlotName.Value;
            worstTurn = MathF.Max(worstTurn, turn);
            worstShift = MathF.Max(worstShift, shift);
        }

        StoreForward(float.IsNaN(residual) ? forward : forwardAfter);

        string report = $"QuadrupedRig: root frame yawed {angle * Deg:F1} deg onto body front; "
                      + $"residual root-vs-body {residual * Deg:F1} deg, children held to {worstTurn * Deg:F2} deg / {worstShift:F3} m "
                      + $"(worst '{worstChild}')";
        if (float.IsNaN(residual) || MathF.Abs(residual) > 2f * (MathF.PI / 180f)
            || worstTurn > 1f * (MathF.PI / 180f) || worstShift > 0.01f)
        {
            LumoraLogger.Warn(report + "; the frame turn did NOT hold, the body moved with the root");
        }
        else
        {
            LumoraLogger.Debug(report);
        }
    }

    private static float3 FlatRootForward(Slot slot)
    {
        float3 f = slot.GlobalRotation * float3.Backward;
        f.y = 0f;
        return f.LengthSquared > 1e-8f ? f.Normalized : float3.Zero;
    }

    // yaw about +Y taking from onto to, in (-pi, pi]. same convention as AxisAngleRad(Up, x), Backward onto Left =
    // +90 degrees
    private static float SignedYaw(float3 from, float3 to)
    {
        float delta = MathF.Atan2(to.x, to.z) - MathF.Atan2(from.x, from.z);
        while (delta > MathF.PI) delta -= 2f * MathF.PI;
        while (delta <= -MathF.PI) delta += 2f * MathF.PI;
        return delta;
    }

    private static float AngleBetween(floatQ a, floatQ b)
    {
        floatQ d = a.Inverse * b;
        return 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(d.w), 0f, 1f));
    }

    private static string? FindDrivenTransform(Slot root)
    {
        if (root.LocalRotation.IsDriven)
            return $"root '{root.SlotName.Value}' rotation";
        foreach (var child in root.Children)
        {
            if (child == null || child.IsDestroyed)
                continue;
            if (child.LocalRotation.IsDriven)
                return $"child '{child.SlotName.Value}' rotation";
            if (child.LocalPosition.IsDriven)
                return $"child '{child.SlotName.Value}' position";
        }
        return null;
    }
}
