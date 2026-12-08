// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// after everything that poses bones, IK 1000, hair and tails 2000, the hook clears the request when it reads
// updating first draws a body moving every frame on every other frame, ffs -xlinka
[DefaultUpdateOrder(5000)]
[ComponentCategory("Animation")]
public class SkeletonBuilder : ImplementableComponent
{
    // SYNC FIELDS

    // all bones must be descendants of this slot
    public readonly SyncRef<Slot> RootBone = null!;

    // order must match what mesh bone weights expect
    // readonly fields cos only those are found by member discovery, so init before OnAwake, replicate, save -xlinka
    public readonly SyncFieldList<string> BoneNames = new();

    public readonly SyncRefList<Slot> BoneSlots = new();

    // local space relative to parent bone, used to build inverse bind pose matrices
    public readonly SyncFieldList<float4x4> RestPoseTransforms = new();

    public readonly Sync<bool> IsBuilt = new();

    // linking moves slots, but the rest transforms still belong to the original bone hierarchy - xlinka
    public readonly SyncFieldList<int> RestPoseParents = new();

    // CHANGE TRACKING

    public bool BoneHierarchyChanged { get; set; }

    // hook clears this before reading so a move landing mid-push goes out on the next frame -xlinka
    public bool PosesDirty
    {
        get => _posesDirty;
        set => _posesDirty = value;
    }

    private volatile bool _posesDirty = true;
    private bool _watchStale = true;
    private readonly List<(Slot Slot, Action<IChangeable> Moved)> _watched = new();
    private readonly HashSet<Slot> _bones = new();

    // the bone above each bone when the skeleton was last built, what the hook parents it to. null = posed against
    // this slot
    private Slot?[] _builtParents = Array.Empty<Slot?>();

    private readonly object _movedLock = new();
    private readonly HashSet<int> _movedBones = new();
    private bool _allBonesMoved = true;

    // bone indices in BoneSlots order moved since the last call, false when every bone needs reading on a rebuild or
    // re-watch
    // clears the set after handing it over
    public bool TakeMovedBones(List<int> into)
    {
        lock (_movedLock)
        {
            if (_allBonesMoved)
            {
                _allBonesMoved = false;
                _movedBones.Clear();
                return false;
            }
            foreach (int bone in _movedBones)
                into.Add(bone);
            _movedBones.Clear();
            return true;
        }
    }

    private void AllBonesMoved()
    {
        lock (_movedLock)
            _allBonesMoved = true;
        _posesDirty = true;
    }

    private void BonesMoved(List<int> reach)
    {
        lock (_movedLock)
        {
            foreach (int bone in reach)
                _movedBones.Add(bone);
        }
        _posesDirty = true;
    }
    private readonly List<Slot> _structureSources = new();
    private volatile bool _useStale = true;

    // ref assigned isnt skeleton ready, the builders hook might not have run yet
    // a renderer binding too early never builds and polling costs a full mesh rebuild every frame -xlinka
    public event System.Action? SkeletonReady;

    public void NotifySkeletonReady() => SkeletonReady?.Invoke();

    // LIFECYCLE

    public override void OnAwake()
    {
        base.OnAwake();


        RootBone.OnChanged += (field) => BonesChanged();
        BoneNames.OnChanged += (list) => BonesChanged();
        BoneSlots.OnChanged += (list) => BonesChanged();
        RestPoseTransforms.OnChanged += (list) => BonesChanged();
        RestPoseParents.OnChanged += (list) => BonesChanged();
        IsBuilt.OnChanged += (field) => { KeepRestParents(); BonesChanged(); };

        LumoraLogger.Debug($"SkeletonBuilder: Awake on slot '{Slot.SlotName.Value}'");
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        control.OnLoaded(KeepRestParents);
    }

