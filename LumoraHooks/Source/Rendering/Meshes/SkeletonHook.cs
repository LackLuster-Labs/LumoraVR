// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using System.Collections.Generic;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(SkeletonBuilder))]
public partial class SkeletonHook : ComponentHook<SkeletonBuilder>
{
    private Skeleton3D _skeleton = null!;
    // godot bone name -> index. same as the datamodel name unless godot refused it, see GodotBoneName, refused ones
    // go through _sourceNameToIndex
    private Dictionary<string, int> _boneNameToIndex = new Dictionary<string, int>();
    private readonly Dictionary<string, int> _sourceNameToIndex = new Dictionary<string, int>();
    // skeleton bone -> datamodel name
    private string[] _boneSourceNames = System.Array.Empty<string>();
    private Dictionary<int, Transform3D> _boneRestPoses = new Dictionary<int, Transform3D>();
    // bone slot -> skeleton bone index. names can collide and get uniquified, the slot is the only stable identity a caller has
    private readonly Dictionary<Lumora.Core.Slot, int> _boneSlotToIndex = new Dictionary<Lumora.Core.Slot, int>();
    private Lumora.Core.Slot _rootBoneSlot = null!;

    // fed inside SyncSlotsToSkeleton so its dirty in the same update as the real bones. dead twins dropped next pass
    private readonly List<EyeViewTwin> _twins = new List<EyeViewTwin>();

    // parent in the skeleton not the parent slot, nearest bone ancestor else the skeleton root. poses go in that frame -xlinka
    private readonly Dictionary<int, Lumora.Core.Slot> _boneParentSlot = new Dictionary<int, Lumora.Core.Slot>();

    // THE POSE EACH BONE WAS LAST GIVEN
    // compare before writing, a bone write dirties the skeleton, re-uploads the skin and moves the instances bounds,
    // and moved bounds re-render every shadowed light in range, nightmare
    // index by skeleton bone, reset on rebuild -xlinka
    private readonly List<int> _movedBones = new List<int>();
    private bool _readAllBones = true;
    private Vector3[] _pushedPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _pushedRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _pushedScale = System.Array.Empty<Vector3>();
    private bool[] _pushedValid = System.Array.Empty<bool>();
    // bones whose pushed pose is not finite, a NaN scale hiding the vertices on them. while any is held each skin here
    // keeps its cull box off those bones, PosesPushed tells the skins after each pass and once more when the last clears - xlinka
    private bool[] _nonFinite = System.Array.Empty<bool>();
    private int _nonFiniteCount;
    private bool _nonFiniteChanged;
    internal int NonFiniteBones => _nonFiniteCount;
    internal event System.Action? PosesPushed;

    // GLIDING TO A POSE
    // index by skeleton bone like the pushed pose -xlinka
    private readonly List<int> _gliding = new List<int>();
    private Vector3[] _glideFromPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _glideFromRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _glideFromScale = System.Array.Empty<Vector3>();
    private Vector3[] _glideToPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _glideToRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _glideToScale = System.Array.Empty<Vector3>();
    private float[] _glideAt = System.Array.Empty<float>();
    private bool[] _glideOn = System.Array.Empty<bool>();
    private float _glideStep = 1f;

    public override void Initialize()
    {
        base.Initialize();

        _skeleton = new Skeleton3D();
        _skeleton.Name = "Skeleton";
        Unadvanced(_skeleton);
        attachedNode.AddChild(_skeleton);
        // anything with a skeleton can be far off later, AvatarPictures draws those from one place
        AvatarPictures.Ensure();

        if (Owner.IsBuilt.Value)
        {
            RebuildSkeleton();
        }
        WatchOwnerMoves();

        LumoraLogger.Debug($"SkeletonHook: Initialized for slot '{Owner.Slot.SlotName.Value}'");
    }

    public override void ApplyChanges()
    {
        if (_skeleton == null || !GodotObject.IsInstanceValid(_skeleton))
            return;

        if (_leftOut.Count > 0 && LeftOutBoneBack())
            Owner.BoneHierarchyChanged = true;

        // rebuild on a hierarchy change or when bones exist but the godot skeleton has none yet, late init
        bool needsRebuild = Owner.BoneHierarchyChanged ||
            (Owner.IsBuilt.Value && Owner.BoneCount > 0 && _builtBones == 0);

        if (needsRebuild && Owner.IsBuilt.Value)
        {
            LumoraLogger.Debug($"SkeletonHook: Triggering rebuild - hierarchyChanged={Owner.BoneHierarchyChanged}, lumoraBones={Owner.BoneCount}, godotBones={_builtBones}");
            RebuildSkeleton();
        }

        // pose is read on the builder's pose frames, in between it only glides to the last one
        if (Owner.PoseDue || _readAllBones)
        {
            Owner.PoseDue = false;
            // cleared before the read so a bone moving mid-read gets pushed next frame
            Owner.PosesDirty = false;
            UpdateBoneTransforms();
        }
        else if (_gliding.Count > 0)
        {
            Glide();
        }
        Owner.PoseGliding = _gliding.Count > 0;
        if (_nonFiniteCount > 0 || _nonFiniteChanged)
        {
            _nonFiniteChanged = false;
            PosesPushed?.Invoke();
        }

        bool enabled = Owner.Enabled;
        if (_shown != enabled)
        {
            _skeleton.Visible = enabled;
            _shown = enabled;
        }
    }

