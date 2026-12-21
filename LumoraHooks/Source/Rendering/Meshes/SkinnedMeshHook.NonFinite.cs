// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// a bone at NaN scale hides the vertices on it. a cull box following the bones takes that NaN and loses the whole mesh,
// so while the skeleton holds such a bone the box is built round the finite bones only - xlinka
public partial class SkinnedMeshHook
{
    private SkeletonHook? _posedFrom;

    private void WatchNonFinite()
    {
        var hook = OwnSkeletonHook;
        if (ReferenceEquals(hook, _posedFrom))
            return;
        if (_posedFrom != null)
            _posedFrom.PosesPushed -= OnSkeletonPosed;
        _posedFrom = hook;
        if (hook != null)
            hook.PosesPushed += OnSkeletonPosed;
    }

    // after a pose pass on a skeleton holding a non-finite bone, and once more when the last one clears
    private void OnSkeletonPosed()
    {
        if (!MeshInstanceAlive || _arrayMesh == null || !ReferenceEquals(_cullBoxMesh, _arrayMesh) || _cullBoxFixed)
            return;
        var box = FollowBox();
        if (_meshInstance.CustomAabb != box)
            _meshInstance.CustomAabb = box;
        if (_twin != null && _twin.Alive)
        {
            if (_twin.Instance.CustomAabb != box)
                _twin.Instance.CustomAabb = box;
            if (_twin.Shadow.CustomAabb != box)
                _twin.Shadow.CustomAabb = box;
        }
    }

    // none lets godot follow the bones itself, a box only while the skeleton holds a non-finite bone
    private Aabb FollowBox() => _posedFrom is { NonFiniteBones: > 0 } && FiniteBoneBox(out var box) ? box : default;

    // round the finite bones the binds ride, in the instance's space, grown by how far a vertex sits from its bone at the
    // current spacing, or half the rest box until that is measured
    private bool FiniteBoneBox(out Aabb box)
    {
        box = default;
        var bones = _streamBindBones;
        if (bones == null || bones.Length == 0 || !SkeletonAlive || !_skeleton.IsInsideTree() || !_meshInstance.IsInsideTree())
            return false;
        var toLocal = _meshInstance.GlobalTransform.AffineInverse() * _skeleton.GlobalTransform;
        int count = _skeleton.GetBoneCount();
        bool any = false;
        Vector3 low = default, high = default;
        foreach (int bone in bones)
        {
            if ((uint)bone >= (uint)count)
                continue;
            var at = toLocal * _skeleton.GetBoneGlobalPose(bone).Origin;
            if (!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z))
                continue;
            if (!any)
            {
                low = high = at;
                any = true;
                continue;
            }
            low = Least(low, at);
            high = Most(high, at);
        }
        if (!any)
            return false;
        float spread = (high - low).Length();
        float scale = _streamBindDiagonal > 1e-6f && spread > 0f ? spread / _streamBindDiagonal : 1f;
        float reach = Owner.MeshAsset.Asset?.MeshData is { } mesh ? UvDensityCache.Get(mesh).Reach : 0f;
        float grow = (reach > 0f ? reach : _arrayMesh.GetAabb().Size.Length() * 0.5f) * scale;
        if (!float.IsFinite(grow))
            grow = 0f;
        var pad = (high - low) * 0.05f + new Vector3(grow, grow, grow);
        box = new Aabb(low - pad, high - low + pad * 2f);
        return true;
    }
}
