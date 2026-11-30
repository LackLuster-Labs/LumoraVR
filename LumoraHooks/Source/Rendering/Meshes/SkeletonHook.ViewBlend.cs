// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// Interpolate moved bones from their last drawn pose over one world frame. Pushes run during the world frame; interpolation runs on main, never concurrently. - xlinka
// Start new interpolations when the frame lands; existing glides continue until then and resting bones hold their drawn pose. Restore world poses after skinning; enable the modifier only while bones glide. - xlinka
public partial class SkeletonHook
{
    private Vector3[] _viewFromPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _viewFromRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _viewFromScale = System.Array.Empty<Vector3>();
    private Vector3[] _viewToPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _viewToRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _viewToScale = System.Array.Empty<Vector3>();
    private long[] _viewStarted = System.Array.Empty<long>();
    private bool[] _viewOn = System.Array.Empty<bool>();
    // Carried skeletons hold their drawn pose until the world frame lands, then move with the origin instead of interpolating independently. - xlinka
    private bool[] _viewHeld = System.Array.Empty<bool>();
    // pushed in the open world frame, the pose the glide goes to once it lands
    private bool[] _viewPending = System.Array.Empty<bool>();
    private Vector3[] _viewNextPosition = System.Array.Empty<Vector3>();
    private Quaternion[] _viewNextRotation = System.Array.Empty<Quaternion>();
    private Vector3[] _viewNextScale = System.Array.Empty<Vector3>();
    private bool _carried;
    private ulong _carriedAt = ulong.MaxValue;
    // Send the skeleton transform through ViewBlend too, keeping its identity-parented skinned meshes aligned with interpolated bones and attached renderers. - xlinka
    private Lumora.Core.Slot? _movesOf;
    private System.Action<Lumora.Core.Slot>? _onOwnerMoved;
    private Transform3D _placedSkeleton;
    private bool _skeletonPlaced;
    private static readonly List<Skeleton3D> MovedSkeletons = new();
    private readonly List<int> _viewBones = new();
    private readonly List<ViewBlendBones> _viewModifiers = new();
    private static readonly List<Skeleton3D> ViewSkeletons = new();
    private bool _viewWanted;

    private void SizeViewBlend(int bones)
    {
        _viewFromPosition = new Vector3[bones];
        _viewFromRotation = new Quaternion[bones];
        _viewFromScale = new Vector3[bones];
        _viewToPosition = new Vector3[bones];
        _viewToRotation = new Quaternion[bones];
        _viewToScale = new Vector3[bones];
        _viewStarted = new long[bones];
        _viewOn = new bool[bones];
        _viewHeld = new bool[bones];
        _viewPending = new bool[bones];
        _viewNextPosition = new Vector3[bones];
        _viewNextRotation = new Quaternion[bones];
        _viewNextScale = new Vector3[bones];
        _viewBones.Clear();
    }

    // once a world frame, the push runs in it
    private bool Carried()
    {
        ulong frame = Owner.World?.Time.UpdateIndex ?? 0;
        if (frame != _carriedAt)
        {
            _carriedAt = frame;
            _carried = Owner.Slot is { IsDestroyed: false } slot && ViewBlend.Carried(slot);
        }
        return _carried;
    }

    // in Push, before the new pose replaces the pushed one. the bone stays where the view draws it till the frame lands
    private void NoteViewMove(int bone, in Vector3 position, in Quaternion rotation, in Vector3 scale)
    {
        if (!ViewBlend.On || bone >= _viewOn.Length || bone >= _pushedValid.Length || !_pushedValid[bone])
            return;
        if (!_viewOn[bone])
        {
            Hold(bone, _pushedPosition[bone], _pushedRotation[bone], _pushedScale[bone]);
            _viewOn[bone] = true;
            _viewBones.Add(bone);
            if (_viewBones.Count == 1)
                SetViewModifiersActive(true);
        }
        else if (!_viewHeld[bone] && Carried())
        {
            // a body put on mid glide stops where it is drawn, it lands with the origin from here
            ViewPose(bone, ViewBlend.Now(), out var drawnPosition, out var drawnRotation, out var drawnScale);
            Hold(bone, drawnPosition, drawnRotation, drawnScale);
        }
        _viewNextPosition[bone] = position;
        _viewNextRotation[bone] = rotation;
        _viewNextScale[bone] = scale;
        _viewPending[bone] = true;
        if (!_viewWanted)
        {
            _viewWanted = true;
            ViewBlend.WantModifiers(this);
        }
    }