    // the two lookups every bone read needs as arrays, builder bone i -> its skeleton bone for the slot it held at
    // the build, with a slot swapped in since falling back to the lookup by slot, and each skeleton bones parent slot
    private Lumora.Core.Slot?[] _builtSlots = System.Array.Empty<Lumora.Core.Slot?>();
    private int[] _builtIndex = System.Array.Empty<int>();
    private Lumora.Core.Slot?[] _parentSlots = System.Array.Empty<Lumora.Core.Slot?>();

    // each builder bone poses the skeleton bone made for it. a slot listed twice makes two and the lookup by slot
    // only reaches the last, so the first sat on godot's identity pose at the skeleton origin and dragged its verts
    // there - xlinka
    private void IndexBuiltBones(int[] made)
    {
        int count = System.Math.Min(Owner.BoneCount, Owner.BoneSlots.Count);
        _builtSlots = new Lumora.Core.Slot?[count];
        _builtIndex = new int[count];
        for (int i = 0; i < count; i++)
        {
            var slot = Owner.BoneSlots[i];
            _builtSlots[i] = slot;
            if (i < made.Length && made[i] >= 0)
                _builtIndex[i] = made[i];
            else
                _builtIndex[i] = slot != null && _boneSlotToIndex.TryGetValue(slot, out int index) ? index : -1;
        }
        _parentSlots = new Lumora.Core.Slot?[_builtBones];
        foreach (var (bone, parent) in _boneParentSlot)
        {
            if (bone >= 0 && bone < _parentSlots.Length)
                _parentSlots[bone] = parent;
        }
    }

    private int SkeletonIndexOf(int builderBone, Lumora.Core.Slot slot)
    {
        if (builderBone < _builtSlots.Length && ReferenceEquals(_builtSlots[builderBone], slot))
            return _builtIndex[builderBone];
        return _boneSlotToIndex.TryGetValue(slot, out int index) ? index : -1;
    }

    // last values written to the node. only this hook writes its bones, visibility and offset, reading them back each
    // frame is a native call for a known value
    // a new node is visible at identity
    private int _builtBones;
    private bool _shown = true;
    private Transform3D _offset = Transform3D.Identity;

