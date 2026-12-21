// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Rendering")]
public class HumanoidRig : Component, ILiveInspectorBody, IInspectorActionHandler
{
    public string InspectorState() => RagdollInspector.State(this);

    public void BuildInspectorBody(UIBuilder ui) => RagdollInspector.Build(ui, this);

    public void HandleInspectorAction(string argument) => RagdollInspector.Act(this, argument);

    public readonly struct LimbPoseGuide
    {
        public readonly bool HasEndDirection;
        public readonly float3 EndDirectionBody;
        public readonly bool HasBendDirection;
        public readonly float3 BendDirectionBody;

        public LimbPoseGuide(bool hasEndDirection, float3 endDirectionBody, bool hasBendDirection, float3 bendDirectionBody)
        {
            HasEndDirection = hasEndDirection;
            EndDirectionBody = endDirectionBody;
            HasBendDirection = hasBendDirection;
            BendDirectionBody = bendDirectionBody;
        }
    }

    // body forward in rig space never world, a saved rig loads turned however its object stands and equip turns it
    // again. QuadrupedRig keeps its own the same way
    public readonly Sync<float3?> ForwardAxis = new();

    public float3? WorldForwardAxis => ForwardAxis.Value is { } axis && Slot is { IsDestroyed: false } slot ? slot.GlobalRotation * axis : null;

    public void StoreForwardAxis(float3 worldForward)
    {
        if (Slot is { IsDestroyed: false } slot)
            ForwardAxis.Value = slot.GlobalRotation.Inverse * worldForward;
    }

    // authored hips-forward points opposite the model's geometric front. diagnostic for import/setup only, runtime
    // facing uses ForwardAxis -xlinka
    public readonly Sync<bool> ForwardFlipped = new();

    // readonly field so the worker's member discovery finds and Initialize()s it -xlinka
    public readonly SyncObjectDictionary<BodyNode, SyncRef<Slot>> Bones = new();

    public static readonly BodyNode[] RequiredBones = new BodyNode[]
    {
        BodyNode.Hips,
        BodyNode.Spine,
        BodyNode.Head,
        BodyNode.LeftUpperArm,
        BodyNode.LeftLowerArm,
        BodyNode.LeftHand,
        BodyNode.RightUpperArm,
        BodyNode.RightLowerArm,
        BodyNode.RightHand,
        BodyNode.LeftUpperLeg,
        BodyNode.LeftLowerLeg,
        BodyNode.LeftFoot,
        BodyNode.RightUpperLeg,
        BodyNode.RightLowerLeg,
        BodyNode.RightFoot
    };

    // the enum is laid out so a chain is the contiguous integer run [start..end]. canSkipFirst = lead bone can be absent -xlinka
    private sealed class Chain
    {
        public readonly List<BodyNode> Nodes;
        public readonly bool CanSkipFirst;

        public Chain(BodyNode start, BodyNode end, bool canSkipFirst)
        {
            CanSkipFirst = canSkipFirst;
            Nodes = new List<BodyNode>();
            for (var n = start; n <= end; n++)
                Nodes.Add(n);
        }
    }

    private static readonly List<Chain> BoneChains = new()
    {
        new Chain(BodyNode.Hips, BodyNode.Head, canSkipFirst: false),
        new Chain(BodyNode.Neck, BodyNode.Jaw, canSkipFirst: false),
        new Chain(BodyNode.LeftShoulder, BodyNode.LeftHand, canSkipFirst: true),                        // left arm (clavicle optional)
        new Chain(BodyNode.RightShoulder, BodyNode.RightHand, canSkipFirst: true),
        new Chain(BodyNode.LeftUpperLeg, BodyNode.LeftToes, canSkipFirst: false),
        new Chain(BodyNode.RightUpperLeg, BodyNode.RightToes, canSkipFirst: false),
        new Chain(BodyNode.LeftThumb_Metacarpal, BodyNode.LeftThumb_Tip, canSkipFirst: false),          // thumb has its metacarpal
        new Chain(BodyNode.LeftIndexFinger_Metacarpal, BodyNode.LeftIndexFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.LeftMiddleFinger_Metacarpal, BodyNode.LeftMiddleFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.LeftRingFinger_Metacarpal, BodyNode.LeftRingFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.LeftPinky_Metacarpal, BodyNode.LeftPinky_Tip, canSkipFirst: true),
        new Chain(BodyNode.RightThumb_Metacarpal, BodyNode.RightThumb_Tip, canSkipFirst: false),
        new Chain(BodyNode.RightIndexFinger_Metacarpal, BodyNode.RightIndexFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.RightMiddleFinger_Metacarpal, BodyNode.RightMiddleFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.RightRingFinger_Metacarpal, BodyNode.RightRingFinger_Tip, canSkipFirst: true),
        new Chain(BodyNode.RightPinky_Metacarpal, BodyNode.RightPinky_Tip, canSkipFirst: true),
    };

    private readonly Dictionary<BodyNode, LimbPoseGuide> _limbPoseGuides = new();

    public Slot this[BodyNode boneType]
    {
        get => TryGetBone(boneType);
        set
        {
            if (value != null)
                SetBone(boneType, value);
            else
                Bones.Remove(boneType);
        }
    }

    // entries are SyncRef sub-workers, not plain slots, so get-or-create then set the target
    private void SetBone(BodyNode boneType, Slot bone) => Bones.GetOrAdd(boneType).Target = bone;

    public bool TryGetLimbPoseGuide(BodyNode rootNode, out LimbPoseGuide guide)
        => _limbPoseGuides.TryGetValue(rootNode, out guide);

    public bool IsHumanoid
    {
        get
        {
            foreach (var node in RequiredBones)
            {
                if (!Bones.ContainsKey(node))
                    return false;
            }
            return true;
        }
    }

    public bool HasLeftFingerBones => HasMinimalHand(Chirality.Left);

    public bool HasRightFingerBones => HasMinimalHand(Chirality.Right);

    // Bones is a discovered worker member (readonly field), no OnAwake construction. ForwardAxis defaults to null

    // listed per world for the rig-under-an-object question, see HumanoidRigs - xlinka
    public override void OnAwake()
    {
        base.OnAwake();
        HumanoidRigs.Add(this);
    }

    public override void OnDestroy()
    {
        HumanoidRigs.Remove(this);
        base.OnDestroy();
    }

    public Slot TryGetBone(BodyNode boneType)
    {
        if (Bones.TryGetValue(boneType, out var reference) && reference.Target != null)
            return reference.Target;
        return null!;
    }

    public BodyNode GetBoneType(Slot bone)
    {
        foreach (var entry in Bones)
        {
            if (entry.Value.Target == bone)
                return entry.Key.Value;
        }
        return BodyNode.NONE;
    }

    public static bool IsRequiredBone(BodyNode node)
    {
        foreach (var required in RequiredBones)
        {
            if (required == node)
                return true;
        }
        return false;
    }

    // two fingers the poser can bend, thumb optional - xlinka
    public bool HasMinimalHand(Chirality chirality) => PosableFingerCount(chirality) >= 2;

    // short of a thumb and two fingers the hand gets read again from names and shape - xlinka
    public bool HasCompleteHand(Chirality chirality)
    {
        if (FingerSegmentCount(FingerType.Thumb, chirality, excludeMetacarpal: false) < 2)
            return false;

        // at least 2 other fingers with 2+ segments
        int fingerCount = 0;
        for (var finger = FingerType.Index; finger <= FingerType.Pinky; finger++)
        {
            if (FingerSegmentCount(finger, chirality, excludeMetacarpal: true) >= 2)
                fingerCount++;
        }

        return fingerCount >= 2;
    }

    // a knuckle and a joint past it, what the poser binds - xlinka
    public int PosableFingerCount(Chirality chirality)
    {
        int count = 0;
        for (var finger = FingerType.Index; finger <= FingerType.Pinky; finger++)
        {
            if (HasJoint(finger, FingerSegmentType.Proximal, chirality)
                && (HasJoint(finger, FingerSegmentType.Intermediate, chirality) || HasJoint(finger, FingerSegmentType.Distal, chirality)))
                count++;
        }
        return count;
    }

    private bool HasJoint(FingerType finger, FingerSegmentType segment, Chirality chirality)
        => TryGetBone(finger.ComposeFinger(segment, chirality)) is { IsDestroyed: false };

    public int FingerSegmentCount(FingerType finger, Chirality chirality, bool excludeMetacarpal)
    {
        int count = 0;
        foreach (var entry in Bones)
        {
            var node = entry.Key.Value;
            if (!node.IsFinger())
                continue;
            if (node.GetChirality() != chirality)
                continue;
            if (excludeMetacarpal && node.GetFingerSegmentType() == FingerSegmentType.Metacarpal)
                continue;
            // unresolved key, a package map to a pruned bone, cant count or it skips the geometric finger pass
            if (entry.Value.Target is not { IsDestroyed: false })
                continue;
            if (node.GetFingerType() == finger)
                count++;
        }
        return count;
    }

    public void GetMissingBipedBones(List<BodyNode> list)
    {
        foreach (var node in RequiredBones)
        {
            if (!Bones.ContainsKey(node))
                list.Add(node);
        }
    }

    // <NOIK> prefix marks skinning or secondary bones, never rig joints, skip before classifying
    // rigs ship "<NOIK> Hips" beside Hips ffs, two candidates for one node and either way a mesh deforms wrong -xlinka
    public static bool IsExcludedFromIK(string? boneName)
    {
        return boneName != null
            && boneName.IndexOf("<NOIK>", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // live reads the bones' slot names as they are now, BoneNames keeps the import's names for the mesh bindings - xlinka
    public void PopulateFromSkeleton(SkeletonBuilder skeleton, bool live = false)
    {
        if (skeleton == null || !skeleton.IsBuilt.Value)
        {
            LumoraLogger.Warn("HumanoidRig: Cannot populate from null or unbuilt skeleton");
            return;
        }

        var bones = new List<(Slot slot, string name)>();
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            var boneSlot = skeleton.BoneSlots[i];
            var name = live && boneSlot?.SlotName.Value is { Length: > 0 } now ? now : skeleton.BoneNames[i];
            if (boneSlot == null || IsExcludedFromIK(name))
                continue;
            bones.Add((boneSlot, name));
        }
        PopulateFromBones(bones, "skeleton");
    }

    // every slot under root that draws nothing. a bone the skin never weighted (a bare hips or spine) is missing from
    // the skeleton, so a model whose skinned bones make no body gets read again from here
    public void PopulateFromHierarchy(Slot root)
    {
        if (root == null || root.IsDestroyed)
            return;
        var bones = new List<(Slot slot, string name)>();
        foreach (var slot in OwnParts.Descendants(root))
        {
            if (slot == null || slot.IsDestroyed || ReferenceEquals(slot, Slot))
                continue;
            var name = slot.SlotName.Value;
            if (string.IsNullOrEmpty(name) || IsExcludedFromIK(name))
                continue;
            if (slot.GetComponent<MeshRenderer>() != null || slot.GetComponent<SkinnedMeshRenderer>() != null)
                continue;
            bones.Add((slot, name));
        }
        PopulateFromBones(bones, "slot hierarchy");
    }

    private void PopulateFromBones(List<(Slot slot, string name)> bones, string from)
    {
        _limbPoseGuides.Clear();
        var before = new HashSet<BodyNode>();
        foreach (var entry in Bones)
            before.Add(entry.Key.Value);

        // a key the checks find wrong goes back and the whole pass reruns without that bone, so whatever sat below the
        // bad guess gets its chain worked out fresh -xlinka
        var refused = new HashSet<Slot>();
        var pass = KeyByName(bones, refused);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var wrong = WrongGuesses(pass, before);
            if (wrong == null)
                break;
            var names = new System.Text.StringBuilder();
            foreach (var (slot, node, why) in wrong)
            {
                refused.Add(slot);
                if (names.Length > 0) names.Append("; ");
                names.Append(node).Append("='").Append(slot.SlotName.Value).Append("' ").Append(why);
            }
            LumoraLogger.Debug($"HumanoidRig: gave back {wrong.Count} key(s) ({names}), keying again");
            var added = new List<BodyNode>();
            foreach (var entry in Bones)
                if (!before.Contains(entry.Key.Value))
                    added.Add(entry.Key.Value);
            foreach (var node in added)
                Bones.Remove(node);
            pass = KeyByName(bones, refused);
        }

        // check sides against bone positions before the finger pass builds on a wrong hand -xlinka
        ValidateLimbSides(pass.Classified);

        DetectHandRigs();
        CaptureLimbPoseGuides(overwrite: true);

        LumoraLogger.Debug($"HumanoidRig: Populated {Bones.Count} bones from {from}, IsHumanoid={IsHumanoid}");
    }

