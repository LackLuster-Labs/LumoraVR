// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core.Assets;

namespace Lumora.Godot.Hooks;

// Skinning cancels the instance transform. Use skeleton bone bounds, expanded by 10% and vertex reach, at the current bone spacing relative to bind spacing. - xlinka
public partial class SkinnedMeshHook : ITextureStreamShape
{
    private readonly List<(MaterialAssetHook Material, int Submesh)> _streamSurfaces = new();
    private int[]? _streamBindBones;
    private float _streamBindDiagonal;
    private Transform3D _streamFirstBind = Transform3D.Identity;
    private Aabb _streamRestBox;
    private bool _streamRestKnown;

    private static object? DrawnOf(MaterialAsset? material)
        => material == null ? null : material.Hook is MaterialAssetHook hook ? hook.DrawnMaterial : material.GodotMaterial;

    private void TellStreaming(int surfaces)
    {
        if (!TextureStreaming.On)
            return;
        _streamSurfaces.Clear();
        for (int surface = 0; surface < surfaces; surface++)
        {
            int index = SubmeshOf(surface);
            if (Owner.MaterialFor(index)?.Asset?.Hook is MaterialAssetHook material)
                _streamSurfaces.Add((material, index));
        }
        TextureStreaming.Wear(this, _streamSurfaces);
    }

    // the skins binds, which bone each rides and where the binds sit apart in mesh space
    private void NoteStreamBinds(int[] bones, Transform3D[] poses)
    {
        _streamBindBones = bones;
        _streamFirstBind = poses.Length > 0 ? poses[0] : Transform3D.Identity;
        bool any = false;
        Vector3 low = default, high = default;
        for (int i = 0; i < poses.Length; i++)
        {
            var at = poses[i].AffineInverse().Origin;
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
        _streamBindDiagonal = any ? (high - low).Length() : 0f;
    }

    private void NoteStreamRest(Aabb box)
    {
        _streamRestBox = box;
        _streamRestKnown = true;
    }

    TextureStreamShow ITextureStreamShape.StreamShow
    {
        get
        {
            var owner = Owner;
            if (!MeshInstanceAlive || !_meshApplied || owner == null || owner.IsDestroyed || owner.LocalParked || owner.World is not { } world
                || world.Focus == Lumora.Core.World.WorldFocus.Background || !_meshInstance.IsInsideTree() || !_meshInstance.IsVisibleInTree())
                return TextureStreamShow.Hidden;
            return world.IsUserspace || world.Focus != Lumora.Core.World.WorldFocus.Focused ? TextureStreamShow.Whole : TextureStreamShow.Shown;
        }
    }

    bool ITextureStreamShape.StreamBounds(long frame, out Vector3 low, out Vector3 high, out float areaScale)
    {
        low = high = default;
        areaScale = 0f;
        // out of the tree a global transform is identity plus an engine error every step, the shape reads as sat at
        // the world origin. false keeps the whole picture till it's back -xlinka
        if (!MeshInstanceAlive || !_meshInstance.IsInsideTree())
            return false;
        var bones = _streamBindBones;
        if (_skeletonBound && SkeletonAlive && bones != null && bones.Length > 0 && _meshInstance.Skin != null)
        {
            if (!_skeleton.IsInsideTree())
                return false;
            var origins = TextureStreamBones.Origins(_skeleton, frame);
            bool any = false;
            foreach (int bone in bones)
            {
                if ((uint)bone >= (uint)origins.Length)
                    continue;
                var at = origins[bone];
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
            float scale;
            float diagonal = (high - low).Length();
            if (_streamBindDiagonal > 1e-6f && diagonal > 0f)
            {
                scale = diagonal / _streamBindDiagonal;
                areaScale = scale * scale;
            }
            else
            {
                // one joint or every joint on one spot, that joints pose against its bind gives the scale
                if ((uint)bones[0] >= (uint)_skeleton.GetBoneCount())
                    return false;
                var b = (_skeleton.GlobalTransform * _skeleton.GetBoneGlobalPose(bones[0]) * _streamFirstBind).Basis;
                areaScale = (float)TextureStreamMath.SmallestAreaScale(b.X.X, b.Y.X, b.Z.X, b.X.Y, b.Y.Y, b.Z.Y, b.X.Z, b.Y.Z, b.Z.Z);
                scale = Mathf.Sqrt(areaScale);
            }
            if (!(scale > 0f) || !float.IsFinite(scale))
                return false;
            float reach = Owner.MeshAsset.Asset?.MeshData is { } mesh ? UvDensityCache.Get(mesh).Reach * scale : 0f;
            var grow = (high - low) * 0.05f + new Vector3(reach, reach, reach);
            low -= grow;
            high += grow;
            return true;
        }

        // not on a skeleton, drawn from its own node in the pose it was built in
        if (!_streamRestKnown)
            return false;
        var placed = _meshInstance.GlobalTransform;
        var world = placed * _streamRestBox;
        low = world.Position;
        high = world.End;
        var basis = placed.Basis;
        areaScale = (float)TextureStreamMath.SmallestAreaScale(basis.X.X, basis.Y.X, basis.Z.X, basis.X.Y, basis.Y.Y, basis.Z.Y,
            basis.X.Z, basis.Y.Z, basis.Z.Z);
        return true;
    }

    double ITextureStreamShape.StreamDensity(int submesh)
        => Owner?.MeshAsset.Asset?.MeshData is { } mesh ? UvDensityCache.Get(mesh).Of(submesh) : double.NaN;

    private static Vector3 Least(Vector3 a, Vector3 b) => new(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y), Mathf.Min(a.Z, b.Z));

    private static Vector3 Most(Vector3 a, Vector3 b) => new(Mathf.Max(a.X, b.X), Mathf.Max(a.Y, b.Y), Mathf.Max(a.Z, b.Z));
}