    private void RebuildSkeleton()
    {
        if (_skeleton == null || !BoneDataReady())
            return;
        _unsetSeen = -1;

        LumoraLogger.Debug($"SkeletonHook: Rebuilding skeleton with {Owner.BoneCount} bones");

        // mesh instances are children so replacing this node queues them for deletion. rebuild bones in place
        _skeleton.ClearBones();
        ForgetSkins();
        foreach (var twin in _twins)
            twin.Free();

        _boneNameToIndex.Clear();
        _sourceNameToIndex.Clear();
        _boneSourceNames = new string[Owner.BoneCount];
        _boneRestPoses.Clear();
        _boneParentSlot.Clear();
        _boneSlotToIndex.Clear();
        // twins need the new bone order, their renderer recreates them after SkeletonReady
        _twins.Clear();
        _pushedPosition = new Vector3[Owner.BoneCount];
        _pushedRotation = new Quaternion[Owner.BoneCount];
        _pushedScale = new Vector3[Owner.BoneCount];
        _pushedValid = new bool[Owner.BoneCount];
        _nonFinite = new bool[Owner.BoneCount];
        _nonFiniteChanged |= _nonFiniteCount > 0;
        _nonFiniteCount = 0;
        _glideFromPosition = new Vector3[Owner.BoneCount];
        _glideFromRotation = new Quaternion[Owner.BoneCount];
        _glideFromScale = new Vector3[Owner.BoneCount];
        _glideToPosition = new Vector3[Owner.BoneCount];
        _glideToRotation = new Quaternion[Owner.BoneCount];
        _glideToScale = new Vector3[Owner.BoneCount];
        _glideAt = new float[Owner.BoneCount];
        _glideOn = new bool[Owner.BoneCount];
        _gliding.Clear();
        SizeViewBlend(Owner.BoneCount);
        _readAllBones = true;

        var parentMap = BuildParentMap();

        // godot needs a bones parent at a LOWER index, fucking SetBoneParent silently no-ops otherwise
        // Assimps list isnt hierarchical so add bones in topological order or verts fly off as shards -xlinka
        var slotToBoneIdx = new Dictionary<Lumora.Core.Slot, int>();
        for (int i = 0; i < Owner.BoneCount; i++)
        {
            var s = BuildSlot(i);
            if (s != null) slotToBoneIdx[s] = i;
        }
        var addOrder = new List<int>(Owner.BoneCount);
        var ordered = new HashSet<int>();
        void AddParentFirst(int i)
        {
            if (i < 0 || !ordered.Add(i)) return;
            var s = BuildSlot(i);
            if (s != null && parentMap.TryGetValue(s, out var ps) && slotToBoneIdx.TryGetValue(ps, out int pIdx))
                AddParentFirst(pIdx);
            addOrder.Add(i);
        }
        for (int i = 0; i < Owner.BoneCount; i++)
            AddParentFirst(i);

        Lumora.Core.Slot rootBoneSlot = null!;
        var slotToGodotBone = new Dictionary<Lumora.Core.Slot, int>();
        int slotless = 0;
        string firstSlotless = string.Empty;
        // valid names are held back first so a valid bone keeps its name even if a renamed one would land on it -xlinka
        var keptNames = new HashSet<string>();
        for (int i = 0; i < Owner.BoneCount; i++)
        {
            string name = Owner.BoneNames[i];
            if (BuildSlot(i) != null && GodotBoneName(name) == name)
                keptNames.Add(name);
        }
        int renamed = 0;
        string firstRenamed = string.Empty;
        var made = new int[Owner.BoneCount];
        System.Array.Fill(made, -1);
        _leftOut.Clear();
        foreach (int i in addOrder)
        {
            string boneName = Owner.BoneNames[i];
            var boneSlot = BuildSlot(i);

            if (boneSlot == null)
            {
                if (i < Owner.BoneSlots.Count && Owner.BoneSlots.GetReference(i).Value.IsNull)
                {
                    if (slotless++ == 0)
                        firstSlotless = boneName;
                }
                else
                {
                    _leftOut.Add(i);
                }
                continue;
            }

            // Godot AddBone rejects duplicate names with -1. Make names unique so valid colliding rig names retain their bones and parent links. - xlinka
            string godotName = GodotBoneName(boneName);
            bool kept = godotName == boneName;
            string uniqueName = godotName;
            if (_boneNameToIndex.ContainsKey(uniqueName) || (!kept && keptNames.Contains(uniqueName)))
            {
                int suffix = 1;
                do { uniqueName = $"{godotName}.{suffix++}"; }
                while (_boneNameToIndex.ContainsKey(uniqueName) || (!kept && keptNames.Contains(uniqueName)));
                if (kept || _sourceNameToIndex.ContainsKey(boneName))
                    LumoraLogger.Debug($"SkeletonHook: duplicate bone name '{boneName}' -> '{uniqueName}' (two bones share a slot name)");
            }
            if (!kept && renamed++ == 0)
                firstRenamed = $"'{boneName}' as '{uniqueName}'";

            int boneIndex = _skeleton.AddBone(uniqueName);
            if (boneIndex < 0)
            {
                LumoraLogger.Warn($"SkeletonHook: skeleton refused bone '{uniqueName}', skipping");
                continue;
            }
            _boneNameToIndex[uniqueName] = boneIndex;
            made[i] = boneIndex;
            // also key by the ORIGINAL name so a bind list naming the pre-uniquified bone resolves to the first bone
            // that claimed it
            // a name godot refused goes in its own map, it can never be a skeleton name so it never shadows one
            if (kept)
                _boneNameToIndex.TryAdd(boneName, boneIndex);
            else if (!string.IsNullOrEmpty(boneName))
                _sourceNameToIndex.TryAdd(boneName, boneIndex);
            if (boneIndex < _boneSourceNames.Length)
                _boneSourceNames[boneIndex] = boneName;
            slotToGodotBone[boneSlot] = boneIndex;
            _boneSlotToIndex[boneSlot] = boneIndex;

            // parent by SLOT not by name, two bones can share a name and a lookup by name picks whichever won the bloody race
            bool parentedToBone = false;
            if (parentMap.TryGetValue(boneSlot, out var parentSlot))
            {
                if (slotToGodotBone.TryGetValue(parentSlot, out int parentIndex))
                {
                    _skeleton.SetBoneParent(boneIndex, parentIndex);
                    _boneParentSlot[boneIndex] = parentSlot;
                    parentedToBone = true;
                }
                else
                {
                    LumoraLogger.Warn($"SkeletonHook: bone '{uniqueName}' parent '{parentSlot.SlotName.Value}' not added yet - topological order failed.");
                }
            }
            // first root bone with no parent bone, keep its slot to re-add the transform of non-bone nodes between
            // the model root and it, see orientation offset below
            if (!parentedToBone)
                rootBoneSlot ??= boneSlot;

            Transform3D restPose;
            if (i < Owner.RestPoseTransforms.Count)
            {
                restPose = ConvertToGodotTransform(Owner.RestPoseTransforms[i]);
            }
            else
            {
                restPose = ConvertSlotLocalTransform(boneSlot);
            }

            _skeleton.SetBoneRest(boneIndex, restPose);
            _boneRestPoses[boneIndex] = restPose;
        }
        // one line for the lot, a warning per bone per rebuild is hundreds of lines for one rig
        if (slotless > 0)
            LumoraLogger.Debug($"SkeletonHook: '{Owner.Slot?.SlotName.Value}' built without {slotless} of {Owner.BoneCount} bones that have no slot (first '{firstSlotless}')");
        if (renamed > 0)
            LumoraLogger.Debug($"SkeletonHook: '{Owner.Slot?.SlotName.Value}' gave {renamed} of {Owner.BoneCount} bones a skeleton name Godot accepts (first {firstRenamed}); the datamodel keeps its own");
        if (_leftOut.Count > 0 && !_toldLeftOut)
        {
            _toldLeftOut = true;
            LumoraLogger.Warn($"SkeletonHook: '{Owner.Slot?.SlotName.Value}' built without {_leftOut.Count} of {Owner.BoneCount} bones it can't place here, they come in when they turn up ({DescribeBones()})");
        }
        // slot local rests miss non-bone ancestors like FBX up axis nodes, so Skeleton3D gets offset by the root bones
        // parent relative to the model root and rests and binds stay as they are - xlinka
        _rootBoneSlot = rootBoneSlot;
        _builtBones = _skeleton.GetBoneCount();
        IndexBuiltBones(made);
        _spaceKnown = false;
        RefreshOrientationOffset();
        LumoraLogger.Debug($"SkeletonHook: rebuilt with {_skeleton.GetBoneCount()} bones, orientation offset origin={_skeleton.Transform.Origin} det={_skeleton.Transform.Basis.Determinant():F2}");

        Owner.BoneHierarchyChanged = false;
        Owner.NotifySkeletonReady();
    }

    // a bone whose slot never arrived, was removed or hangs off a missing parent counts as empty. once that count holds
    // still the rig builds without it and takes it in when it turns up. waiting for every bone left a body undrawn for
    // everyone but its wearer, who kept the skeleton built before the loss -xlinka
    private static readonly bool LeavesOutLostBones = System.Environment.GetEnvironmentVariable("LUMORA_LOST_BONES") != "0";