    private void Hold(int bone, in Vector3 position, in Quaternion rotation, in Vector3 scale)
    {
        _viewFromPosition[bone] = _viewToPosition[bone] = position;
        _viewFromRotation[bone] = _viewToRotation[bone] = rotation;
        _viewFromScale[bone] = _viewToScale[bone] = scale;
        _viewHeld[bone] = true;
    }

    private void ViewPose(int bone, long now, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        float at = _viewHeld[bone] ? 0f : ViewBlend.Progress(_viewStarted[bone], now);
        if (at >= 1f)
        {
            position = _viewToPosition[bone];
            rotation = _viewToRotation[bone];
            scale = _viewToScale[bone];
            return;
        }
        position = _viewFromPosition[bone].Lerp(_viewToPosition[bone], at);
        rotation = _viewFromRotation[bone].Slerp(_viewToRotation[bone], at);
        scale = _viewFromScale[bone].Lerp(_viewToScale[bone], at);
    }

    // main, from ViewBlendBones on one of this hooks skeletons. the bones still gliding get their view pose
    internal void ApplyViewBlend(Skeleton3D skeleton, long now)
    {
        int count = skeleton.GetBoneCount();
        for (int k = 0; k < _viewBones.Count; k++)
        {
            int bone = _viewBones[k];
            if (bone >= count)
                continue;
            ViewPose(bone, now, out var position, out var rotation, out var scale);
            skeleton.SetBonePosePosition(bone, position);
            skeleton.SetBonePoseRotation(bone, rotation);
            // the skeleton holds the pushed scale, a held or gliding bone only needs it when that differs
            if (scale != _pushedScale[bone])
                skeleton.SetBonePoseScale(bone, scale);
        }
    }

    internal int ViewBonesGliding => _viewBones.Count;

    // main, pre-draw. a bone at the end of its glide stops gliding, its pushed pose is already the one drawn
    internal bool PruneViewBlend(long now)
    {
        for (int k = _viewBones.Count - 1; k >= 0; k--)
        {
            int bone = _viewBones[k];
            if (_viewHeld[bone] || _viewPending[bone] || ViewBlend.Progress(_viewStarted[bone], now) < 1f)
                continue;
            _viewOn[bone] = false;
            _viewBones[k] = _viewBones[^1];
            _viewBones.RemoveAt(_viewBones.Count - 1);
        }
        if (_viewBones.Count == 0)
            SetViewModifiersActive(false);
        return _viewBones.Count > 0;
    }

    private void WatchOwnerMoves()
    {
        var slot = Owner?.Slot;
        if (ReferenceEquals(slot, _movesOf))
            return;
        UnwatchOwnerMoves();
        if (slot == null || slot.IsDestroyed)
            return;
        _onOwnerMoved ??= _ => SkeletonMoved();
        slot.WorldTransformChanged += _onOwnerMoved;
        _movesOf = slot;
    }

    private void UnwatchOwnerMoves()
    {
        if (_movesOf != null && _onOwnerMoved != null)
            _movesOf.WorldTransformChanged -= _onOwnerMoved;
        _movesOf = null;
        _skeletonPlaced = false;
    }

    // world frame, the builders slot moved or the skeletons offset changed
    private void SkeletonMoved()
    {
        if (!ViewBlend.On || _skeleton == null || !GodotObject.IsInstanceValid(_skeleton))
        {
            _skeletonPlaced = false;
            return;
        }
        if (Owner?.Slot is not { IsDestroyed: false } slot || !SlotHook.TryGetDrawnTransform(slot, out var drawn))
            return;
        var to = drawn * _offset;
        if (_skeletonPlaced && to != _placedSkeleton)
        {
            bool carried = ViewBlend.Carried(slot);
            var skeletons = MovedSkeletons;
            skeletons.Clear();
            CollectDrawnSkeletons(skeletons);
            foreach (var skeleton in skeletons)
            {
                int count = skeleton.GetChildCount();
                for (int i = 0; i < count; i++)
                {
                    if (skeleton.GetChild(i) is MeshInstance3D mesh)
                        ViewBlend.Moved(mesh.GetInstance(), in _placedSkeleton, in to, carried);
                }
            }
            skeletons.Clear();
        }
        _placedSkeleton = to;
        _skeletonPlaced = true;
    }