    private sealed class NamePass
    {
        // the type each bone ended on, chain fixes included, read by descendants and the side check
        public readonly Dictionary<Slot, BodyNode> Classified = new();
        // the name could be several segments of its chain, where it landed is the chain's guess
        public readonly HashSet<Slot> Guessed = new();
        // names that say one node and nothing else, a guess above them has to give way
        public readonly Dictionary<Slot, BodyNode> Named = new();
    }

    private NamePass KeyByName(List<(Slot slot, string name)> bones, HashSet<Slot> refused)
    {
        var pass = new NamePass();
        var classified = pass.Classified;

        // pass 1 classify by name, remember ambiguity so pass 2 can override
        var slots = new List<Slot>();
        var ambiguous = new Dictionary<Slot, bool>();
        var chestWords = new HashSet<Slot>();
        foreach (var (boneSlot, name) in bones)
        {
            if (classified.ContainsKey(boneSlot))
                continue;
            bool amb = false;
            var node = refused.Contains(boneSlot) ? BodyNode.NONE : ClassifyBoneName(name, out amb);
            slots.Add(boneSlot);
            classified[boneSlot] = node;
            ambiguous[boneSlot] = amb;
            if (node is BodyNode.Chest or BodyNode.UpperChest)
                chestWords.Add(boneSlot);
        }

        // finger words only count below a hand, think an earrings ring, a little toe, a shoulder strap
        foreach (var (boneSlot, name) in bones)
        {
            if (!classified.TryGetValue(boneSlot, out var node) || !node.IsFinger() || HasHandAbove(boneSlot, classified))
                continue;
            var other = ClassifyBoneName(name, out bool amb, fingers: false);
            if (other.IsHand() || other is BodyNode.LeftPalm or BodyNode.RightPalm)
                other = BodyNode.NONE;
            classified[boneSlot] = other;
            ambiguous[boneSlot] = amb;
        }

        foreach (var slot in slots)
        {
            if (ambiguous[slot])
                pass.Guessed.Add(slot);
            else if (classified[slot] != BodyNode.NONE && !chestWords.Contains(slot))
                pass.Named[slot] = classified[slot];
        }
        var names = new Dictionary<Slot, BodyNode>(classified);

        // pass 2 resolves ambiguity by topology, root-to-tip so a parents type is settled before its children read it
        // sorted by depth, skeleton order breaks ties so the same model always keys the same way
        var order = new Dictionary<Slot, (int depth, int index)>();
        for (int i = 0; i < slots.Count; i++)
            order[slots[i]] = (SlotDepth(slots[i]), i);
        slots.Sort((a, b) => order[a].CompareTo(order[b]));

        // bones not under the chains last keyed bone go last, props carry body names at body depth like "Head.Bag"
        // and "Arm.L"
        // a props head can take the node and pull the neck into the bag, ffs -xlinka
        var deferred = new List<(Slot slot, BodyNode node)>();
        var fingers = new List<(Slot slot, BodyNode node)>();

        foreach (var slot in slots)
        {
            var node = classified[slot];
            if (node == BodyNode.NONE)
                continue;

            if (ambiguous[slot])
            {
                var parentNode = NearestClassifiedAncestor(slot, classified);
                node = FixChain(node, parentNode);
                classified[slot] = node;   // store the corrected type for descendants to read
                if (node == BodyNode.NONE)
                    continue;
            }
            else if (chestWords.Contains(slot) && NearestClassifiedAncestor(slot, classified) == BodyNode.Hips)
            {
                // Spine is required and nothing named it, so the first torso bone over the hips is the spine
                // above a spine a chest keeps its name, so rigs with a spine bone key the same way -xlinka
                node = BodyNode.Spine;
                classified[slot] = node;
                pass.Guessed.Add(slot);
            }

            // fingers wait for the hands so a finger is only taken inside its own hand
            if (node.IsFinger())
            {
                fingers.Add((slot, node));
                continue;
            }

            // a second match for a filled node doesnt clobber the first, a leftover duplicate the chain fix didnt
            // move, required-neighbour validation rejects strays
            if (Bones.ContainsKey(node))
                continue;
            if (!ChainNeighborsSatisfied(slot, node, classified) || !SuccessorsBelow(slot, node, names, ambiguous))
                continue;
            if (!UnderKeyedPredecessor(slot, node))
            {
                deferred.Add((slot, node));
                continue;
            }

            SetBone(node, slot);
        }

        foreach (var (slot, node) in deferred)
        {
            if (!Bones.ContainsKey(node))
                SetBone(node, slot);
        }

        deferred.Clear();
        foreach (var (slot, node) in fingers)
        {
            if (Bones.ContainsKey(node) || !ChainNeighborsSatisfied(slot, node, classified))
                continue;
            var hand = TryGetBone(BodyNode.LeftHand.GetSide(node.GetChirality()));
            if (hand != null && !slot.IsDescendantOf(hand))
                continue;
            // numbers that count the other bloody way, thumb.L then thumb.L.001, put a later joint above an earlier
            // one, such a finger is left short so the hand is read from its shape instead
            if (LaterSegmentAbove(slot, node))
                continue;
            if (!UnderKeyedPredecessor(slot, node))
            {
                deferred.Add((slot, node));
                continue;
            }
            SetBone(node, slot);
        }
        foreach (var (slot, node) in deferred)
        {
            if (!Bones.ContainsKey(node))
                SetBone(node, slot);
        }
        return pass;
    }