    private readonly List<int> _leftOut = new List<int>();
    private bool _toldLeftOut;

    private bool BoneDataReady()
    {
        // names, references and targets arrive separately so keep the rig till every assigned bone resolves
        if (Owner.BoneSlots.Count < Owner.BoneCount && !LeavesOutLostBones)
            return false;
        int unset = 0;
        for (int i = 0; i < Owner.BoneCount; i++)
        {
            if (i < Owner.BoneSlots.Count && Owner.BoneSlots.GetReference(i).Value.IsNull)
                unset++;
            else if (BuildSlot(i) == null)
            {
                if (!LeavesOutLostBones)
                    return false;
                unset++;
            }
        }
        return unset == 0 || !StillArriving(unset);
    }

    // null for an empty entry, a missing or removed slot, or one under a parent that never arrived
    private Lumora.Core.Slot? BuildSlot(int index)
    {
        if (index >= Owner.BoneSlots.Count)
            return null;
        var bone = Owner.BoneSlots[index];
        return bone == null || bone.IsParentUnknown || bone.HasPendingParent ? null : bone;
    }

    private bool LeftOutBoneBack()
    {
        foreach (int index in _leftOut)
        {
            if (BuildSlot(index) != null)
                return true;
        }
        return false;
    }

    // the rig's bone counts on this machine, for the unbound renderer warning
    internal string DescribeBones()
    {
        int count = Owner.BoneCount, entries = Owner.BoneSlots.Count, empty = 0, absent = 0, removed = 0, adrift = 0;
        string? first = null;
        for (int i = 0; i < count; i++)
        {
            if (i >= entries)
            {
                absent++;
                first ??= Owner.BoneNames[i];
                continue;
            }
            var reference = Owner.BoneSlots.GetReference(i);
            if (reference.Value.IsNull)
            {
                empty++;
                continue;
            }
            if (reference.Target is not { } bone)
            {
                if (reference.RawTarget is { IsDestroyed: true })
                    removed++;
                else
                    absent++;
                first ??= Owner.BoneNames[i];
            }
            else if (bone.IsParentUnknown || bone.HasPendingParent)
            {
                adrift++;
                first ??= Owner.BoneNames[i];
            }
        }
        return $"{(Owner.IsBuilt.Value ? "built" : "not built")}, {count} bones listed, {entries} slot entries, {empty} empty, "
            + $"{absent} on slots not here, {removed} on removed slots, {adrift} off parents not here, first '{first ?? "none"}'";
    }

    // bone list arrives before its refs fill, so wait on empty entries while the list keeps filling
    // a list that stopped filling builds as is, a rig with truly empty bones still gets its skeleton -xlinka
    private const double UnsetBoneWaitSeconds = 2.0;
    private int _unsetSeen = -1;
    private long _unsetSince;