    // main, the world frame landed. its bones glide from where they are drawn now, a carried body shows the pose it
    // pushed in the same step as the origin. start = where the glides of this landing begin, see ViewBlend
    internal void LandViewHolds(long now, long start)
    {
        bool carried = Carried();
        bool released = false;
        for (int k = _viewBones.Count - 1; k >= 0; k--)
        {
            int bone = _viewBones[k];
            if (!_viewPending[bone])
                continue;
            _viewPending[bone] = false;
            if (carried)
            {
                _viewHeld[bone] = false;
                _viewOn[bone] = false;
                _viewBones[k] = _viewBones[^1];
                _viewBones.RemoveAt(_viewBones.Count - 1);
                released = true;
                continue;
            }
            ViewPose(bone, now, out var position, out var rotation, out var scale);
            _viewFromPosition[bone] = position;
            _viewFromRotation[bone] = rotation;
            _viewFromScale[bone] = scale;
            _viewToPosition[bone] = _viewNextPosition[bone];
            _viewToRotation[bone] = _viewNextRotation[bone];
            _viewToScale[bone] = _viewNextScale[bone];
            _viewStarted[bone] = start;
            _viewHeld[bone] = false;
        }
        if (released && _viewBones.Count == 0)
            SetViewModifiersActive(false);
    }

    private void SetViewModifiersActive(bool on)
    {
        foreach (var modifier in _viewModifiers)
        {
            if (GodotObject.IsInstanceValid(modifier) && modifier.Active != on)
            {
                modifier.Active = on;
                ViewBlendBones.Follow(modifier.GetParent() as Skeleton3D);
            }
        }
    }

    // main, a finished world frame. a modifier on every skeleton that draws these bones, gliding first in the order
    internal void EnsureViewModifiers()
    {
        _viewWanted = false;
        var skeletons = ViewSkeletons;
        skeletons.Clear();
        CollectDrawnSkeletons(skeletons);
        for (int i = _viewModifiers.Count - 1; i >= 0; i--)
        {
            var modifier = _viewModifiers[i];
            if (!GodotObject.IsInstanceValid(modifier) || modifier.GetParent() is not Skeleton3D parent || !skeletons.Contains(parent))
            {
                if (GodotObject.IsInstanceValid(modifier))
                    modifier.QueueFree();
                _viewModifiers.RemoveAt(i);
            }
        }
        foreach (var skeleton in skeletons)
        {
            bool has = false;
            foreach (var modifier in _viewModifiers)
                has |= ReferenceEquals(modifier.GetParent(), skeleton);
            if (has)
                continue;
            var added = new ViewBlendBones { Name = "ViewBlendBones", Active = _viewBones.Count > 0 };
            added.Bind(this);
            skeleton.AddChild(added);
            skeleton.MoveChild(added, 0);
            _viewModifiers.Add(added);
            ViewBlendBones.Follow(skeleton);
        }
    }

    // main, the view blend went off or the hook is going. every bone keeps its pushed pose
    internal void DropViewModifiers()
    {
        foreach (var modifier in _viewModifiers)
        {
            if (GodotObject.IsInstanceValid(modifier))
            {
                modifier.QueueFree();
                ViewBlendBones.Follow(modifier.GetParent() as Skeleton3D);
            }
        }
        _viewModifiers.Clear();
        for (int k = 0; k < _viewBones.Count; k++)
        {
            _viewOn[_viewBones[k]] = false;
            _viewHeld[_viewBones[k]] = false;
            _viewPending[_viewBones[k]] = false;
        }
        _viewBones.Clear();
        _viewWanted = false;
    }
}