    private void KeepRestParents()
    {
        if (IsDestroyed || !IsBuilt.Value || BoneCount == 0 || RestPoseParents.Count == BoneCount
            || BoneSlots.Count != BoneCount)
            return;
        var indices = new Dictionary<Slot, int>();
        for (int i = 0; i < BoneCount; i++)
        {
            var bone = BoneSlots[i];
            if (bone == null || bone.IsDestroyed || bone.IsParentUnknown || bone.HasPendingParent)
                return;
            indices.TryAdd(bone, i);
        }
        RestPoseParents.Clear();
        for (int i = 0; i < BoneCount; i++)
        {
            int parent = -1;
            for (var slot = BoneSlots[i]!.Parent; slot != null; slot = slot.Parent)
            {
                if (indices.TryGetValue(slot, out parent))
                    break;
                parent = -1;
            }
            RestPoseParents.Add(parent);
        }
    }

    public override void OnStart()
    {
        base.OnStart();
        LumoraLogger.Debug($"SkeletonBuilder: Started on slot '{Slot.SlotName.Value}'");
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // the hook clears BoneHierarchyChanged when it rebuilds. hook work is budgeted and can land a frame later
        // clearing here loses late bones and rest poses
        if (IsBuilt.Value && BoneCount > 0)
        {
            if (_watchStale)
                WatchBones();
            if (_useStale)
                MarkNodeUse();
            if (_posesDirty && !PoseWaits())
                PoseDue = true;
            if (PoseDue || BoneHierarchyChanged || PoseGliding)
                RunApplyChanges();
        }
    }

    private Slot? _lodRoot;
    private ulong _lodRootAt = ulong.MaxValue;

    // frames the hook blends a new pose over, 1 = instant
    public int PoseBlendFrames { get; private set; } = 1;

    private bool PoseWaits()
    {
        ulong frame = World?.Time.UpdateIndex ?? 0;
        if (_lodRootAt == ulong.MaxValue || frame - _lodRootAt > 60 || frame < _lodRootAt)
        {
            _lodRoot = Avatar.AvatarViewLod.RootOf(Slot);
            _lodRootAt = frame;
        }
        var view = Avatar.AvatarViewLod.Look(_lodRoot);
        bool takes = view.Level == Avatar.AvatarViewLod.Level.StandIn ? view.Capturing : view.PoseFrame(frame);
        // a body behind the head can still be in a mirror or a camera shot, posed every 4th frame it glides between
        // poses instead of stepping at a quarter of the frame rate -xlinka
        if (takes)
            PoseBlendFrames = view.Level is Avatar.AvatarViewLod.Level.Reduced or Avatar.AvatarViewLod.Level.Distant or Avatar.AvatarViewLod.Level.Hidden
                ? Avatar.AvatarViewLod.PoseInterval(view.Level) : 1;
        return !takes;
    }

    // hook still gliding to the last pose, runs again next frame even if no bone moved
    public bool PoseGliding { get; set; }

    public bool PoseDue { get; set; }

    public override void OnDestroy()
    {
        UnwatchBones();
        base.OnDestroy();
        LumoraLogger.Debug($"SkeletonBuilder: Destroyed on slot '{Slot?.SlotName.Value}'");
    }

    private void BonesChanged()
    {
        BoneHierarchyChanged = true;
        _watchStale = true;
        AllBonesMoved();
    }

    private void OnBoneReparented(Slot _)
    {
        _watchStale = true;
        AllBonesMoved();
    }