    private bool StillArriving(int unset)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (unset != _unsetSeen)
        {
            _unsetSeen = unset;
            _unsetSince = now;
            return true;
        }
        return System.Diagnostics.Stopwatch.GetElapsedTime(_unsetSince, now).TotalSeconds < UnsetBoneWaitSeconds;
    }

    // prefix nodes are live, forward normalization yaws the Armature after the build and the studio can wrap the hips
    // a baked offset goes stale so re-derive every ApplyChanges. parent re-read from the root bone for reparenting -xlinka
    private void RefreshOrientationOffset()
    {
        if (_skeleton == null || !GodotObject.IsInstanceValid(_skeleton))
            return;

        var offset = Transform3D.Identity;
        var space = SkeletonSpaceSlot;
        // the offset depends only on where these two slots are, so if neither moved reuse the last offset and a still
        // body skips the math
        if (SameSpace(space, Owner.Slot))
            return;
        if (space != null && Owner.Slot != null && space != Owner.Slot)
        {
            // a zero-scaled slot has no inverse and throwing in Initialize kills the hook for good, so keep the last
            // offset till it has one
            var own = SlotGlobalTransform3D(Owner.Slot);
            if (Mathf.Abs(own.Basis.Determinant()) < 1e-12f)
                return;
            offset = own.AffineInverse() * SlotGlobalTransform3D(space);
            if (SlotHook.AnyOverridden && DrawnBones.TryRelative(Owner.Slot, space, Overridden, out var at, out var turn, out var size))
                offset = new Transform3D(new Basis(turn) * Basis.FromScale(size), at);
        }

        if (!_offset.IsEqualApprox(offset))
        {
            _skeleton.Transform = offset;
            _offset = offset;
            SkeletonMoved();
        }
    }

    private static readonly System.Func<Lumora.Core.Slot, DrawnBones.Local?> Overridden = SlotHook.OverriddenLocal;

    // a view override came, changed or went on a slot these bones hang from, no slot moved so nothing else says so
    internal void OverrideMoved()
    {
        _spaceKnown = false;
        _readAllBones = true;
        if (Owner is { IsDestroyed: false })
            Owner.PosesDirty = true;
    }

    private Lumora.Core.Slot? _spaceRead, _ownRead;
    private float3 _spacePosition, _spaceScale, _ownPosition, _ownScale;
    private floatQ _spaceRotation, _ownRotation;
    private bool _spaceKnown;

    // true when nothing the offset reads moved, bit for bit, otherwise notes where things stand now
    private bool SameSpace(Lumora.Core.Slot? space, Lumora.Core.Slot? own)
    {
        bool read = space != null && own != null && space != own;
        float3 sp = read ? space!.GlobalPosition : default, ss = read ? space!.GlobalScale : default;
        float3 op = read ? own!.GlobalPosition : default, os = read ? own!.GlobalScale : default;
        floatQ sr = read ? space!.GlobalRotation : default, orot = read ? own!.GlobalRotation : default;
        if (_spaceKnown && ReferenceEquals(space, _spaceRead) && ReferenceEquals(own, _ownRead)
            && Same(sp, _spacePosition) && Same(ss, _spaceScale) && Same(sr, _spaceRotation)
            && Same(op, _ownPosition) && Same(os, _ownScale) && Same(orot, _ownRotation))
            return true;
        _spaceKnown = true;
        _spaceRead = space;
        _ownRead = own;
        _spacePosition = sp; _spaceScale = ss; _spaceRotation = sr;
        _ownPosition = op; _ownScale = os; _ownRotation = orot;
        return false;
    }

    private static bool Same(in float3 a, in float3 b)
        => System.BitConverter.SingleToInt32Bits(a.x) == System.BitConverter.SingleToInt32Bits(b.x)
           && System.BitConverter.SingleToInt32Bits(a.y) == System.BitConverter.SingleToInt32Bits(b.y)
           && System.BitConverter.SingleToInt32Bits(a.z) == System.BitConverter.SingleToInt32Bits(b.z);

    private static bool Same(in floatQ a, in floatQ b)
        => System.BitConverter.SingleToInt32Bits(a.x) == System.BitConverter.SingleToInt32Bits(b.x)
           && System.BitConverter.SingleToInt32Bits(a.y) == System.BitConverter.SingleToInt32Bits(b.y)
           && System.BitConverter.SingleToInt32Bits(a.z) == System.BitConverter.SingleToInt32Bits(b.z)
           && System.BitConverter.SingleToInt32Bits(a.w) == System.BitConverter.SingleToInt32Bits(b.w);

    // frame the Skeleton3D node sits in. root-bone poses are relative to it and the offset above puts the node there,
    // both have to read it from the same place or the rig lands twice as far off -xlinka
    private Lumora.Core.Slot? SkeletonSpaceSlot
    {
        get
        {
            var source = _rootBoneSlot != null && !_rootBoneSlot.IsDestroyed ? _rootBoneSlot.Parent : null;
            if (source != null && !source.IsDestroyed && Owner.Slot != null && source != Owner.Slot)
                return source;
            return Owner.Slot;
        }
    }

    private void UpdateBoneTransforms()
    {
        if (_skeleton == null || Owner.BoneCount == 0)
            return;

        RefreshOrientationOffset();
        SyncSlotsToSkeleton();
    }

    private void SyncSlotsToSkeleton()
    {
        var space = SkeletonSpaceSlot;

        int twins = _twins.Count;
        if (twins > 0)
        {
            _twins.RemoveAll(t => t == null || !t.Alive);
            twins = _twins.Count;
        }
        bool moved = false;
        int blend = _readAllBones ? 1 : Owner.PoseBlendFrames;
        float step = blend > 1 ? 1f / blend : 1f;

        _movedBones.Clear();
        bool some = Owner.TakeMovedBones(_movedBones) && !_readAllBones;
        _readAllBones = false;
        int bones = System.Math.Min(Owner.BoneCount, Owner.BoneSlots.Count);
        int reads = some ? _movedBones.Count : bones;
        bool overridden = SlotHook.AnyOverridden;

        for (int k = 0; k < reads; k++)
        {
            int i = some ? _movedBones[k] : k;
            if (i >= bones)
                continue;
            var boneSlot = Owner.BoneSlots[i];
            if (boneSlot == null)
                continue;

            int boneIndex = SkeletonIndexOf(i, boneSlot);
            if (boneIndex < 0)
                continue;

            // pose is relative to the SKELETON parent which differs from the slot parent when a non-bone slot sits
            // between bones or the set has no common chain. derive from globals, exact in every arrangement -xlinka
            var parentSlot = boneIndex < _parentSlots.Length ? _parentSlots[boneIndex] : null;
            Vector3 position, scale;
            Quaternion rotation;
            if (overridden && (parentSlot is { IsDestroyed: false } ? parentSlot : space) is { IsDestroyed: false } frame
                && DrawnBones.TryRelative(frame, boneSlot, Overridden, out position, out rotation, out scale))
            {
            }
            else if (parentSlot != null && !parentSlot.IsDestroyed && !ReferenceEquals(parentSlot, boneSlot.Parent))
                RelativePose(parentSlot, boneSlot, out position, out rotation, out scale);
            else if ((parentSlot == null || parentSlot.IsDestroyed) && space != null && !space.IsDestroyed && !ReferenceEquals(space, boneSlot.Parent))
                RelativePose(space, boneSlot, out position, out rotation, out scale);
            else
                LocalPose(boneSlot, out position, out rotation, out scale);

            if (step < 1f && boneIndex < _pushedValid.Length && _pushedValid[boneIndex])
            {
                if (_pushedPosition[boneIndex] == position && _pushedRotation[boneIndex] == rotation && _pushedScale[boneIndex] == scale)
                {
                    StopGlide(boneIndex);
                    continue;
                }
                _glideFromPosition[boneIndex] = _pushedPosition[boneIndex];
                _glideFromRotation[boneIndex] = _pushedRotation[boneIndex];
                _glideFromScale[boneIndex] = _pushedScale[boneIndex];
                _glideToPosition[boneIndex] = position;
                _glideToRotation[boneIndex] = rotation;
                _glideToScale[boneIndex] = scale;
                _glideAt[boneIndex] = 0f;
                if (!_glideOn[boneIndex])
                {
                    _glideOn[boneIndex] = true;
                    _gliding.Add(boneIndex);
                }
                continue;
            }

            StopGlide(boneIndex);
            moved |= Push(boneIndex, in position, in rotation, in scale, twins);
        }

        // an instant pose also ends any glide still running from an earlier one
        if (_gliding.Count > 0)
        {
            _glideStep = step;
            moved |= GlideBones(twins);
        }

        if (moved)
        {
            for (int t = 0; t < twins; t++)
                _twins[t].FinishPoses();
        }
    }

    // steps every gliding bone on frames with no new pose
    private void Glide()
    {
        int twins = _twins.Count;
        if (twins > 0)
        {
            _twins.RemoveAll(t => t == null || !t.Alive);
            twins = _twins.Count;
        }
        if (GlideBones(twins))
        {
            for (int t = 0; t < twins; t++)
                _twins[t].FinishPoses();
        }
    }

    private bool GlideBones(int twins)
    {
        bool moved = false;
        for (int k = _gliding.Count - 1; k >= 0; k--)
        {
            int bone = _gliding[k];
            float at = System.MathF.Min(1f, _glideAt[bone] + _glideStep);
            _glideAt[bone] = at;
            Vector3 position, scale;
            Quaternion rotation;
            if (at >= 1f)
            {
                position = _glideToPosition[bone];
                rotation = _glideToRotation[bone];
                scale = _glideToScale[bone];
                _glideOn[bone] = false;
                _gliding[k] = _gliding[^1];
                _gliding.RemoveAt(_gliding.Count - 1);
            }
            else
            {
                position = _glideFromPosition[bone].Lerp(_glideToPosition[bone], at);
                rotation = _glideFromRotation[bone].Slerp(_glideToRotation[bone], at);
                scale = _glideFromScale[bone].Lerp(_glideToScale[bone], at);
            }
            moved |= Push(bone, in position, in rotation, in scale, twins);
        }
        return moved;
    }

    private void StopGlide(int bone)
    {
        if (bone >= _glideOn.Length || !_glideOn[bone])
            return;
        _glideOn[bone] = false;
        _gliding.Remove(bone);
    }

    private static bool Finite(in Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    // only push the parts that changed, each ones a native call and a rotating bone keeps its length and scale
    // forty moving avatars cost three calls a bone a frame otherwise -xlinka
    private bool Push(int boneIndex, in Vector3 position, in Quaternion rotation, in Vector3 scale, int twins)
    {
        bool writePosition = true, writeRotation = true, writeScale = true;
        if (boneIndex < _pushedValid.Length)
        {
            if (_pushedValid[boneIndex])
            {
                writePosition = _pushedPosition[boneIndex] != position;
                writeRotation = _pushedRotation[boneIndex] != rotation;
                writeScale = _pushedScale[boneIndex] != scale;
                if (!writePosition && !writeRotation && !writeScale)
                    return false;
            }
            NoteViewMove(boneIndex, in position, in rotation, in scale);
            _pushedPosition[boneIndex] = position;
            _pushedRotation[boneIndex] = rotation;
            _pushedScale[boneIndex] = scale;
            _pushedValid[boneIndex] = true;
            bool bad = !Finite(position) || !Finite(scale)
                || !(float.IsFinite(rotation.X) && float.IsFinite(rotation.Y) && float.IsFinite(rotation.Z) && float.IsFinite(rotation.W));
            if (_nonFinite[boneIndex] != bad)
            {
                _nonFinite[boneIndex] = bad;
                _nonFiniteCount += bad ? 1 : -1;
                _nonFiniteChanged = true;
            }
        }

        // zero scale is legal, a menu switch hiding a bone. SetBonePose turns the basis into a quaternion and a zero
        // basis has none, cheers, so push position, rotation and scale separately -xlinka
        if (writePosition)
            _skeleton.SetBonePosePosition(boneIndex, position);
        if (writeRotation)
            _skeleton.SetBonePoseRotation(boneIndex, rotation);
        if (writeScale)
            _skeleton.SetBonePoseScale(boneIndex, scale);
        for (int t = 0; t < twins; t++)
            _twins[t].FollowPose(boneIndex, in position, in rotation, in scale, writePosition, writeRotation, writeScale);
        return true;
    }

    // same bones, parents and rests, parented under the real one at identity so it shares offset and visibility. null
    // till the real skeleton has bones
    public Skeleton3D? CreateTwinSkeleton()
    {
        if (_skeleton == null || !GodotObject.IsInstanceValid(_skeleton))
            return null;
        int count = _skeleton.GetBoneCount();
        if (count == 0)
            return null;

        var twin = new Skeleton3D { Name = "EyeViewSkeleton" };
        Unadvanced(twin);
        for (int i = 0; i < count; i++)
        {
            int added = twin.AddBone(_skeleton.GetBoneName(i));
            if (added != i)
            {
                LumoraLogger.Warn($"SkeletonHook: twin bone order diverged at {i} ('{_skeleton.GetBoneName(i)}'), twin abandoned");
                twin.QueueFree();
                return null;
            }
        }
        for (int i = 0; i < count; i++)
        {
            int parent = _skeleton.GetBoneParent(i);
            if (parent >= 0)
                twin.SetBoneParent(i, parent);
            twin.SetBoneRest(i, _skeleton.GetBoneRest(i));
            twin.SetBonePosePosition(i, _skeleton.GetBonePosePosition(i));
            twin.SetBonePoseRotation(i, _skeleton.GetBonePoseRotation(i));
            twin.SetBonePoseScale(i, _skeleton.GetBonePoseScale(i));
        }
        _skeleton.AddChild(twin);
        twin.Transform = Transform3D.Identity;
        return twin;
    }

    // Share Skin objects for bit-identical bone/pose tables to avoid uploading each bind table repeatedly. Reset them when skeleton bones change. - xlinka
    private sealed class SharedSkin
    {
        public int[] Bones = null!;
        public Transform3D[] Poses = null!;
        public Skin Skin = null!;
        public int Users;
    }

    private readonly Dictionary<ulong, List<SharedSkin>> _skinsByTable = new();
    private readonly Dictionary<Skin, (ulong Key, SharedSkin Entry)> _skinEntries = new(ReferenceEqualityComparer.Instance);

    internal Skin ShareSkin(int[] bones, Transform3D[] poses)
    {
        ulong key = TableKey(bones, poses);
        if (!_skinsByTable.TryGetValue(key, out var list))
            _skinsByTable[key] = list = new List<SharedSkin>(1);
        foreach (var entry in list)
        {
            if (SameTable(entry, bones, poses))
            {
                entry.Users++;
                return entry.Skin;
            }
        }
        var skin = new Skin();
        skin.SetBindCount(bones.Length);
        for (int i = 0; i < bones.Length; i++)
        {
            skin.SetBindBone(i, bones[i]);
            skin.SetBindPose(i, poses[i]);
        }
        var made = new SharedSkin { Bones = bones, Poses = poses, Skin = skin, Users = 1 };
        list.Add(made);
        _skinEntries[skin] = (key, made);
        return skin;
    }

    // a Skin from before the last rebuild isn't in the table any more, letting it go is a no-op
    internal void ReleaseSkin(Skin? skin)
    {
        if (skin == null || !_skinEntries.TryGetValue(skin, out var held) || --held.Entry.Users > 0)
            return;
        _skinEntries.Remove(skin);
        if (_skinsByTable.TryGetValue(held.Key, out var list))
        {
            list.Remove(held.Entry);
            if (list.Count == 0)
                _skinsByTable.Remove(held.Key);
        }
    }

    private void ForgetSkins()
    {
        _skinsByTable.Clear();
        _skinEntries.Clear();
    }

    private static ulong TableKey(int[] bones, Transform3D[] poses)
    {
        ulong h = 1469598103934665603UL;
        for (int i = 0; i < bones.Length; i++)
        {
            h = (h ^ (uint)bones[i]) * 1099511628211UL;
            h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(poses[i].Origin.X)) * 1099511628211UL;
            h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(poses[i].Origin.Y)) * 1099511628211UL;
            h = (h ^ (uint)System.BitConverter.SingleToInt32Bits(poses[i].Origin.Z)) * 1099511628211UL;
        }
        return h ^ (uint)bones.Length;
    }

    private static bool SameTable(SharedSkin entry, int[] bones, Transform3D[] poses)
    {
        if (entry.Bones.Length != bones.Length)
            return false;
        for (int i = 0; i < bones.Length; i++)
        {
            if (entry.Bones[i] != bones[i] || !SameBits(entry.Poses[i], poses[i]))
                return false;
        }
        return true;
    }

    private static bool SameBits(in Transform3D a, in Transform3D b)
        => SameBits(a.Basis.Column0, b.Basis.Column0) && SameBits(a.Basis.Column1, b.Basis.Column1)
           && SameBits(a.Basis.Column2, b.Basis.Column2) && SameBits(a.Origin, b.Origin);

    private static bool SameBits(in Vector3 a, in Vector3 b)
        => System.BitConverter.SingleToInt32Bits(a.X) == System.BitConverter.SingleToInt32Bits(b.X)
           && System.BitConverter.SingleToInt32Bits(a.Y) == System.BitConverter.SingleToInt32Bits(b.Y)
           && System.BitConverter.SingleToInt32Bits(a.Z) == System.BitConverter.SingleToInt32Bits(b.Z);

    // Manual mode avoids deferred updates from Godot's physical-bone helper. Setting a pose still updates the skin that frame. - xlinka
    private static void Unadvanced(Skeleton3D skeleton)
        => skeleton.ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Manual;

    public void RegisterTwin(EyeViewTwin twin)
    {
        if (twin != null && !_twins.Contains(twin))
        {
            _twins.Add(twin);
            // the twin draws the same bones, it glides them too
            if (ViewBlend.On && !_viewWanted)
            {
                _viewWanted = true;
                ViewBlend.WantModifiers(this);
            }
        }
    }

    public void UnregisterTwin(EyeViewTwin twin)
    {
        _twins.Remove(twin);
    }

    // -1 when the slot isn't a bone of this skeleton. one bone, CollectBoneIndices has every bone a slot made
    public int GetBoneIndex(Lumora.Core.Slot boneSlot)
    {
        if (boneSlot != null && _boneSlotToIndex.TryGetValue(boneSlot, out int index))
            return index;
        return -1;
    }

    // every skeleton bone made for this slot, more than one when the builder lists the slot twice - xlinka
    public void CollectBoneIndices(Lumora.Core.Slot boneSlot, System.Collections.Generic.List<int> into)
    {
        if (boneSlot == null)
            return;
        for (int i = 0; i < _builtSlots.Length; i++)
        {
            int index = _builtIndex[i];
            if (index >= 0 && ReferenceEquals(_builtSlots[i], boneSlot) && !into.Contains(index))
                into.Add(index);
        }
    }

    // every bone at this slot or anywhere under it, each copy of a slot listed twice too. a mesh rigged to its own
    // armature copy that follows the bodys bones has none of the bodys bones, only ones below it -xlinka
    public void CollectBonesUnder(Lumora.Core.Slot slot, System.Collections.Generic.List<int> into)
    {
        if (slot == null || slot.IsDestroyed)
            return;
        for (int i = 0; i < _builtSlots.Length; i++)
        {
            var bone = _builtSlots[i];
            int index = _builtIndex[i];
            if (index >= 0 && bone != null && !bone.IsDestroyed && (ReferenceEquals(bone, slot) || bone.IsDescendantOf(slot)) && !into.Contains(index))
                into.Add(index);
        }
    }

    private Dictionary<Lumora.Core.Slot, Lumora.Core.Slot> BuildParentMap()
    {
        var parentMap = new Dictionary<Lumora.Core.Slot, Lumora.Core.Slot>();
        for (int i = 0; i < Owner.BoneCount; i++)
        {
            if (BuildSlot(i) is { } bone && Owner.GetRestParent(i) is { IsParentUnknown: false, HasPendingParent: false } parent)
                parentMap[bone] = parent;
        }
        return parentMap;
    }

    private Transform3D ConvertToGodotTransform(float4x4 matrix)
    {
        // float4x4 is column-major, c0..c3, each a float4 (x, y, z, w)

        Vector3 origin = new Vector3(matrix.c3.x, matrix.c3.y, matrix.c3.z);

        Basis basis = new Basis(
            new Vector3(matrix.c0.x, matrix.c0.y, matrix.c0.z),
            new Vector3(matrix.c1.x, matrix.c1.y, matrix.c1.z),
            new Vector3(matrix.c2.x, matrix.c2.y, matrix.c2.z)
        );

        return new Transform3D(basis, origin);
    }

    private Transform3D ConvertSlotLocalTransform(Lumora.Core.Slot slot)
    {
        if (slot == null)
            return Transform3D.Identity;

        var position = slot.LocalPosition.Value;
        var rotation = slot.LocalRotation.Value;
        var scale = slot.LocalScale.Value;

        Vector3 godotPosition = new Vector3(position.x, position.y, position.z);
        Quaternion godotRotation = new Quaternion(rotation.x, rotation.y, rotation.z, rotation.w);
        Vector3 godotScale = new Vector3(scale.x, scale.y, scale.z);

        Transform3D transform = Transform3D.Identity;
        transform.Basis = new Basis(godotRotation) * Basis.FromScale(godotScale);
        transform.Origin = godotPosition;

        return transform;
    }

    private static void LocalPose(Lumora.Core.Slot bone, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        var p = bone.LocalPosition.Value;
        var s = bone.LocalScale.Value;
        position = new Vector3(p.x, p.y, p.z);
        rotation = DrawnBones.ToGodot(bone.LocalRotation.Value);
        scale = new Vector3(s.x, s.y, s.z);
    }

    private static void RelativePose(Lumora.Core.Slot frame, Lumora.Core.Slot bone, out Vector3 position, out Quaternion rotation, out Vector3 scale)
        => DrawnBones.Split(frame.WorldToLocal * bone.LocalToWorld, frame.GlobalRotation.Inverse * bone.GlobalRotation,
            out position, out rotation, out scale);

    private static Transform3D SlotGlobalTransform3D(Lumora.Core.Slot slot)
    {
        var p = slot.GlobalPosition;
        var r = slot.GlobalRotation;
        var s = slot.GlobalScale;
        var basis = new Basis(new Quaternion(r.x, r.y, r.z, r.w)) * Basis.FromScale(new Vector3(s.x, s.y, s.z));
        return new Transform3D(basis, new Vector3(p.x, p.y, p.z));
    }

    public Skeleton3D GetSkeleton()
    {
        return _skeleton;
    }

    // the skeleton and every live eye view twin drawing from it, same bones at the same indices
    internal void CollectDrawnSkeletons(List<Skeleton3D> into)
    {
        if (_skeleton != null && GodotObject.IsInstanceValid(_skeleton))
            into.Add(_skeleton);
        foreach (var twin in _twins)
        {
            if (twin != null && twin.Alive && twin.Skeleton is { } skeleton && GodotObject.IsInstanceValid(skeleton))
                into.Add(skeleton);
        }
    }

    public int GetBoneIndex(string boneName)
    {
        if (string.IsNullOrEmpty(boneName))
            return -1;
        if (_boneNameToIndex.TryGetValue(boneName, out int index))
            return index;
        if (_sourceNameToIndex.TryGetValue(boneName, out index))
            return index;
        return -1;
    }

    // null for an index the skeleton doesn't have
    public string? GetBoneSourceName(int index)
        => index >= 0 && index < _boneSourceNames.Length ? _boneSourceNames[index] : null;

    // of course godot refuses empty bone names and names with : or / in them, so only the engine name gets cleaned
    // and GetBoneIndex takes both forms - xlinka
    public static string GodotBoneName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return "Bone";
        if (name.IndexOf(':') < 0 && name.IndexOf('/') < 0)
            return name;
        return name.Replace(':', '_').Replace('/', '_');
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld && _skeleton != null && GodotObject.IsInstanceValid(_skeleton))
        {
            // let go of the meshes first, a renderer moved to another skeleton might not have rebound and freed here
            // it never draws again -xlinka
            foreach (var child in _skeleton.GetChildren())
            {
                if (child is MeshInstance3D mesh)
                    _skeleton.RemoveChild(mesh);
            }
            _skeleton.QueueFree();
        }

        ViewBlend.Forget(this);
        UnwatchOwnerMoves();
        DropViewModifiers();
        _rootBoneSlot = null!;
        _skeleton = null!;
        _boneNameToIndex.Clear();
        _sourceNameToIndex.Clear();
        _boneSourceNames = System.Array.Empty<string>();
        _boneRestPoses.Clear();
        _boneSlotToIndex.Clear();
        _twins.Clear();
        ForgetSkins();

        base.Destroy(destroyingWorld);
    }
}

