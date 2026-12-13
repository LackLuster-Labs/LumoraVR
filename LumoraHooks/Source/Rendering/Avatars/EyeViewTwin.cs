// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;

namespace Lumora.Godot.Hooks;

// wearer sees only the twin, dirty both skeletons together and rebuild the twin with the bone table - xlinka
// the real skeleton needs a full-body eye-only shadow copy because Godot excludes hidden caster layers - xlinka
public sealed class EyeViewTwin
{
    public Skeleton3D Skeleton { get; }
    public MeshInstance3D Instance { get; }
    public MeshInstance3D Shadow { get; }

    private readonly List<int> _collapsed = new();

    public EyeViewTwin(Skeleton3D skeleton, MeshInstance3D instance, MeshInstance3D shadow)
    {
        Skeleton = skeleton;
        Instance = instance;
        Shadow = shadow;
    }

    public bool Alive
        => Skeleton != null && GodotObject.IsInstanceValid(Skeleton)
        && !Skeleton.IsQueuedForDeletion()
        && Instance != null && GodotObject.IsInstanceValid(Instance) && !Instance.IsQueuedForDeletion()
        && Shadow != null && GodotObject.IsInstanceValid(Shadow) && !Shadow.IsQueuedForDeletion();

    public IReadOnlyList<int> CollapsedBones => _collapsed;

    // a body set to cast only its shadow shows the eyes nothing either. godot has no shadow-only + double-sided
    // setting, naturally, so a double-sided bodys copy casts with its materials culling
    public void Follow(bool visible, GeometryInstance3D.ShadowCastingSetting cast)
    {
        bool drawn = visible && cast != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
        if (Instance.Visible != drawn)
            Instance.Visible = drawn;
        var shadow = cast == GeometryInstance3D.ShadowCastingSetting.Off
            ? GeometryInstance3D.ShadowCastingSetting.Off
            : GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;
        if (Shadow.CastShadow != shadow)
            Shadow.CastShadow = shadow;
        bool casting = visible && shadow != GeometryInstance3D.ShadowCastingSetting.Off;
        if (Shadow.Visible != casting)
            Shadow.Visible = casting;
    }

    public void SetCollapsedBones(List<int> boneIndices)
    {
        // the skeleton only writes bones that moved so a bone let out of the collapse gets its pose from the real
        // skeleton here instead of sitting zeroed till it next moves
        var body = Skeleton != null && GodotObject.IsInstanceValid(Skeleton) ? Skeleton.GetParent() as Skeleton3D : null;
        for (int i = 0; i < _collapsed.Count; i++)
        {
            int index = _collapsed[i];
            if (body != null && !boneIndices.Contains(index) && index < body.GetBoneCount())
            {
                Skeleton!.SetBonePosePosition(index, body.GetBonePosePosition(index));
                Skeleton.SetBonePoseRotation(index, body.GetBonePoseRotation(index));
                Skeleton.SetBonePoseScale(index, body.GetBonePoseScale(index));
            }
        }

        _collapsed.Clear();
        int top = -1;
        foreach (int index in boneIndices)
        {
            if (index >= 0 && !_collapsed.Contains(index))
            {
                _collapsed.Add(index);
                top = System.Math.Max(top, index);
            }
        }
        _isCollapsed = new bool[top + 1];
        foreach (int index in _collapsed)
            _isCollapsed[index] = true;
        _rezero.Clear();
        _rezeroAll = true;
    }

    // a zeroed bone stays zero till its scale gets written again so the next FinishPoses only rezeroes those, not
    // every collapsed bone every frame the body moves. a new collapse set zeroes the lot once
    private bool[] _isCollapsed = System.Array.Empty<bool>();
    private readonly List<int> _rezero = new();
    private bool _rezeroAll = true;

    public void FollowPose(int boneIndex, in Vector3 position, in Quaternion rotation, in Vector3 scale,
        bool writePosition, bool writeRotation, bool writeScale)
    {
        if (writePosition)
            Skeleton.SetBonePosePosition(boneIndex, position);
        if (writeRotation)
            Skeleton.SetBonePoseRotation(boneIndex, rotation);
        if (writeScale)
        {
            Skeleton.SetBonePoseScale(boneIndex, scale);
            if (boneIndex < _isCollapsed.Length && _isCollapsed[boneIndex])
                _rezero.Add(boneIndex);
        }
    }

    // zero not tiny, children inherit the zero basis and land on the bone origin which takes the whole head with it
    // instead of leaving a speck of face in front of the eyes
    public void FinishPoses()
    {
        if (_rezeroAll)
        {
            for (int i = 0; i < _collapsed.Count; i++)
                Skeleton.SetBonePoseScale(_collapsed[i], Vector3.Zero);
            _rezeroAll = false;
        }
        else
        {
            for (int i = 0; i < _rezero.Count; i++)
                Skeleton.SetBonePoseScale(_rezero[i], Vector3.Zero);
        }
        _rezero.Clear();
    }

    public void Free()
    {
        if (Instance != null && GodotObject.IsInstanceValid(Instance))
            Instance.Visible = false;
        if (Skeleton != null && GodotObject.IsInstanceValid(Skeleton) && !Skeleton.IsQueuedForDeletion())
            Skeleton.QueueFree();
        if (Shadow != null && GodotObject.IsInstanceValid(Shadow) && !Shadow.IsQueuedForDeletion())
        {
            Shadow.Visible = false;
            Shadow.QueueFree();
        }
    }
}