    // watch both transform paths to the common ancestor when bones detach
    // watching only the skeleton side leaves detached parts following the old body - xlinka
    private void WatchBones()
    {
        _watchStale = false;
        UnwatchBones();
        var owner = Slot;
        var bones = _bones;
        for (int i = 0; i < BoneSlots.Count; i++)
        {
            if (BoneSlots[i] is { IsDestroyed: false } bone)
                bones.Add(bone);
        }

        // anything added, removed or moved under the skeleton can put a renderer or collider on a bone
        foreach (var source in new[] { owner, RootBone.Target })
        {
            if (source != null && !source.IsDestroyed && !_structureSources.Contains(source))
            {
                source.SubtreeStructureChanged += OnStructureChanged;
                _structureSources.Add(source);
            }
        }
        _useStale = true;

        if (BoneHierarchyChanged || _builtParents.Length != BoneSlots.Count)
        {
            _builtParents = new Slot?[BoneSlots.Count];
            for (int i = 0; i < BoneSlots.Count; i++)
                _builtParents[i] = GetRestParent(i);
        }

        // every list is built before anything subscribes so a move on another thread never reads a half built one
        var reaches = new Dictionary<Slot, List<int>>();
        void Reach(Slot s, int i)
        {
            if (!reaches.TryGetValue(s, out var reach))
                reaches[s] = reach = new List<int>();
            if (reach.Count == 0 || reach[^1] != i)
                reach.Add(i);
        }
        for (int i = 0; i < BoneSlots.Count; i++)
        {
            if (BoneSlots[i] is not { IsDestroyed: false } bone)
                continue;
            var frame = _builtParents[i] is { IsDestroyed: false } parent ? parent : owner;
            Slot? meet = null;
            for (var s = bone; s != null && !s.IsDestroyed; s = s.Parent)
            {
                if (frame != null && (ReferenceEquals(s, frame) || frame.IsDescendantOf(s)))
                {
                    meet = s;
                    break;
                }
                Reach(s, i);
            }
            if (frame == null || meet == null || ReferenceEquals(meet, frame))
                continue;
            for (var f = frame; f != null && !f.IsDestroyed && !ReferenceEquals(f, meet); f = f.Parent)
                Reach(f, i);
        }
        foreach (var (s, reach) in reaches)
        {
            Action<IChangeable> moved = _ => BonesMoved(reach);
            s.LocalPosition.Changed += moved;
            s.LocalRotation.Changed += moved;
            s.LocalScale.Changed += moved;
            s.ParentChanged += OnBoneReparented;
            _watched.Add((s, moved));
        }
        AllBonesMoved();
    }

    private void UnwatchBones()
    {
        foreach (var (s, moved) in _watched)
        {
            s.LocalPosition.Changed -= moved;
            s.LocalRotation.Changed -= moved;
            s.LocalScale.Changed -= moved;
            s.ParentChanged -= OnBoneReparented;
        }
        _watched.Clear();
        foreach (var source in _structureSources)
            source.SubtreeStructureChanged -= OnStructureChanged;
        _structureSources.Clear();
        foreach (var bone in _bones)
            bone.NodePoseUnused = false;
        _bones.Clear();
    }

    public Slot? GetRestParent(int index)
    {
        if (index < 0 || index >= BoneCount || index >= BoneSlots.Count)
            return null;
        if (RestPoseParents.Count == BoneCount)
        {
            int parent = RestPoseParents[index];
            return parent >= 0 && parent < BoneSlots.Count && parent != index ? BoneSlots[parent] : null;
        }
        for (var slot = BoneSlots[index]?.Parent; slot != null; slot = slot.Parent)
        {
            if (BoneSlots.Contains(slot))
                return slot;
        }
        return null;
    }

    // marking the bones above the change as used right away is always safe
    // something put on a hand never gets placed against a node that stopped following it, the next update sorts the rest -xlinka
    private void OnStructureChanged(Slot changed)
    {
        for (var s = changed; s != null && !ReferenceEquals(s, Slot); s = s.Parent)
        {
            if (_bones.Contains(s))
                s.NodePoseUnused = false;
        }
        _useStale = true;
    }

    // a bones node is read when something with a platform side like a renderer, collider or light sits on or under
    // it, local helper children included
    // otherwise the skeleton carries it
    private void MarkNodeUse()
    {
        _useStale = false;
        var memo = new Dictionary<Slot, bool>();
        foreach (var bone in _bones)
        {
            if (!bone.IsDestroyed)
                bone.NodePoseUnused = !NodeRead(bone, memo);
        }
    }