    // a named bone only outranks a guess when the rest of its chain hangs below it. a pelvis.L under the spine root
    // reads as hips but carries no spine or head so it never takes the hips from the root -xlinka
    private static bool HoldsChain(Slot anchor, BodyNode node, Dictionary<Slot, BodyNode> classified)
    {
        var chain = GetChain(node, out int index);
        if (chain == null)
            return true;
        for (int i = index + 1; i < chain.Nodes.Count; i++)
        {
            var need = chain.Nodes[i];
            if (!IsRequiredBone(need))
                continue;
            bool found = false;
            foreach (var (slot, type) in classified)
            {
                if (type == need && slot.IsDescendantOf(anchor))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
                return false;
        }
        return true;
    }

    // a spine, arm or leg bone keeps its place only with the rest of its chain's required bones below it, by name or by
    // a guess on the same chain that could still become one. a plate beside the arm has no hand under it, a chest fluff
    // beside the neck no head -xlinka
    private static bool SuccessorsBelow(Slot slot, BodyNode node, Dictionary<Slot, BodyNode> names, Dictionary<Slot, bool> ambiguous)
    {
        bool limb = node is >= BodyNode.Spine and <= BodyNode.Neck
            or >= BodyNode.LeftShoulder and <= BodyNode.LeftLowerArm
            or >= BodyNode.RightShoulder and <= BodyNode.RightLowerArm
            or BodyNode.LeftUpperLeg or BodyNode.LeftLowerLeg or BodyNode.RightUpperLeg or BodyNode.RightLowerLeg;
        if (!limb)
            return true;
        var chain = GetChain(node, out int index);
        if (chain == null)
            return true;
        for (int i = index + 1; i < chain.Nodes.Count; i++)
        {
            var need = chain.Nodes[i];
            if (!IsRequiredBone(need))
                continue;
            bool found = false;
            foreach (var (other, type) in names)
            {
                if (type == BodyNode.NONE || ReferenceEquals(other, slot))
                    continue;
                bool could = type == need || (ambiguous.TryGetValue(other, out bool guess) && guess && GetChain(type, out _) == chain);
                if (could && other.IsDescendantOf(slot))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
                return false;
        }
        return true;
    }

    private bool LaterSegmentAbove(Slot slot, BodyNode node)
    {
        var chain = GetChain(node, out int index);
        if (chain == null)
            return false;
        for (int i = index + 1; i < chain.Nodes.Count; i++)
        {
            var later = TryGetBone(chain.Nodes[i]);
            if (later != null && slot.IsDescendantOf(later))
                return true;
        }
        return false;
    }

    private static bool HasHandAbove(Slot slot, Dictionary<Slot, BodyNode> classified)
    {
        var p = slot.Parent;
        int guard = 0;
        while (p != null && guard++ < 256)
        {
            if (classified.TryGetValue(p, out var node) && (node.IsHand() || node is BodyNode.LeftPalm or BodyNode.RightPalm))
                return true;
            p = p.Parent;
        }
        return false;
    }

    // keys this pass made that cant stand. a guess with a bone below it naming the same node outright, spine_05 over
    // neck_01 and head or an upper arms second half over the forearm, or a chain bone whose head, hand or foot got
    // keyed somewhere else, an armour plate beside the arm or a chest fluff beside the neck -xlinka
    private List<(Slot slot, BodyNode node, string why)>? WrongGuesses(NamePass pass, HashSet<BodyNode> before)
    {
        List<(Slot slot, BodyNode node, string why)>? wrong = null;
        foreach (var entry in Bones)
        {
            var node = entry.Key.Value;
            var slot = entry.Value.Target;
            if (before.Contains(node) || slot == null || slot.IsDestroyed || !pass.Guessed.Contains(slot))
                continue;
            foreach (var (other, named) in pass.Named)
            {
                if (named == node && other.IsDescendantOf(slot) && HoldsChain(other, node, pass.Classified))
                {
                    (wrong ??= new()).Add((slot, node, $"over '{other.SlotName.Value}'"));
                    break;
                }
            }
        }

        foreach (var node in new[] { BodyNode.Spine, BodyNode.Chest, BodyNode.UpperChest, BodyNode.Neck })
            CheckLimb(node, BodyNode.Head, BodyNode.Head);
        foreach (var side in new[] { Chirality.Left, Chirality.Right })
        {
            CheckLimb(BodyNode.LeftShoulder.GetSide(side), BodyNode.LeftUpperArm.GetSide(side), BodyNode.LeftHand.GetSide(side));
            CheckLimb(BodyNode.LeftUpperArm.GetSide(side), BodyNode.LeftLowerArm.GetSide(side), BodyNode.LeftHand.GetSide(side));
            CheckLimb(BodyNode.LeftLowerArm.GetSide(side), BodyNode.LeftHand.GetSide(side), BodyNode.LeftHand.GetSide(side));
            CheckLimb(BodyNode.LeftUpperLeg.GetSide(side), BodyNode.LeftLowerLeg.GetSide(side), BodyNode.LeftFoot.GetSide(side));
            CheckLimb(BodyNode.LeftLowerLeg.GetSide(side), BodyNode.LeftFoot.GetSide(side), BodyNode.LeftFoot.GetSide(side));
        }

        // a spine bone guessed as hips because nothing above it was read is only the hips if the legs hang off it,
        // otherwise the real hips carry no skin and the slot hierarchy has to find them
        var hips = TryGetBone(BodyNode.Hips);
        if (!before.Contains(BodyNode.Hips) && hips != null && pass.Guessed.Contains(hips))
        {
            foreach (var leg in new[] { BodyNode.LeftUpperLeg, BodyNode.RightUpperLeg })
            {
                var bone = TryGetBone(leg);
                if (bone != null && !bone.IsDestroyed && !bone.IsDescendantOf(hips))
                {
                    if (wrong == null || !wrong.Exists(w => ReferenceEquals(w.slot, hips)))
                        (wrong ??= new()).Add((hips, BodyNode.Hips, $"with {leg} '{bone.SlotName.Value}' not under it"));
                    break;
                }
            }
        }
        return wrong;

        void CheckLimb(BodyNode upper, BodyNode lower, BodyNode end)
        {
            var root = TryGetBone(upper);
            if (before.Contains(upper) || root == null || root.IsDestroyed)
                return;
            foreach (var below in new[] { lower, end })
            {
                var bone = TryGetBone(below);
                if (bone != null && !bone.IsDestroyed && !bone.IsDescendantOf(root))
                {
                    if (wrong == null || !wrong.Exists(w => ReferenceEquals(w.slot, root)))
                        (wrong ??= new()).Add((root, upper, $"with {below} '{bone.SlotName.Value}' not under it"));
                    return;
                }
            }
        }
    }

    public bool PopulateFromHumanMap(SkeletonBuilder skeleton, IReadOnlyDictionary<BodyNode, string> map,
        IReadOnlyDictionary<string, Slot>? slotsByName = null)
    {
        if (skeleton == null || !skeleton.IsBuilt.Value || map == null || map.Count == 0)
            return false;

        var bones = new Dictionary<string, Slot>(System.StringComparer.Ordinal);
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            var boneSlot = skeleton.BoneSlots[i];
            if (boneSlot != null && !boneSlot.IsDestroyed)
                bones.TryAdd(skeleton.BoneNames[i], boneSlot);
        }

        Bones.Clear();
        _limbPoseGuides.Clear();
        int keyed = 0;
        foreach (var (node, name) in map)
        {
            if (string.IsNullOrEmpty(name) || IsExcludedFromIK(name))
                continue;
            if (!bones.TryGetValue(name, out var slot) && (slotsByName == null || !slotsByName.TryGetValue(name, out slot)))
                continue;
            if (slot == null || slot.IsDestroyed)
                continue;
            SetBone(node, slot);
            keyed++;
        }

        var missing = new List<BodyNode>();
        GetMissingBipedBones(missing);
        if (missing.Count > 0)
        {
            Bones.Clear();
            LumoraLogger.Warn($"HumanoidRig: humanoid table names bones the model does not have ({string.Join(", ", missing)}); keying by name");
            return false;
        }

        var skeletonBones = new HashSet<Slot>(bones.Values);
        keyed += KeyOmittedFromNames(skeleton);
        keyed += KeyFingerTips(Chirality.Left, skeletonBones) + KeyFingerTips(Chirality.Right, skeletonBones);

        ValidateLimbSidesCore(null, reportOnly: true);
        DetectHandRigs();
        CaptureLimbPoseGuides(overwrite: true);

        LumoraLogger.Debug($"HumanoidRig: keyed {keyed} bones from the model's humanoid table, IsHumanoid={IsHumanoid}");
        return true;
    }

    // only bones under the keyed head, foot or hand so a prop can't be picked, shallowest wins
    // a finger the table maps at all stays as mapped
    private int KeyOmittedFromNames(SkeletonBuilder skeleton)
    {
        var tableFingers = new HashSet<(FingerType, Chirality)>();
        foreach (var entry in Bones)
        {
            var keyedNode = entry.Key.Value;
            if (keyedNode.IsFinger())
                tableFingers.Add((keyedNode.GetFingerType(), keyedNode.GetChirality()));
        }

        var picks = new Dictionary<BodyNode, (Slot slot, int depth)>();
        for (int i = 0; i < skeleton.BoneCount; i++)
        {
            var slot = skeleton.BoneSlots[i];
            var name = skeleton.BoneNames[i];
            if (slot == null || slot.IsDestroyed || IsExcludedFromIK(name))
                continue;
            var node = ClassifyBoneName(name);
            var above = node switch
            {
                BodyNode.Jaw or BodyNode.LeftEye or BodyNode.RightEye => BodyNode.Head,
                BodyNode.LeftToes => BodyNode.LeftFoot,
                BodyNode.RightToes => BodyNode.RightFoot,
                _ when node.IsFinger() && !tableFingers.Contains((node.GetFingerType(), node.GetChirality()))
                    => BodyNode.LeftHand.GetSide(node.GetChirality()),
                _ => BodyNode.NONE,
            };
            if (above == BodyNode.NONE || Bones.ContainsKey(node))
                continue;
            var anchor = TryGetBone(above);
            if (anchor == null || !slot.IsDescendantOf(anchor) || GetBoneType(slot) != BodyNode.NONE)
                continue;
            int depth = DepthBelow(anchor, slot);
            if (!picks.TryGetValue(node, out var pick) || depth < pick.depth)
                picks[node] = (slot, depth);
        }
        foreach (var (node, pick) in picks)
            SetBone(node, pick.slot);
        return picks.Count;
    }

    // humanoid tables stop at the distal joint. tip = a node below the distal named as a tip since end bones are
    // often unskinned and missing from the skeleton, else its only child if thats a skeleton bone
    private int KeyFingerTips(Chirality side, HashSet<Slot> skeletonBones)
    {
        int keyed = 0;
        for (var finger = FingerType.Thumb; finger <= FingerType.Pinky; finger++)
        {
            var tipNode = finger.ComposeFinger(FingerSegmentType.Tip, side);
            var distal = TryGetBone(finger.ComposeFinger(FingerSegmentType.Distal, side));
            if (distal == null || distal.IsDestroyed || Bones.ContainsKey(tipNode))
                continue;

            Slot? tip = null;
            foreach (var slot in OwnParts.Descendants(distal))
            {
                if (slot != null && !slot.IsDestroyed && !IsExcludedFromIK(slot.SlotName.Value)
                    && ClassifyBoneName(slot.SlotName.Value) == tipNode)
                {
                    tip = slot;
                    break;
                }
            }
            if (tip == null && distal.Children.Count == 1 && skeletonBones.Contains(distal.Children[0]))
                tip = distal.Children[0];
            if (tip == null || GetBoneType(tip) != BodyNode.NONE)
                continue;
            SetBone(tipNode, tip);
            keyed++;
        }
        return keyed;
    }

    private static int SlotDepth(Slot slot)
    {
        int depth = 0;
        var p = slot.Parent;
        while (p != null && depth < 256)
        {
            depth++;
            p = p.Parent;
        }
        return depth;
    }

    // NONE when no ancestor was classified
    private static BodyNode NearestClassifiedAncestor(Slot slot, Dictionary<Slot, BodyNode> classified)
    {
        var p = slot.Parent;
        int guard = 0;
        while (p != null && guard++ < 256)
        {
            if (classified.TryGetValue(p, out var node) && node != BodyNode.NONE)
                return node;
            p = p.Parent;
        }
        return BodyNode.NONE;
    }

    // rejects a bone whose required chain neighbour, a lower arm needs an upper arm above, no ancestor/descendant
    // provides
    // optional bones like shoulder, toes, metacarpal, neck, chest never gate. stops a "hand"-named prop registering
    // as a wrist
    private bool ChainNeighborsSatisfied(Slot slot, BodyNode node, Dictionary<Slot, BodyNode> classified)
    {
        var chain = GetChain(node, out int index);
        if (chain == null)
            return true;

        // every required predecessor in the chain must be on the ancestor path
        for (int i = index - 1; i >= 0; i--)
        {
            var need = chain.Nodes[i];
            if (IsRequiredBone(need) && !AncestorHasType(slot, need, classified))
                return false;
        }
        return true;
    }

    // false when the nearest keyed bone before node in its chain (Head for an eye) exists and slot isn't below it,
    // true when nothing before it is keyed
    private bool UnderKeyedPredecessor(Slot slot, BodyNode node)
    {
        Slot? keyed = null;
        if (node == BodyNode.LeftEye || node == BodyNode.RightEye)
        {
            keyed = TryGetBone(BodyNode.Head);
        }
        else if (GetChain(node, out int index) is { } chain)
        {
            for (int i = index - 1; i >= 0 && keyed == null; i--)
                keyed = TryGetBone(chain.Nodes[i]);
        }
        return keyed == null || slot.IsDescendantOf(keyed);
    }

    private static bool AncestorHasType(Slot slot, BodyNode type, Dictionary<Slot, BodyNode> classified)
    {
        var p = slot.Parent;
        int guard = 0;
        while (p != null && guard++ < 256)
        {
            if (classified.TryGetValue(p, out var node) && node == type)
                return true;
            p = p.Parent;
        }
        return false;
    }

    // null when the node is in no chain (View/Root/eyes)
    private static Chain? GetChain(BodyNode node, out int index)
    {
        foreach (var chain in BoneChains)
        {
            index = chain.Nodes.IndexOf(node);
            if (index >= 0)
                return chain;
        }
        index = -1;
        return null;
    }

    public static BodyNode FixChain(BodyNode childNode, BodyNode parentNode)
    {
        var chain = GetChain(childNode, out int childIndex);
        if (chain == null)
            return childNode;

        int parentIndex = chain.Nodes.IndexOf(parentNode);
        if (parentIndex < 0)
        {
            // parent not on this chain so child is the lead bone, or the second when the lead is optional
            return chain.Nodes[chain.CanSkipFirst ? 1 : 0];
        }

        // child can't sit at or above its parent in the same chain, push it past
        if (childIndex <= parentIndex)
            childIndex = parentIndex + 1;
        if (childIndex >= chain.Nodes.Count)
            return BodyNode.NONE;
        return chain.Nodes[childIndex];
    }

    public void GuessForwardFlipped()
    {
        if (!IsHumanoid)
            return;
        var fwd = GuessForwardAxis();
        if (!fwd.HasValue)
            return;
        StoreForwardAxis(fwd.Value);

        // hips authored backward, forward opposite the geometric front, store the sign for diagnostics only, runtime
        // facing stays on geometry -xlinka
        var hips = TryGetBone(BodyNode.Hips);
        if (hips == null)
            return;
        float3 hipsFwd = hips.GlobalRotation * float3.Backward;
        hipsFwd.y = 0f;
        if (hipsFwd.LengthSquared > 1e-6f)
            ForwardFlipped.Value = float3.Dot(fwd.Value, hipsFwd.Normalized) < 0f;
    }

    // forward = up x right, the solver uses right = forward x up. bone POSITIONS only never authored ROTATION,
    // imports can author hips/spine/head backward ffs. null when the rig is too incomplete to measure -xlinka
    public float3? GuessForwardAxis()
    {
        var hips = TryGetBone(BodyNode.Hips);
        var head = TryGetBone(BodyNode.Head);
        if (hips == null || head == null)
            return null;

        // left->right line, upper-arm roots first as theyre always spread, then shoulders, then hands that can sit
        // together at rest
        if (!TryRightLine(BodyNode.LeftUpperArm, BodyNode.RightUpperArm, out float3 right)
            && !TryRightLine(BodyNode.LeftShoulder, BodyNode.RightShoulder, out right)
            && !TryRightLine(BodyNode.LeftHand, BodyNode.RightHand, out right))
            return null;

        float3 up = head.GlobalPosition - hips.GlobalPosition;
        if (up.LengthSquared < 1e-8f)
            up = float3.Up;
        up = up.Normalized;

        // cross of position-derived lines has a deterministic sign
        // no tiebreak from authored bone rotation, that gives backward bones -xlinka
        float3 forward = float3.Cross(up, right);
        forward.y = 0f;
        if (forward.LengthSquared < 1e-8f)
            return null;
        forward = forward.Normalized;

        // foot->toe ignores arm labels, arms on the swapped side give a backward Cross(up, right) and toes flip it -xlinka
        if (TryToeForward(out float3 toeForward) && float3.Dot(forward, toeForward) < 0f)
            forward = -forward;

        return SnapForwardToRootAxis(forward);
    }

    // horizontal foot->toe direction averaged over both feet, toes point to the geometric front whatever side the
    // legs are labelled, so it survives a label swap
    private bool TryToeForward(out float3 dir)
    {
        dir = float3.Zero;
        float3 sum = float3.Zero;
        Accumulate(BodyNode.LeftFoot, BodyNode.LeftToes);
        Accumulate(BodyNode.RightFoot, BodyNode.RightToes);
        sum.y = 0f;
        if (sum.LengthSquared < 1e-8f)
            return false;
        dir = sum.Normalized;
        return true;

        void Accumulate(BodyNode footNode, BodyNode toeNode)
        {
            var foot = TryGetBone(footNode);
            var toe = TryGetBone(toeNode);
            if (foot == null || toe == null || foot.IsDestroyed || toe.IsDestroyed)
                return;
            float3 d = toe.GlobalPosition - foot.GlobalPosition;
            d.y = 0f;
            if (d.LengthSquared > 1e-8f)
                sum += d.Normalized;
        }
    }

    private float3 SnapForwardToRootAxis(float3 forward)
    {
        if (Slot == null || Slot.IsDestroyed || forward.LengthSquared < 1e-8f)
            return forward;

        float3 best = forward;
        float bestDot = -1f;
        TryAxis(float3.Forward);
        TryAxis(float3.Backward);
        TryAxis(float3.Left);
        TryAxis(float3.Right);

        // snap absorbs noise only, AlignAvatarFacing compares against the snapped value
        // a snapped real facing shows no delta and the root never gets corrected -xlinka
        const float OnAxisDot = 0.9848f;   // cos(10 degrees)
        return bestDot > OnAxisDot ? best : forward;

        void TryAxis(float3 localAxis)
        {
            float3 axis = Slot.LocalDirectionToGlobal(localAxis);
            axis.y = 0f;
            if (axis.LengthSquared < 1e-8f)
                return;
            axis = axis.Normalized;
            float dot = float3.Dot(axis, forward);
            if (dot > bestDot)
            {
                bestDot = dot;
                best = axis;
            }
        }
    }

    // flattened, normalized left->right bone line. false when a bone is missing or the points coincide
    private bool TryRightLine(BodyNode left, BodyNode right, out float3 dir)
    {
        dir = float3.Right;
        var l = TryGetBone(left);
        var r = TryGetBone(right);
        if (l == null || r == null)
            return false;
        float3 line = r.GlobalPosition - l.GlobalPosition;
        line.y = 0f;
        if (line.LengthSquared < 1e-8f)
            return false;
        dir = line.Normalized;
        return true;
    }

    // forward is the body front a caller already turns the body by, so the arms go out to its sides -xlinka
    public void MakeTPose(float3? forward = null)
    {
        LumoraLogger.Debug("POSEWRITE HumanoidRig.MakeTPose: forcing the rig to a T-pose");
        CaptureLimbPoseGuides(overwrite: false);
        // these are real writes, on someone elses body every one gets refused, theirs to do on their machine -xlinka
        if (Slot?.ActiveUserRoot?.ActiveUser is { } wearer && wearer != World?.LocalUser)
            return;

        var fwd = forward ?? WorldForwardAxis ?? GuessForwardAxis() ?? float3.Backward;
        fwd.y = 0f;
        fwd = fwd.LengthSquared > 1e-6f ? fwd.Normalized : float3.Backward;

        var right = float3.Cross(fwd, float3.Up);
        right = right.LengthSquared > 1e-6f ? right.Normalized : float3.Right;
        var left = -right;
        var down = new float3(0f, -1f, 0f);

        AlignBone(BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, left);
        AlignBone(BodyNode.LeftLowerArm, BodyNode.LeftHand, left);
        AlignBone(BodyNode.RightUpperArm, BodyNode.RightLowerArm, right);
        AlignBone(BodyNode.RightLowerArm, BodyNode.RightHand, right);
        AlignBone(BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, down);
        AlignBone(BodyNode.LeftLowerLeg, BodyNode.LeftFoot, down);
        AlignBone(BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, down);
        AlignBone(BodyNode.RightLowerLeg, BodyNode.RightFoot, down);

        LumoraLogger.Debug("HumanoidRig: Applied T-pose normalization.");
    }

    private void CaptureLimbPoseGuides(bool overwrite)
    {
        if (!overwrite && _limbPoseGuides.Count > 0)
            return;

        var fwd = WorldForwardAxis ?? GuessForwardAxis();
        if (!fwd.HasValue || fwd.Value.LengthSquared < 1e-6f)
            return;

        float3 forward = fwd.Value;
        forward.y = 0f;
        if (forward.LengthSquared < 1e-6f)
            return;
        forward = forward.Normalized;

        float3 right = float3.Cross(forward, float3.Up);
        if (right.LengthSquared < 1e-6f)
            return;
        right = right.Normalized;

        CaptureLimbPoseGuide(BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand, forward, right);
        CaptureLimbPoseGuide(BodyNode.RightUpperArm, BodyNode.RightLowerArm, BodyNode.RightHand, forward, right);
        CaptureLimbPoseGuide(BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot, forward, right);
        CaptureLimbPoseGuide(BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot, forward, right);
    }

    private void CaptureLimbPoseGuide(BodyNode rootNode, BodyNode midNode, BodyNode endNode, float3 forward, float3 right)
    {
        var root = TryGetBone(rootNode);
        var mid = TryGetBone(midNode);
        var end = TryGetBone(endNode);
        if (root == null || mid == null || end == null)
            return;

        float3 limb = end.GlobalPosition - root.GlobalPosition;
        if (limb.LengthSquared < 1e-8f)
            return;

        float limbLen = limb.Length;
        float3 limbDir = limb / limbLen;
        float3 endBody = ToBodyDirection(limbDir, forward, right);

        float3 bend = mid.GlobalPosition - root.GlobalPosition;
        bend -= limbDir * float3.Dot(bend, limbDir);

        float minBend = System.MathF.Max(limbLen * 0.015f, 0.003f);
        bool hasBend = bend.LengthSquared > minBend * minBend;
        float3 bendBody = hasBend ? ToBodyDirection(bend.Normalized, forward, right) : float3.Zero;

        _limbPoseGuides[rootNode] = new LimbPoseGuide(true, endBody, hasBend, bendBody);
        LumoraLogger.Debug(
            $"[IK-RIG-GUIDE] root={rootNode} mid={midNode} end={endNode} " +
            $"rootPos={root.GlobalPosition} midPos={mid.GlobalPosition} endPos={end.GlobalPosition} " +
            $"bodyFwd={forward} bodyRight={right} limbWorld={limbDir} limbBody={endBody} " +
            $"bendWorld={(hasBend ? bend.Normalized : float3.Zero)} bendBody={bendBody} hasBend={hasBend} " +
            $"limbLen={limbLen:F4} bendLen={bend.Length:F4} minBend={minBend:F4}");
    }

    private static float3 ToBodyDirection(float3 worldDir, float3 forward, float3 right)
        => new float3(float3.Dot(worldDir, forward), float3.Dot(worldDir, right), float3.Dot(worldDir, float3.Up));

    // rotating the parent also moves the child slot, so call root-to-tip. no-op when a bone is missing or the segment is degenerate
    private void AlignBone(BodyNode parent, BodyNode child, float3 targetWorldDir)
    {
        var p = TryGetBone(parent);
        var c = TryGetBone(child);
        if (p == null || c == null) return;

        float3 current = c.GlobalPosition - p.GlobalPosition;
        if (current.LengthSquared < 1e-8f) return;
        var delta = FromTo(current.Normalized, targetWorldDir.Normalized);
        p.GlobalRotation = delta * p.GlobalRotation;
    }

    // shortest arc, from and to must be unit
    private static floatQ FromTo(float3 from, float3 to)
    {
        float d = float3.Dot(from, to);
        if (d >= 0.99999f) return floatQ.Identity;
        if (d <= -0.99999f)
        {
            // antiparallel, 180 about any perpendicular
            float3 axis = float3.Cross(float3.Up, from);
            if (axis.LengthSquared < 1e-6f) axis = float3.Cross(float3.Right, from);
            return floatQ.AxisAngle(axis.Normalized, System.MathF.PI); // AxisAngle is RADIANS not degrees ffs
        }
        float3 c = float3.Cross(from, to).Normalized;
        float angleRad = (float)System.Math.Acos(System.Math.Clamp(d, -1f, 1f));
        return floatQ.AxisAngleRad(c, angleRad);
    }

    public static BodyNode ClassifyBoneName(string name) => ClassifyBoneName(name, out _);

    public static BodyNode ClassifyBoneName(string name, out bool ambiguous) => ClassifyBoneName(name, out ambiguous, fingers: true);

    // fingers false reads the name as if it had no finger word, for a bone not under a hand
    public static BodyNode ClassifyBoneName(string name, out bool ambiguous, bool fingers)
    {
        ambiguous = false;
        if (string.IsNullOrEmpty(name))
            return BodyNode.NONE;

        var names = SplitName(name);
        if (names.Contains("twist"))
            return BodyNode.NONE;   // twist/roll helper bones aren't body nodes

        string t = name.ToLowerInvariant().Replace("armature", "");

        // centre chain, no side needed
        if (t.Contains("hips") || t.Contains("pelvis"))
            return BodyNode.Hips;
        if (t.Contains("upperchest"))
            return BodyNode.UpperChest;
        if (t.Contains("chest") || t.Contains("ribcage"))
            return BodyNode.Chest;
        if (t.Contains("spine") || t.Contains("torso"))
        {
            // bare "spine"/"torso" could be any hips->head segment on a multi-segment rig, topology picks.
            // Spine_01/02/03 all land here
            ambiguous = true;
            return BodyNode.Spine;
        }
        if (t.Contains("jaw") || t.Contains("mandible"))
            return BodyNode.Jaw;
        if (t.Contains("neck") && !t.Contains("necklace"))
            return BodyNode.Neck;
        if (t.Contains("head"))
            return BodyNode.Head;

        var chirality = DetectChirality(names) ?? WrittenSide(name);

        // eyes need a side, skip brows/lids/blink shapes
        bool eyeish = t.Contains("eye") || names.Contains("eye");
        if (eyeish && !t.Contains("eyebrow") && !t.Contains("eyelid")
            && !names.Contains("brow") && !names.Contains("lid") && !names.Contains("blink"))
        {
            return chirality == Chirality.Right ? BodyNode.RightEye
                : chirality == Chirality.Left ? BodyNode.LeftEye
                : BodyNode.NONE;
        }

        if (chirality == null)
            return BodyNode.NONE;   // limbs need a side
        bool right = chirality == Chirality.Right;

        // checked before the hand branch, "LeftHandThumb1" contains "hand" and would register as the wrist -xlinka
        var fingerType = fingers ? DetectFingerType(names) : null;
        if (fingerType.HasValue)
            return fingerType.Value.ComposeFinger(DetectFingerSegment(t, names, fingerType.Value), chirality.Value);

        if (t.Contains("shoulder") || t.Contains("clavicle") || t.Contains("collar"))
            return right ? BodyNode.RightShoulder : BodyNode.LeftShoulder;
        if (t.Contains("upperarm") || t.Contains("uparm") || t.Contains("uarm") || t.Contains("bicep"))
            return right ? BodyNode.RightUpperArm : BodyNode.LeftUpperArm;
        if (t.Contains("forearm") || t.Contains("lowerarm") || t.Contains("lowarm") || t.Contains("elbow"))
            return right ? BodyNode.RightLowerArm : BodyNode.LeftLowerArm;
        // palm sits between wrist and fingers, check before the broad hand/wrist match
        if (t.Contains("palm"))
            return right ? BodyNode.RightPalm : BodyNode.LeftPalm;
        if (t.Contains("hand") || t.Contains("wrist") || t.Contains("手首"))
            return right ? BodyNode.RightHand : BodyNode.LeftHand;
        if (t.Contains("thigh") || t.Contains("upleg") || t.Contains("uleg") || t.Contains("upperleg")
            || (t.Contains("hip") && !t.Contains("hips")))
            return right ? BodyNode.RightUpperLeg : BodyNode.LeftUpperLeg;
        if (t.Contains("calf") || t.Contains("lowerleg") || t.Contains("lowleg") || t.Contains("knee") || t.Contains("shin"))
            return right ? BodyNode.RightLowerLeg : BodyNode.LeftLowerLeg;
        if (t.Contains("foot") || t.Contains("ankle") || names.Contains("feet"))
            return right ? BodyNode.RightFoot : BodyNode.LeftFoot;
        if (t.Contains("toe") || (t.Contains("ball") && !eyeish))
            return right ? BodyNode.RightToes : BodyNode.LeftToes;

        // ambiguous bare "arm"/"leg", assume the upper segment and topology corrects it
        if (t.Contains("arm"))
        {
            ambiguous = true;
            return right ? BodyNode.RightUpperArm : BodyNode.LeftUpperArm;
        }
        if (t.Contains("leg"))
        {
            ambiguous = true;
            return right ? BodyNode.RightUpperLeg : BodyNode.LeftUpperLeg;
        }

        return BodyNode.NONE;
    }

    // lowercase word segments, split on non-letters and camelCase ("UpperArm_L" -> upper, arm, l)
    private static List<string> SplitName(string name)
    {
        var segments = new List<string>();
        var current = new System.Text.StringBuilder();
        char prev = '\0';
        foreach (var c in name)
        {
            bool boundary = !char.IsLetter(c) || (char.IsUpper(c) && char.IsLower(prev));
            if (boundary)
                Flush(segments, current);
            if (char.IsLetter(c))
                current.Append(c);
            prev = c;
        }
        Flush(segments, current);
        return segments;
    }

    private static void Flush(List<string> segments, System.Text.StringBuilder current)
    {
        if (current.Length == 0)
            return;
        var segment = current.ToString().ToLowerInvariant();
        if (!segments.Contains(segment))
            segments.Add(segment);
        current.Clear();
    }

    // side from words or lone L/R segments (Left/Right, _L/_R, L_/R_)
    private static Chirality? DetectChirality(List<string> names)
    {
        bool left = names.Contains("left") || names.Contains("l");
        bool right = names.Contains("right") || names.Contains("r");
        if (left ^ right)
            return left ? Chirality.Left : Chirality.Right;
        return null;
    }

    // japanese rigs write the side as 左 and 右 - xlinka
    private static Chirality? WrittenSide(string name)
    {
        bool left = name.Contains('左');
        bool right = name.Contains('右');
        if (left ^ right)
            return left ? Chirality.Left : Chirality.Right;
        return null;
    }

    // a finger word has to stand alone or be glued only to side, hand, finger and segment words (lefthandring1,
    // ringfinger), inside a longer word it's something else (earring, spring, string)
    private static FingerType? DetectFingerType(List<string> names)
    {
        if (HasWord(names, "thumb")) return FingerType.Thumb;
        if (HasWord(names, "index") || HasWord(names, "point") || HasWord(names, "pointer")) return FingerType.Index;
        if (HasWord(names, "middle")) return FingerType.Middle;
        if (HasWord(names, "ring")) return FingerType.Ring;
        if (HasWord(names, "pinky") || HasWord(names, "pinkie") || HasWord(names, "little")) return FingerType.Pinky;
        foreach (var segment in names)
        {
            if (segment.Contains("親指")) return FingerType.Thumb;
            if (segment.Contains("人指") || segment.Contains("人差")) return FingerType.Index;
            if (segment.Contains("中指")) return FingerType.Middle;
            if (segment.Contains("薬指")) return FingerType.Ring;
            if (segment.Contains("小指")) return FingerType.Pinky;
        }
        return null;
    }

    private static readonly string[] FingerAffixes =
    {
        "left", "right", "l", "r", "hand", "lefthand", "righthand", "handl", "handr", "f", "finger", "fingers",
        "digit", "proximal", "intermediate", "distal", "metacarpal", "meta", "tip", "end", "prox", "inter", "dist", "base",
    };

    private static bool HasWord(List<string> names, string word)
    {
        foreach (var segment in names)
        {
            int at = segment.IndexOf(word, System.StringComparison.Ordinal);
            if (at < 0)
                continue;
            if (IsAffix(segment.Substring(0, at)) && IsAffix(segment.Substring(at + word.Length)))
                return true;
        }
        return false;
    }

    private static bool IsAffix(string part) => part.Length == 0 || System.Array.IndexOf(FingerAffixes, part) >= 0;

    // segment from a keyword, else the trailing number
    // numbering differs, of course, the thumbs first joint is its metacarpal, other fingers start at the proximal
    // defaults to Proximal so a bare "Thumb"/"Index" still lands on a real segment
    private static FingerSegmentType DetectFingerSegment(string t, List<string> names, FingerType finger)
    {
        if (t.Contains("metacarpal") || t.Contains("meta")) return FingerSegmentType.Metacarpal;
        if (t.Contains("proximal")) return FingerSegmentType.Proximal;
        if (t.Contains("intermediate")) return FingerSegmentType.Intermediate;
        if (t.Contains("distal")) return FingerSegmentType.Distal;
        if (t.Contains("tip") || names.Contains("end") || t.Contains('先')) return FingerSegmentType.Tip;

        int num = LastNumber(t);
        // 親指 counts from ０, its metacarpal, the other fingers from １ - xlinka
        if (finger == FingerType.Thumb && t.Contains("親指"))
            num++;
        if (finger == FingerType.Thumb)
            return num switch
            {
                1 => FingerSegmentType.Metacarpal,
                2 => FingerSegmentType.Proximal,
                3 => FingerSegmentType.Distal,
                >= 4 => FingerSegmentType.Tip,
                _ => FingerSegmentType.Proximal,
            };
        return num switch
        {
            1 => FingerSegmentType.Proximal,
            2 => FingerSegmentType.Intermediate,
            3 => FingerSegmentType.Distal,
            >= 4 => FingerSegmentType.Tip,
            _ => FingerSegmentType.Proximal,
        };
    }

    // last digit run anywhere ("Thumb1", "Thumb1_L", "thumb_01", "親指１"), 0 when none
    private static int LastNumber(string t)
    {
        int end = -1;
        for (int i = t.Length - 1; i >= 0; i--)
            if (char.IsDigit(t[i])) { end = i; break; }
        if (end < 0) return 0;
        int start = end;
        while (start - 1 >= 0 && char.IsDigit(t[start - 1])) start--;
        var digits = new System.Text.StringBuilder(end - start + 1);
        for (int i = start; i <= end; i++)
            digits.Append((char)('0' + (int)char.GetNumericValue(t[i])));
        return int.TryParse(digits.ToString(), out var n) ? n : 0;
    }

    // ----- GEOMETRIC SIDE VALIDATION --------------------------------------------------------------------

    // world metres, below this no side can be read from a root pair
    private const float SideMinSeparation = 0.02f;

    // fraction of the pairs separation a bone has to sit off the midline to count as on a side
    // nearer the midline is left alone, never guessed, clavicles start at the sternum and a resting hand can hang
    // near the centre line
    private const float SideMarginFraction = 0.25f;

    // a mirrored pair's roots have to spread at least this fraction of hips->neck before a swap
    private const float MirrorMinSpanFraction = 0.25f;

    private struct LimbPair
    {
        public BodyNode LeftRoot;
        public BodyNode RightRoot;
        public Slot Left;
        public Slot Right;
        public float3 Mid;     // midpoint of the two roots
        public float3 Axis;    // RIGHT root -> LEFT root, horizontal, unit
        public float Span;     // horizontal distance between the roots
    }

    private struct SideResult
    {
        public bool Changed;
        public bool HandRekeyed;
    }

    // guessed labels can be repaired but explicit humanoid tables only get a warning - xlinka
    public bool ValidateLimbSides(SkeletonBuilder? skeleton, bool reportOnly = false)
    {
        Dictionary<Slot, BodyNode>? classified = null;
        if (!reportOnly && skeleton != null && skeleton.IsBuilt.Value)
        {
            classified = new Dictionary<Slot, BodyNode>();
            for (int i = 0; i < skeleton.BoneCount; i++)
            {
                var boneSlot = skeleton.BoneSlots[i];
                if (boneSlot == null || boneSlot.IsDestroyed || IsExcludedFromIK(skeleton.BoneNames[i]))
                    continue;
                classified[boneSlot] = ClassifyBoneName(skeleton.BoneNames[i], out _);
            }
        }

        var result = ValidateLimbSidesCore(classified, reportOnly);
        // a re-keyed hand needs its fingers found again. populate runs this itself right after, this entry is for
        // rigs that arrive already keyed like package imports
        if (result.HandRekeyed)
            DetectHandRigs();
        return result.Changed;
    }

    private void ValidateLimbSides(Dictionary<Slot, BodyNode> classified) => ValidateLimbSidesCore(classified);

    private SideResult ValidateLimbSidesCore(Dictionary<Slot, BodyNode>? classified, bool reportOnly = false)
    {
        var result = default(SideResult);

        if (!TryPair(BodyNode.LeftUpperArm, BodyNode.RightUpperArm, out var arms)
            || !TryPair(BodyNode.LeftUpperLeg, BodyNode.RightUpperLeg, out var legs))
        {
            LumoraLogger.Debug("HumanoidRig: side check skipped - needs both upper arms and both upper legs mapped");
            return result;
        }
        if (arms.Span < SideMinSeparation || legs.Span < SideMinSeparation)
        {
            LumoraLogger.Warn($"HumanoidRig: side check skipped - paired roots too close to read a side "
                            + $"(arms {arms.Span:F3} m, legs {legs.Span:F3} m)");
            return result;
        }

        bool haveRight = TryLabelFreeRight(out float3 physicalRight, out string cues);
        if (haveRight)
        {
            bool armsSwapped = CheckPairMirror("arms", in arms, physicalRight, cues, BodyNode.LeftShoulder, BodyNode.LeftPinky_Tip, reportOnly);
            bool legsSwapped = CheckPairMirror("legs", in legs, physicalRight, cues, BodyNode.LeftUpperLeg, BodyNode.LeftToes, reportOnly);
            if (armsSwapped || legsSwapped)
            {
                result.Changed = true;
                // roots moved, re-read the pairs so the chain checks measure the new keys
                TryPair(BodyNode.LeftUpperArm, BodyNode.RightUpperArm, out arms);
                TryPair(BodyNode.LeftUpperLeg, BodyNode.RightUpperLeg, out legs);
            }
            // eyes only swap on a whole-body mirror, a lone eye-name mix-up proves nothing
            if (armsSwapped && legsSwapped && CheckEyeMirror(physicalRight))
                result.Changed = true;
        }
        else
        {
            LumoraLogger.Warn("HumanoidRig: cannot verify left/right labels against the body - no label-free "
                            + $"forward cue ({cues}); a fully mirrored rig would pass unnoticed here");
        }

        result.Changed |= CheckChainSides(in arms, Chirality.Left, classified, reportOnly, ref result.HandRekeyed);
        result.Changed |= CheckChainSides(in arms, Chirality.Right, classified, reportOnly, ref result.HandRekeyed);
        result.Changed |= CheckChainSides(in legs, Chirality.Left, classified, reportOnly, ref result.HandRekeyed);
        result.Changed |= CheckChainSides(in legs, Chirality.Right, classified, reportOnly, ref result.HandRekeyed);

        if (!result.Changed)
        {
            LumoraLogger.Debug("HumanoidRig: limb sides verified geometrically, no re-key needed "
                           + (haveRight ? $"(physical right from {cues}; " : $"(labels vs body UNVERIFIED: {cues}; ")
                           + $"arms span={arms.Span:F3} m, legs span={legs.Span:F3} m)");
        }
        return result;
    }

    private bool TryPair(BodyNode leftRoot, BodyNode rightRoot, out LimbPair pair)
    {
        pair = default;
        var left = TryGetBone(leftRoot);
        var right = TryGetBone(rightRoot);
        if (left == null || right == null || left.IsDestroyed || right.IsDestroyed)
            return false;

        float3 lp = left.GlobalPosition;
        float3 rp = right.GlobalPosition;
        float3 axis = lp - rp;
        axis.y = 0f;
        pair.LeftRoot = leftRoot;
        pair.RightRoot = rightRoot;
        pair.Left = left;
        pair.Right = right;
        pair.Mid = (lp + rp) * 0.5f;
        pair.Span = axis.Length;
        pair.Axis = pair.Span > 1e-6f ? axis / pair.Span : float3.Zero;
        return true;
    }

    private bool TryLabelFreeRight(out float3 right, out string cues)
    {
        right = float3.Zero;
        var votes = new List<(string name, float3 dir)>(3);
        if (TryEyeForward(out float3 eyes)) votes.Add(("eyes", eyes));
        if (TryToeForward(out float3 toes)) votes.Add(("toes", toes));
        if (TryKneeForward(out float3 knees)) votes.Add(("knees", knees));

        if (votes.Count == 0)
        {
            cues = "no eye bones, no toe bones, knees straight";
            return false;
        }

        float3 sum = float3.Zero;
        foreach (var vote in votes)
            sum += vote.dir;
        sum.y = 0f;
        if (sum.LengthSquared < 1e-8f)
        {
            cues = "cues cancel out";
            return false;
        }
        float3 forward = sum.Normalized;

        var names = new System.Text.StringBuilder();
        foreach (var vote in votes)
        {
            if (float3.Dot(vote.dir, forward) < 0.5f)
            {
                cues = $"cues disagree ({DescribeVotes(votes)})";
                return false;
            }
            if (names.Length > 0) names.Append('+');
            names.Append(vote.name);
        }

        float3 up = float3.Up;
        var hips = TryGetBone(BodyNode.Hips);
        var head = TryGetBone(BodyNode.Head);
        if (hips != null && head != null && !hips.IsDestroyed && !head.IsDestroyed)
        {
            float3 spine = head.GlobalPosition - hips.GlobalPosition;
            if (spine.LengthSquared > 1e-8f)
                up = spine.Normalized;
        }

        right = float3.Cross(forward, up);
        right.y = 0f;
        cues = names.ToString();
        if (right.LengthSquared < 1e-8f)
        {
            cues += " (degenerate up)";
            return false;
        }
        right = right.Normalized;
        return true;
    }

    private static string DescribeVotes(List<(string name, float3 dir)> votes)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var vote in votes)
        {
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(vote.name).Append('=').Append(vote.dir);
        }
        return sb.ToString();
    }

    private bool TryEyeForward(out float3 dir)
    {
        dir = float3.Zero;
        var head = TryGetBone(BodyNode.Head);
        var left = TryGetBone(BodyNode.LeftEye);
        var right = TryGetBone(BodyNode.RightEye);
        if (head == null || left == null || right == null || head.IsDestroyed || left.IsDestroyed || right.IsDestroyed)
            return false;

        float3 d = (left.GlobalPosition + right.GlobalPosition) * 0.5f - head.GlobalPosition;
        d.y = 0f;
        float minOffset = 0.005f;
        var hips = TryGetBone(BodyNode.Hips);
        if (hips != null && !hips.IsDestroyed)
            minOffset = System.MathF.Max(minOffset, 0.01f * float3.Distance(head.GlobalPosition, hips.GlobalPosition));
        if (d.LengthSquared < minOffset * minOffset)
            return false;
        dir = d.Normalized;
        return true;
    }

    // knee bend summed over both legs, the lower-leg joint sits in front of the hip->foot line standing or sitting,
    // plantigrade or digitigrade. a straight leg adds nothing
    private bool TryKneeForward(out float3 dir)
    {
        dir = float3.Zero;
        float3 sum = float3.Zero;
        Accumulate(BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot);
        Accumulate(BodyNode.RightUpperLeg, BodyNode.RightLowerLeg, BodyNode.RightFoot);
        sum.y = 0f;
        if (sum.LengthSquared < 1e-8f)
            return false;
        dir = sum.Normalized;
        return true;

        void Accumulate(BodyNode upperNode, BodyNode lowerNode, BodyNode footNode)
        {
            var upper = TryGetBone(upperNode);
            var lower = TryGetBone(lowerNode);
            var foot = TryGetBone(footNode);
            if (upper == null || lower == null || foot == null || upper.IsDestroyed || lower.IsDestroyed || foot.IsDestroyed)
                return;
            float3 line = foot.GlobalPosition - upper.GlobalPosition;
            float lineLen2 = line.LengthSquared;
            if (lineLen2 < 1e-8f)
                return;
            float3 toKnee = lower.GlobalPosition - upper.GlobalPosition;
            float3 bend = toKnee - line * (float3.Dot(toKnee, line) / lineLen2);
            bend.y = 0f;
            // under 5% of the leg length is a straight leg plus authoring noise
            if (bend.LengthSquared < lineLen2 * 0.0025f)
                return;
            sum += bend.Normalized;
        }
    }

    private bool CheckPairMirror(string label, in LimbPair pair, float3 physicalRight, string cues,
        BodyNode leftFirst, BodyNode leftLast, bool reportOnly = false)
    {
        float rightSide = float3.Dot(pair.Right.GlobalPosition - pair.Mid, physicalRight);
        float leftSide = float3.Dot(pair.Left.GlobalPosition - pair.Mid, physicalRight);
        float margin = pair.Span * SideMarginFraction;

        if (rightSide > margin && leftSide < -margin)
            return false;

        string? doubt = !(rightSide < -margin && leftSide > margin) ? "the roots sit too near the midline"
            : reportOnly ? "the humanoid table keys them this way"
            : MirrorDoubt(in pair, physicalRight, margin);

        if (doubt != null)
        {
            LumoraLogger.Warn($"HumanoidRig: {label} side ambiguous - {pair.RightRoot} '{pair.Right.SlotName.Value}' at "
                            + $"{rightSide:+0.000;-0.000} m and {pair.LeftRoot} '{pair.Left.SlotName.Value}' at "
                            + $"{leftSide:+0.000;-0.000} m along the physical right (from {cues}, margin {margin:F3} m), "
                            + $"{doubt}; keeping the labels");
            return false;
        }

        int moved = SwapSides(leftFirst, leftLast);
        LumoraLogger.Warn($"HumanoidRig: MIRRORED {label} - {pair.RightRoot} '{pair.Right.SlotName.Value}' sits "
                        + $"{rightSide:+0.000;-0.000} m and {pair.LeftRoot} '{pair.Left.SlotName.Value}' "
                        + $"{leftSide:+0.000;-0.000} m along the physical right (from {cues}, span {pair.Span:F3} m); "
                        + $"swapped {moved} bone(s) left<->right, fingers included");
        return true;
    }

    // real mirror = both sides intact, two or more levels past the margin on the wrong side, none on its own
    // measured root spread of hips->neck, arms 48-89%, legs 34-71%, a backpacks arms 19%
    private string? MirrorDoubt(in LimbPair pair, float3 physicalRight, float margin)
    {
        bool isArm = pair.LeftRoot == BodyNode.LeftUpperArm;
        BodyNode[] levels = isArm
            ? new[] { BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand }
            : new[] { BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot };

        foreach (var side in new[] { Chirality.Left, Chirality.Right })
        {
            float expected = side == Chirality.Right ? 1f : -1f;
            Slot? above = null;
            int mirrored = 0;
            foreach (var level in levels)
            {
                var node = level.GetSide(side);
                var bone = TryGetBone(node);
                if (bone == null || bone.IsDestroyed)
                    continue;
                if (above != null && !bone.IsDescendantOf(above))
                    return $"{node} '{bone.SlotName.Value}' does not hang under '{above.SlotName.Value}'";
                above = bone;
                float s = float3.Dot(bone.GlobalPosition - pair.Mid, physicalRight) * expected;
                if (s > margin)
                    return $"{node} '{bone.SlotName.Value}' sits on its own side ({s:F3} m)";
                if (s < -margin)
                    mirrored++;
            }
            if (mirrored < 2)
                return $"only {mirrored} {side} level(s) read mirrored";
        }

        var hips = TryGetBone(BodyNode.Hips);
        var top = TryGetBone(BodyNode.Neck) ?? TryGetBone(BodyNode.Head);
        if (hips != null && top != null && !hips.IsDestroyed && !top.IsDestroyed)
        {
            float torso = float3.Distance(hips.GlobalPosition, top.GlobalPosition);
            if (torso > 1e-4f && pair.Span < MirrorMinSpanFraction * torso)
                return $"the roots span only {100f * pair.Span / torso:F0}% of hips->neck";
        }
        return null;
    }

    private bool CheckEyeMirror(float3 physicalRight)
    {
        var left = TryGetBone(BodyNode.LeftEye);
        var right = TryGetBone(BodyNode.RightEye);
        if (left == null || right == null || left.IsDestroyed || right.IsDestroyed)
            return false;

        float3 mid = (left.GlobalPosition + right.GlobalPosition) * 0.5f;
        float3 span = left.GlobalPosition - right.GlobalPosition;
        span.y = 0f;
        float margin = span.Length * SideMarginFraction;
        if (span.Length < 0.002f)
            return false;
        float rightSide = float3.Dot(right.GlobalPosition - mid, physicalRight);
        float leftSide = float3.Dot(left.GlobalPosition - mid, physicalRight);
        if (!(rightSide < -margin && leftSide > margin))
            return false;

        SwapSides(BodyNode.LeftEye, BodyNode.LeftEye);
        LumoraLogger.Warn($"HumanoidRig: MIRRORED eyes - RightEye '{right.SlotName.Value}' at {rightSide:+0.000;-0.000} m, "
                        + $"LeftEye '{left.SlotName.Value}' at {leftSide:+0.000;-0.000} m along the physical right; swapped");
        return true;
    }

    // swaps [leftFirst..leftLast] with the right side. both sides cleared first so a half-filled pair can't collide with itself
    private int SwapSides(BodyNode leftFirst, BodyNode leftLast)
    {
        var moved = new List<(BodyNode node, Slot bone)>();
        for (var n = leftFirst; n <= leftLast; n++)
        {
            var r = n.GetRightSide();
            var leftBone = TryGetBone(n);
            var rightBone = TryGetBone(r);
            if (leftBone != null) moved.Add((r, leftBone));
            if (rightBone != null) moved.Add((n, rightBone));
            Bones.Remove(n);
            Bones.Remove(r);
        }
        foreach (var (node, bone) in moved)
            SetBone(node, bone);
        return moved.Count;
    }

    // optional shoulder sits ABOVE the root so theres no anchor to search under, a wrong-sided one is reported and left
    private bool CheckChainSides(in LimbPair pair, Chirality side, Dictionary<Slot, BodyNode>? classified,
        bool reportOnly, ref bool handRekeyed)
    {
        bool isArm = pair.LeftRoot == BodyNode.LeftUpperArm;
        BodyNode[] chain = isArm
            ? new[] { BodyNode.LeftShoulder, BodyNode.LeftUpperArm, BodyNode.LeftLowerArm, BodyNode.LeftHand }
            : new[] { BodyNode.LeftUpperLeg, BodyNode.LeftLowerLeg, BodyNode.LeftFoot, BodyNode.LeftToes };
        int rootIndex = isArm ? 1 : 0;
        float expected = side == Chirality.Left ? 1f : -1f;
        float margin = pair.Span * SideMarginFraction;
        if (pair.Axis.LengthSquared < 0.5f)
            return false;

        bool changed = false;
        Slot? anchor = null;
        for (int i = 0; i < chain.Length; i++)
        {
            var node = chain[i].GetSide(side);
            var bone = TryGetBone(node);
            if (bone == null || bone.IsDestroyed)
                continue;

            // positive = on the chain's own side
            float s = float3.Dot(bone.GlobalPosition - pair.Mid, pair.Axis) * expected;
            if (s >= -margin)
            {
                if (i >= rootIndex)
                    anchor = bone;
                continue;
            }

            if (reportOnly)
            {
                LumoraLogger.Warn($"HumanoidRig: {node} '{bone.SlotName.Value}' sits {(-s):F3} m on the WRONG side of the "
                                + $"{pair.RightRoot}->{pair.LeftRoot} line (margin {margin:F3} m); kept, the humanoid table keys it");
                continue;
            }

            if (i < rootIndex || anchor == null)
            {
                LumoraLogger.Warn($"HumanoidRig: {node} '{bone.SlotName.Value}' sits {(-s):F3} m on the WRONG side of the "
                                + $"{pair.RightRoot}->{pair.LeftRoot} line (margin {margin:F3} m) and has no chain bone above it "
                                + "to search under; left as named");
                continue;
            }

            var candidate = FindSideCandidate(node, anchor, classified, in pair, expected, margin);
            if (candidate == null)
            {
                LumoraLogger.Warn($"HumanoidRig: {node} '{bone.SlotName.Value}' sits {(-s):F3} m on the WRONG side of the "
                                + $"{pair.RightRoot}->{pair.LeftRoot} line (margin {margin:F3} m) but no correct-side bone "
                                + $"under '{anchor.SlotName.Value}' is named {node} or unclassified; left as named, NOT guessed");
                continue;
            }

            float cs = float3.Dot(candidate.GlobalPosition - pair.Mid, pair.Axis) * expected;
            LumoraLogger.Warn($"HumanoidRig: re-keyed {node}: '{bone.SlotName.Value}' ({(-s):F3} m wrong side) -> "
                            + $"'{candidate.SlotName.Value}' ({cs:F3} m correct side), found under '{anchor.SlotName.Value}'");
            SetBone(node, candidate);
            anchor = candidate;
            changed = true;
            if (node.IsHand())
            {
                handRekeyed = true;
                changed |= DropStrayFingers(side, candidate, classified) > 0;
            }
        }

        if (isArm && !reportOnly)
        {
            var hand = TryGetBone(BodyNode.LeftHand.GetSide(side));
            if (hand != null && !hand.IsDestroyed && DropStrayFingers(side, hand, classified) > 0)
            {
                changed = true;
                handRekeyed = true;
            }
        }
        return changed;
    }

    // no table, same-named slots only, an unclassified slot under an arm could be a prop, collider or equipped object
    private Slot? FindSideCandidate(BodyNode node, Slot anchor, Dictionary<Slot, BodyNode>? classified,
        in LimbPair pair, float expected, float margin)
    {
        Slot? best = null;
        int bestRank = int.MaxValue;
        int bestDepth = int.MaxValue;
        foreach (var slot in OwnParts.Descendants(anchor))
        {
            if (slot == null || slot.IsDestroyed || IsExcludedFromIK(slot.SlotName.Value))
                continue;

            var keyed = GetBoneType(slot);
            if (keyed != BodyNode.NONE && keyed != node)
                continue;

            int rank;
            if (classified != null)
            {
                if (!classified.TryGetValue(slot, out var cls))
                    continue;   // not a skeleton bone at all
                if (cls == node) rank = 0;
                else if (cls == BodyNode.NONE) rank = 1;
                else continue;
            }
            else
            {
                if (ClassifyBoneName(slot.SlotName.Value, out _) != node)
                    continue;
                rank = 0;
            }

            float s = float3.Dot(slot.GlobalPosition - pair.Mid, pair.Axis) * expected;
            if (s < margin)
                continue;

            int depth = DepthBelow(anchor, slot);
            if (rank < bestRank || (rank == bestRank && depth < bestDepth))
            {
                best = slot;
                bestRank = rank;
                bestDepth = depth;
            }
        }
        return best;
    }

    private static int DepthBelow(Slot ancestor, Slot slot)
    {
        int depth = 0;
        var p = slot.Parent;
        while (p != null && p != ancestor && depth < 256)
        {
            depth++;
            p = p.Parent;
        }
        return depth;
    }

    // drops this side's palm and finger keys not under hand, returns the count
    // a dropped key gets searched again by name inside the hand so a stray sitting shallower than the real finger
    // doesn't cost the finger -xlinka
    private int DropStrayFingers(Chirality side, Slot hand, Dictionary<Slot, BodyNode>? classified = null)
    {
        int dropped = 0;
        var names = new System.Text.StringBuilder();
        var start = BodyNode.LeftPalm.GetSide(side);
        var end = BodyNode.LeftPinky_Tip.GetSide(side);
        var gone = new List<BodyNode>();
        for (var n = start; n <= end; n++)
        {
            var bone = TryGetBone(n);
            if (bone == null || bone.IsDestroyed || bone.IsDescendantOf(hand))
                continue;
            if (names.Length > 0) names.Append(", ");
            names.Append(n).Append("='").Append(bone.SlotName.Value).Append('\'');
            Bones.Remove(n);
            gone.Add(n);
            dropped++;
        }
        if (dropped > 0)
        {
            int found = 0;
            foreach (var node in gone)
            {
                Slot? best = null;
                int bestDepth = int.MaxValue;
                foreach (var slot in OwnParts.Descendants(hand))
                {
                    if (slot == null || slot.IsDestroyed || IsExcludedFromIK(slot.SlotName.Value) || GetBoneType(slot) != BodyNode.NONE)
                        continue;
                    var type = classified != null
                        ? (classified.TryGetValue(slot, out var known) ? known : BodyNode.NONE)
                        : ClassifyBoneName(slot.SlotName.Value);
                    if (type != node)
                        continue;
                    int depth = DepthBelow(hand, slot);
                    if (depth < bestDepth)
                    {
                        best = slot;
                        bestDepth = depth;
                    }
                }
                if (best != null)
                {
                    SetBone(node, best);
                    found++;
                }
            }
            LumoraLogger.Warn($"HumanoidRig: dropped {dropped} {side} finger key(s) not under hand '{hand.SlotName.Value}' "
                            + $"({names}); {found} found again by name under the hand, geometric finger detection will rebuild what it can");
        }
        return dropped;
    }

    // ----- GEOMETRIC FINGER DETECTION -------------------------------------------------------------------

    // names during populate come first, a hand left short or out of order gets its own finger names then its shape - xlinka
    public void DetectHandRigs()
    {
        foreach (var side in HandSides)
        {
            var hand = TryGetBone(side.HandNode());
            if (hand != null && !hand.IsDestroyed && (!HasCompleteHand(side) || !FingersInOrder(side)))
                ReadHand(hand, side);
        }
    }

    private static readonly Chirality[] HandSides = { Chirality.Left, Chirality.Right };

    private void ReadHand(Slot hand, Chirality side)
    {
        KeyFingersByName(hand, side);
        if (!HasCompleteHand(side) || !FingersInOrder(side))
            DetectHandRig(hand, side);
    }

    // equip asks, a hand short of fingers is read again so bones renamed or moved in game since import count - xlinka
    public bool HandPoserReady(Chirality side, out string? why)
    {
        why = null;
        var hand = TryGetBone(side.HandNode());
        if (hand == null || hand.IsDestroyed)
        {
            why = "no hand bone";
            return false;
        }
        if (!HasMinimalHand(side) || !FingersInOrder(side))
            ReadHand(hand, side);
        if (HasMinimalHand(side))
            return true;
        why = $"'{hand.SlotName.Value}' has {PosableFingerCount(side)} finger(s) with a knuckle and a joint past it, 2 needed "
            + $"(joints: thumb {FingerSegmentCount(FingerType.Thumb, side, false)}, index {FingerSegmentCount(FingerType.Index, side, false)}, "
            + $"middle {FingerSegmentCount(FingerType.Middle, side, false)}, ring {FingerSegmentCount(FingerType.Ring, side, false)}, "
            + $"little {FingerSegmentCount(FingerType.Pinky, side, false)})";
        return false;
    }

    // each finger's joints run outward from the hand, an inverted thumb or a joint keyed off the line fails this - xlinka
    public bool FingersInOrder(Chirality side)
    {
        for (var finger = FingerType.Thumb; finger <= FingerType.Pinky; finger++)
        {
            Slot? previous = null;
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Tip; type++)
            {
                if (!finger.IsValidFinger(type) || TryGetBone(finger.ComposeFinger(type, side)) is not { IsDestroyed: false } bone)
                    continue;
                if (previous != null && !bone.IsDescendantOf(previous))
                    return false;
                previous = bone;
            }
        }
        return true;
    }

    // fingers with two or more joints, thumb included - xlinka
    private (int rank, int fingers) HandScore(Chirality side)
    {
        int fingers = FingerSegmentCount(FingerType.Thumb, side, excludeMetacarpal: false) >= 2 ? 1 : 0;
        fingers += PosableFingerCount(side);
        return (HasCompleteHand(side) ? 2 : HasMinimalHand(side) ? 1 : 0, fingers);
    }

    private List<(BodyNode node, Slot bone)> TakeFingers(Chirality side)
    {
        var kept = new List<(BodyNode node, Slot bone)>();
        var start = BodyNode.LeftThumb_Metacarpal.GetSide(side);
        var end = BodyNode.LeftPinky_Tip.GetSide(side);
        for (var n = start; n <= end; n++)
        {
            if (TryGetBone(n) is { } bone)
                kept.Add((n, bone));
            Bones.Remove(n);
        }
        return kept;
    }

    private void PutFingersBack(Chirality side, List<(BodyNode node, Slot bone)> kept)
    {
        TakeFingers(side);
        foreach (var (node, bone) in kept)
            SetBone(node, bone);
    }

    // finger names under the hand, sideless ones take its side, numbers that don't count cleanly go by place outward - xlinka
    private int KeyFingersByName(Slot hand, Chirality side)
    {
        var named = new Dictionary<FingerType, List<(Slot slot, FingerSegmentType segment, int depth, int order)>>();
        int order = 0;
        foreach (var slot in OwnParts.Descendants(hand))
        {
            if (slot == null || slot.IsDestroyed)
                continue;
            var keyedAs = GetBoneType(slot);
            if (keyedAs != BodyNode.NONE && !(keyedAs.IsFinger() && keyedAs.GetChirality() == side))
                continue;
            var node = FingerOnHand(slot.SlotName.Value, side);
            if (node == BodyNode.NONE)
                continue;
            if (!named.TryGetValue(node.GetFingerType(), out var list))
                named[node.GetFingerType()] = list = new();
            list.Add((slot, node.GetFingerSegmentType(), DepthBelow(hand, slot), order++));
        }

        int keyed = 0;
        foreach (var (finger, bones) in named)
        {
            bones.Sort((a, b) => a.depth != b.depth ? a.depth.CompareTo(b.depth) : a.order.CompareTo(b.order));
            // the line down to its deepest named bone, a gem or nail hung off the side stays out - xlinka
            var deepest = bones[0];
            foreach (var b in bones)
                if (b.depth > deepest.depth) deepest = b;
            var line = bones.FindAll(b => ReferenceEquals(b.slot, deepest.slot) || deepest.slot.IsDescendantOf(b.slot));

            bool clean = true;
            for (int i = 1; i < line.Count; i++)
                clean &= line[i].segment > line[i - 1].segment;

            // keys off the line or at other joints than the names say came from a table, left alone - xlinka
            bool mixed = false;
            for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Tip && !mixed; type++)
            {
                if (!finger.IsValidFinger(type) || TryGetBone(finger.ComposeFinger(type, side)) is not { } bone)
                    continue;
                int at = line.FindIndex(b => ReferenceEquals(b.slot, bone));
                mixed = at < 0 || clean && line[at].segment != type;
            }
            if (mixed)
                continue;

            var segments = new FingerSegmentType[line.Count];
            if (clean)
            {
                for (int i = 0; i < line.Count; i++)
                    segments[i] = line[i].segment;
            }
            else
            {
                var layout = finger == FingerType.Thumb
                    ? new[] { FingerSegmentType.Metacarpal, FingerSegmentType.Proximal, FingerSegmentType.Distal, FingerSegmentType.Tip }
                    : new[] { FingerSegmentType.Metacarpal, FingerSegmentType.Proximal, FingerSegmentType.Intermediate, FingerSegmentType.Distal, FingerSegmentType.Tip };
                int offset = finger != FingerType.Thumb && line[0].segment != FingerSegmentType.Metacarpal && line.Count < layout.Length ? 1 : 0;
                for (int i = 0; i < line.Count; i++)
                    segments[i] = i + offset < layout.Length ? layout[i + offset] : (FingerSegmentType)(-1);
                for (var type = FingerSegmentType.Metacarpal; type <= FingerSegmentType.Tip; type++)
                    if (finger.IsValidFinger(type)) Bones.Remove(finger.ComposeFinger(type, side));
            }
            for (int i = 0; i < line.Count; i++)
            {
                if (segments[i] < 0)
                    continue;
                var node = finger.ComposeFinger(segments[i], side);
                if (Bones.ContainsKey(node))
                    continue;
                SetBone(node, line[i].slot);
                keyed++;
            }
        }
        return keyed;
    }

    private static BodyNode FingerOnHand(string? name, Chirality side)
    {
        if (string.IsNullOrEmpty(name) || IsExcludedFromIK(name))
            return BodyNode.NONE;
        var node = ClassifyBoneName(name, out _);
        if (node != BodyNode.NONE)
            return node.IsFinger() && node.GetChirality() == side ? node : BodyNode.NONE;
        var names = SplitName(name);
        if (names.Contains("twist") || DetectChirality(names) != null || WrittenSide(name) != null)
            return BodyNode.NONE;
        var finger = DetectFingerType(names);
        if (!finger.HasValue)
            return BodyNode.NONE;
        return finger.Value.ComposeFinger(DetectFingerSegment(name.ToLowerInvariant(), names, finger.Value), side);
    }

    // shape only. never leaves the side with fewer fingers than it had, a failed or poorer read puts the keys back - xlinka
    public bool DetectHandRig(Slot hand, Chirality chirality)
    {
        var before = HandScore(chirality);
        var kept = TakeFingers(chirality);

        var fingers = FindFingers(hand, chirality);
        if (fingers != null)
        {
            foreach (var f in fingers)
            {
                if (f.Type == FingerType.Thumb)
                    f.Assign(this, chirality);
            }
            foreach (var f in fingers)
            {
                if (f.Type is { } type && type != FingerType.Thumb)
                    f.Assign(this, chirality);
            }
            var after = HandScore(chirality);
            if (after.fingers > 0 && after.rank >= before.rank && after.fingers >= before.fingers)
                return true;
        }

        PutFingersBack(chirality, kept);
        return false;
    }

    // cos 70 degrees off the forearm, a thumb sits near 45 and a bracelet round the wrist near 90 - xlinka
    private const float FingerMinAlong = 0.34f;

    // under this share of the median chain is a stub, a gem or a nail - xlinka
    private const float FingerMinSpan = 0.3f;

    // past this share of the forearm a chain is a prop in the hand - xlinka
    private const float FingerMaxReach = 1.5f;

    // short of five chains the shortest is a thumb past this turn off the rest, or half it and leaning out most - xlinka
    private const float ThumbMinTurnDegrees = 20f;

    // off the hand, or off a palm bone below it with the thumb maybe still on the hand - xlinka
    private List<FingerCandidate>? FindFingers(Slot hand, Chirality side)
    {
        var skinned = SkinnedBones();
        var arm = TryGetBone(BodyNode.LeftLowerArm.GetSide(side)) ?? hand.Parent;
        var along = arm != null && !arm.IsDestroyed ? hand.GlobalPosition - arm.GlobalPosition : float3.Zero;

        var best = FingersUnder(hand, hand, skinned, along);
        if (best.Count < 3)
        {
            foreach (var wrapper in hand.Children)
            {
                if (!IsBoneLike(wrapper, skinned) || GetBoneType(wrapper) is not (BodyNode.NONE or BodyNode.LeftPalm or BodyNode.RightPalm))
                    continue;
                var inner = FingersUnder(hand, wrapper, skinned, along);
                foreach (var c in best)
                {
                    if (!ReferenceEquals(c.Root, wrapper))
                        inner.Add(c);
                }
                if (inner.Count > best.Count)
                    best = inner;
            }
        }
        if (best.Count < 2)
            return null;
        TypeFingers(best);
        return best;
    }

    private List<FingerCandidate> FingersUnder(Slot hand, Slot at, HashSet<Slot> skinned, float3 along)
    {
        var found = new List<FingerCandidate>();
        foreach (var child in at.Children)
        {
            if (!IsBoneLike(child, skinned))
                continue;
            var keyed = GetBoneType(child);
            if (keyed != BodyNode.NONE && !keyed.IsFinger())
                continue;
            var candidate = new FingerCandidate(hand, child, skinned);
            if (candidate.Segments.Count >= 2)
                found.Add(candidate);
        }
        if (found.Count == 0)
            return found;

        var spans = new List<float>();
        foreach (var c in found)
            spans.Add(c.Span);
        spans.Sort();
        float median = spans[spans.Count / 2];
        float forearm = along.Length;
        var forward = forearm > 1e-6f ? along / forearm : float3.Zero;

        var kept = new List<FingerCandidate>();
        foreach (var c in found)
        {
            if (c.Span < median * FingerMinSpan)
                continue;
            if (forearm > 1e-6f)
            {
                var reach = c.Segments[^1].GlobalPosition - hand.GlobalPosition;
                if (reach.Length > forearm * FingerMaxReach || reach.LengthSquared < 1e-12f)
                    continue;
                c.Along = float3.Dot(reach.Normalized, forward);
                if (c.Along < FingerMinAlong)
                    continue;
            }
            kept.Add(c);
        }
        return kept;
    }

    private void TypeFingers(List<FingerCandidate> fingers)
    {
        FingerCandidate? thumb = null;
        bool allNamed = true;
        foreach (var f in fingers)
        {
            if (f.NamedType == FingerType.Thumb && thumb == null)
                thumb = f;
            allNamed &= f.NamedType.HasValue;
        }
        // thumb = name hit first, else the shortest chain
        if (thumb == null && !allNamed && fingers.Count >= 3)
        {
            float min = float.MaxValue;
            foreach (var f in fingers)
                if (f.Length < min) { min = f.Length; thumb = f; }
            if (thumb != null && fingers.Count < 5 && !TurnsLikeThumb(thumb, fingers))
                thumb = null;
        }

        var others = new List<FingerCandidate>();
        foreach (var f in fingers)
            if (f != thumb) others.Add(f);
        if (thumb != null)
        {
            thumb.Type = FingerType.Thumb;
            // rest sorted by distance from the thumb root, nearest = index, farthest = pinky
            var thumbRoot = thumb.Root.GlobalPosition;
            others.Sort((a, b) =>
                float3.Distance(a.Root.GlobalPosition, thumbRoot)
                    .CompareTo(float3.Distance(b.Root.GlobalPosition, thumbRoot)));
        }
        else if ((WorldForwardAxis ?? GuessForwardAxis()) is { } front)
        {
            // no thumb, the index is the root furthest to the body's front - xlinka
            others.Sort((a, b) => float3.Dot(b.Root.GlobalPosition, front).CompareTo(float3.Dot(a.Root.GlobalPosition, front)));
        }

        var order = new[] { FingerType.Index, FingerType.Middle, FingerType.Ring, FingerType.Pinky };
        for (int i = 0; i < others.Count && i < order.Length; i++)
            others[i].Type = order[i];

        // a four-finger hand with no ring named finger by finger keeps its names, distance from the thumb alone would
        // make its little finger the ring -xlinka
        var named = new HashSet<FingerType>();
        foreach (var f in others)
            if (f.NamedType is { } type && type != FingerType.Thumb)
                named.Add(type);
        if (named.Count == others.Count && others.Count <= order.Length)
        {
            foreach (var f in others)
                f.Type = f.NamedType!.Value;
        }
    }

    private static bool TurnsLikeThumb(FingerCandidate thumb, List<FingerCandidate> fingers)
    {
        float turn = TurnFromOthers(thumb, fingers);
        if (turn >= ThumbMinTurnDegrees)
            return true;
        if (turn < ThumbMinTurnDegrees * 0.5f)
            return false;
        float along = float.MaxValue;
        foreach (var f in fingers)
            if (f != thumb) along = System.MathF.Min(along, f.Along);
        return thumb.Along < along - 0.05f;
    }

    private static float TurnFromOthers(FingerCandidate thumb, List<FingerCandidate> fingers)
    {
        var mean = float3.Zero;
        foreach (var f in fingers)
            if (f != thumb) mean += f.Direction;
        if (mean.LengthSquared < 1e-12f || thumb.Direction.LengthSquared < 1e-12f)
            return 180f;
        float cos = System.Math.Clamp(float3.Dot(mean.Normalized, thumb.Direction), -1f, 1f);
        return System.MathF.Acos(cos) * (180f / System.MathF.PI);
    }

    private HashSet<Slot> SkinnedBones()
    {
        var bones = new HashSet<Slot>();
        if (Slot == null || Slot.IsDestroyed)
            return bones;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(Slot))
        {
            foreach (var bone in skeleton.BoneSlots)
                if (bone is { IsDestroyed: false }) bones.Add(bone);
        }
        return bones;
    }

    // skeleton bones only, colliders and attachments under a finger never make a chain, no skeleton takes bare slots - xlinka
    private static bool IsBoneLike(Slot? slot, HashSet<Slot> skinned)
        => slot is { IsDestroyed: false } && !IsExcludedFromIK(slot.SlotName.Value)
           && (skinned.Count > 0 ? skinned.Contains(slot) : slot.Components.Count == 0);

    // longest chain below, straightest on a tie, two bare ends stop it, past three joints a leaf must run on straight - xlinka
    private static Slot? Continuation(Slot node, Slot from, HashSet<Slot> skinned, int joints)
    {
        var incoming = node.GlobalPosition - from.GlobalPosition;
        Slot? best = null;
        int bestDepth = -1;
        float bestAlign = float.MinValue;
        int tied = 0;
        foreach (var child in node.Children)
        {
            if (!IsBoneLike(child, skinned))
                continue;
            int depth = ChainDepth(child, skinned, 0);
            var step = child.GlobalPosition - node.GlobalPosition;
            float align = incoming.LengthSquared > 1e-12f && step.LengthSquared > 1e-12f
                ? float3.Dot(incoming.Normalized, step.Normalized) : 0f;
            if (depth == 0 && joints >= 3 && align < 0.96f)
                continue;
            if (depth > bestDepth)
            {
                best = child;
                bestDepth = depth;
                bestAlign = align;
                tied = 1;
            }
            else if (depth == bestDepth)
            {
                tied++;
                if (align > bestAlign)
                {
                    best = child;
                    bestAlign = align;
                }
            }
        }
        return bestDepth == 0 && tied > 1 ? null : best;
    }

    private static int ChainDepth(Slot slot, HashSet<Slot> skinned, int level)
    {
        if (level >= 8)
            return 0;
        int deepest = 0;
        foreach (var child in slot.Children)
        {
            if (IsBoneLike(child, skinned))
                deepest = System.Math.Max(deepest, 1 + ChainDepth(child, skinned, level + 1));
        }
        return deepest;
    }

    private sealed class FingerCandidate
    {
        public readonly Slot Root;
        public readonly List<Slot> Segments = new();
        public readonly FingerType? NamedType;
        public float Length;
        public float Span;
        public float Along = 1f;
        public float3 Direction;
        public FingerType? Type;

        public FingerCandidate(Slot hand, Slot root, HashSet<Slot> skinned)
        {
            Root = root;
            NamedType = DetectFingerType(SplitName(root.Name.Value ?? string.Empty));

            var prev = hand;
            Slot? node = root;
            int guard = 0;
            while (node != null && guard++ < 8)
            {
                var from = prev;
                float step = float3.Distance(prev.GlobalPosition, node.GlobalPosition);
                if (step > 1e-5f)
                {
                    if (Segments.Count > 0)
                        Span += step;
                    Segments.Add(node);
                    Length += step;
                    prev = node;
                }
                node = Continuation(node, from, skinned, Segments.Count);
            }
            if (Segments.Count >= 2)
            {
                var line = Segments[^1].GlobalPosition - Segments[0].GlobalPosition;
                Direction = line.LengthSquared > 1e-12f ? line.Normalized : float3.Zero;
            }
        }

        // thumbs first bone is always its metacarpal off the wrist, 3-4 segments map metacarpal/proximal/distal/tip
        // finger metacarpals are rare, 3 bones = proximal/intermediate/distal, 4th = tip, metacarpal at 5 or by name -xlinka
        public void Assign(HumanoidRig rig, Chirality chirality)
        {
            if (Type is not { } type)
                return;
            FingerSegmentType[] layout = type == FingerType.Thumb
                ? new[] { FingerSegmentType.Metacarpal, FingerSegmentType.Proximal, FingerSegmentType.Distal, FingerSegmentType.Tip }
                : new[] { FingerSegmentType.Metacarpal, FingerSegmentType.Proximal, FingerSegmentType.Intermediate, FingerSegmentType.Distal, FingerSegmentType.Tip };

            int offset = 0;
            if (type != FingerType.Thumb && Segments.Count > 0)
            {
                string first = Segments[0].Name.Value?.ToLowerInvariant() ?? string.Empty;
                bool namedMetacarpal = first.Contains("metacarpal") || first.Contains("meta");
                if (!namedMetacarpal && Segments.Count < layout.Length)
                    offset = 1;
            }

            for (int i = 0; i < Segments.Count && i + offset < layout.Length; i++)
            {
                var node = type.ComposeFinger(layout[i + offset], chirality);
                if (!rig.Bones.ContainsKey(node))
                    rig.SetBone(node, Segments[i]);
            }
        }
    }

    // REPAIR, from the inspector

    // each hand's current names, then its shape, a side never ends with fewer fingers than it had - xlinka
    [SyncMethod]
    public void RedetectHands()
    {
        bool l = RereadHand(Chirality.Left);
        bool r = RereadHand(Chirality.Right);
        LumoraLogger.Log($"HumanoidRig: hands read again on '{Slot?.SlotName.Value}': left {(l ? "found" : "not found")}, right {(r ? "found" : "not found")}");
    }

    private bool RereadHand(Chirality side)
    {
        var hand = TryGetBone(side.HandNode());
        if (hand == null || hand.IsDestroyed)
            return false;
        var before = HandScore(side);
        var kept = TakeFingers(side);
        ReadHand(hand, side);
        var after = HandScore(side);
        if (after.fingers > 0 && after.rank >= before.rank && after.fingers >= before.fingers)
            return true;
        PutFingersBack(side, kept);
        return false;
    }

    // the bones' names as they are now, falls back to the model's slots when the skinned bones make no body
    [SyncMethod]
    public void RerunClassifier()
    {
        var skeleton = OwnParts.Component<SkeletonBuilder>(Slot);
        if (skeleton == null || !skeleton.IsBuilt.Value)
            return;
        Bones.Clear();
        PopulateFromSkeleton(skeleton, live: true);
        if (IsHumanoid || Slot == null)
            return;
        Bones.Clear();
        PopulateFromHierarchy(Slot);
        if (IsHumanoid)
            return;
        Bones.Clear();
        PopulateFromSkeleton(skeleton, live: true);
    }

    [SyncMethod]
    public void DumpMap()
    {
        if (World == null || Slot == null)
            return;
        var skeleton = OwnParts.Component<SkeletonBuilder>(Slot);
        string name = Slot.SlotName.Value ?? "Rig";
        RigReport.Spawn(World, name, RigReport.Describe(this, skeleton, name), Slot.GlobalPosition + float3.Up * 1.2f);
    }

    public void LogDiagnosticInfo()
    {
        LumoraLogger.Log($"HumanoidRig Diagnostic Info:");
        LumoraLogger.Log($"  Total bones: {Bones.Count}");
        LumoraLogger.Log($"  IsHumanoid: {IsHumanoid}");
        LumoraLogger.Log($"  HasLeftFingerBones: {HasLeftFingerBones}");
        LumoraLogger.Log($"  HasRightFingerBones: {HasRightFingerBones}");

        var missing = new List<BodyNode>();
        GetMissingBipedBones(missing);
        if (missing.Count > 0)
        {
            LumoraLogger.Log($"  Missing bones: {string.Join(", ", missing)}");
        }

        foreach (var entry in Bones)
        {
            LumoraLogger.Log($"  {entry.Key.Value}: {entry.Value?.Target?.SlotName.Value ?? "null"}");
        }
    }
}