    private static bool NodeRead(Slot slot, Dictionary<Slot, bool> memo)
    {
        if (memo.TryGetValue(slot, out bool read))
            return read;
        read = false;
        foreach (var component in slot.Components)
        {
            // collider bodies hang under the world and place from the slot transform, never the node
            // so a bone with only colliders on it doesn't need its node read -xlinka
            if (component is IImplementable && component is not Collider)
            {
                read = true;
                break;
            }
        }
        foreach (var child in slot.Children)
            read |= NodeRead(child, memo);
        foreach (var child in slot.LocalChildren)
            read |= NodeRead(child, memo);
        memo[slot] = read;
        return read;
    }

    // PUBLIC API

    public void BuildFromHierarchy(Slot rootBone)
    {
        if (rootBone == null)
        {
            LumoraLogger.Warn("SkeletonBuilder: Cannot build from null root bone");
            return;
        }

        RootBone.Target = rootBone;
        BoneNames.Clear();
        BoneSlots.Clear();
        RestPoseTransforms.Clear();
        RestPoseParents.Clear();

        CollectBonesRecursive(rootBone);

        IsBuilt.Value = true;
        KeepRestParents();
        BoneHierarchyChanged = true;

        LumoraLogger.Debug($"SkeletonBuilder: Built skeleton with {BoneNames.Count} bones from root '{rootBone.SlotName.Value}'");
    }

    // bones must be added in hierarchical order, parent before children
    public void AddBone(string boneName, Slot boneSlot, float4x4? restPose = null)
    {
        if (string.IsNullOrEmpty(boneName) || boneSlot == null)
        {
            LumoraLogger.Warn("SkeletonBuilder: Cannot add bone with null name or slot");
            return;
        }

        BoneNames.Add(boneName);
        BoneSlots.Add(boneSlot);

        RestPoseTransforms.Add(restPose ?? float4x4.Identity);

        BoneHierarchyChanged = true;

        LumoraLogger.Debug($"SkeletonBuilder: Added bone '{boneName}' (total: {BoneNames.Count})");
    }

    public int GetBoneIndex(string boneName)
    {
        for (int i = 0; i < BoneNames.Count; i++)
        {
            if (BoneNames[i] == boneName)
                return i;
        }
        return -1;
    }

    public Slot GetBoneSlot(string boneName)
    {
        int index = GetBoneIndex(boneName);
        if (index >= 0 && index < BoneSlots.Count)
            return BoneSlots[index]!;
        return null!;
    }

    public int BoneCount => BoneNames.Count;

    public void ClearBones()
    {
        BoneNames.Clear();
        BoneSlots.Clear();
        RestPoseTransforms.Clear();
        RestPoseParents.Clear();
        IsBuilt.Value = false;
        BoneHierarchyChanged = true;

        LumoraLogger.Debug("SkeletonBuilder: Cleared all bones");
    }

    // PRIVATE METHODS

    private void CollectBonesRecursive(Slot bone)
    {
        if (bone == null)
            return;

        BoneNames.Add(bone.SlotName.Value);
        BoneSlots.Add(bone);

        var restPose = CalculateRestPoseTransform(bone);
        RestPoseTransforms.Add(restPose);

        foreach (var child in bone.Children)
        {
            CollectBonesRecursive(child);
        }
    }

    private float4x4 CalculateRestPoseTransform(Slot bone)
    {
        if (bone == null)
            return float4x4.Identity;

        var position = bone.LocalPosition.Value;
        var rotation = bone.LocalRotation.Value;
        var scale = bone.LocalScale.Value;

        var translationMatrix = float4x4.Translate(position);
        var rotationMatrix = float4x4.Rotate(rotation);
        var scaleMatrix = float4x4.Scale(scale);

        return translationMatrix * rotationMatrix * scaleMatrix;
    }
}
