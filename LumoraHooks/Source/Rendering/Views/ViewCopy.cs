// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// Copies use the override's view band while originals retain other bands. Restore prior layers on release, respecting CameraHiding ownership and later renderer changes. - xlinka
internal sealed class ViewCopy
{
    private static readonly StringName CopyMeta = "lumora_view_copy";

    // originals kept out of cameras, a camera filming their slot alone must not pick them up
    private static readonly HashSet<VisualInstance3D> CameraOriginals = new(ReferenceEqualityComparer.Instance);

    public MeshInstance3D Instance { get; }
    public uint Band { get; }

    private readonly System.Func<uint, uint> _notIn;
    private readonly uint _seen;
    private readonly bool _keepFromCameras;
    private readonly bool _manageOriginal;
    private uint _before;
    private uint _written;

    private ViewCopy(MeshInstance3D instance, uint band, uint seen, System.Func<uint, uint> notIn, bool keepFromCameras,
        bool manageOriginal, uint before)
    {
        Instance = instance;
        Band = band;
        _seen = seen;
        _notIn = notIn;
        _keepFromCameras = keepFromCameras;
        _manageOriginal = manageOriginal;
        _before = before;
        _written = notIn(before);
    }

    public static bool IsCopy(Node node) => node.HasMeta(CopyMeta);

    // true for a copy meant for another kind of view, or an original standing in for a camera override's copy
    public static bool SkippedByCameras(VisualInstance3D node)
        => node.HasMeta(CopyMeta) ? (uint)node.GetMeta(CopyMeta).AsInt64() != RenderHelper.CAMERA_VIEW_LAYER
            : CameraOriginals.Count > 0 && CameraOriginals.Contains(node);

    // band = the copys. seen = what the overrides views draw, an original on none of it gets no copy. notIn = what
    // the original wears for what it wore. topLevel = placed by hand, else it rides on the original. manageOriginal
    // false = the caller writes the originals layers some other way, like a renderers own view layers
    public static ViewCopy? Take(MeshInstance3D original, string name, uint band, uint seen, System.Func<uint, uint> notIn,
        bool keepFromCameras, bool topLevel, bool manageOriginal = true)
    {
        uint before = CameraHiding.OriginalOf(original) ?? original.Layers;
        if ((before & seen) == 0)
            return null;
        var instance = new MeshInstance3D { Name = name, Layers = band, TopLevel = topLevel };
        instance.SetMeta(CopyMeta, (long)band);
        original.AddChild(instance);
        if (!topLevel)
            instance.Transform = Transform3D.Identity;
        var copy = new ViewCopy(instance, band, seen, notIn, keepFromCameras, manageOriginal, before);
        if (manageOriginal)
            original.Layers = copy._written;
        if (keepFromCameras)
            CameraOriginals.Add(original);
        return copy;
    }

    // false when the original moved somewhere the override does not show, let it go
    public bool Keep(MeshInstance3D original)
    {
        if (!_manageOriginal)
            return true;
        uint current = original.Layers;
        if (current == _written || (current & CameraHiding.PoolBits) != 0)
            return true;
        _before = current;
        if ((current & _seen) == 0)
        {
            _written = current;
            return false;
        }
        _written = _notIn(current);
        original.Layers = _written;
        return true;
    }

    public void Release(MeshInstance3D original)
    {
        if (GodotObject.IsInstanceValid(Instance) && !Instance.IsQueuedForDeletion())
            Instance.QueueFree();
        if (!GodotObject.IsInstanceValid(original))
        {
            CameraOriginals.Remove(original);
            return;
        }
        if (_keepFromCameras)
            CameraOriginals.Remove(original);
        if (!_manageOriginal)
            return;
        uint current = original.Layers;
        if (current == _written || (current & CameraHiding.PoolBits) != 0)
            original.Layers = _before;
    }

    // only writes what changed, every write refiles the instance and re-renders the fucking shadows round it.
    // surfaces whose material the override owns are left alone
    public static void Match(MeshInstance3D source, MeshInstance3D copy, bool all, System.Func<int, bool>? owned = null)
    {
        if (!ReferenceEquals(copy.Mesh, source.Mesh))
            copy.Mesh = source.Mesh;
        int surfaces = System.Math.Min(source.GetSurfaceOverrideMaterialCount(), copy.GetSurfaceOverrideMaterialCount());
        for (int i = 0; i < surfaces; i++)
        {
            if (owned != null && owned(i))
                continue;
            var material = source.GetSurfaceOverrideMaterial(i);
            if (!ReferenceEquals(copy.GetSurfaceOverrideMaterial(i), material))
                copy.SetSurfaceOverrideMaterial(i, material);
        }
        if (!all)
            return;
        if (!ReferenceEquals(copy.Skin, source.Skin))
            copy.Skin = source.Skin;
        if (!ReferenceEquals(copy.MaterialOverride, source.MaterialOverride))
            copy.MaterialOverride = source.MaterialOverride;
        if (!ReferenceEquals(copy.MaterialOverlay, source.MaterialOverlay))
            copy.MaterialOverlay = source.MaterialOverlay;
        if (copy.CastShadow != source.CastShadow)
            copy.CastShadow = source.CastShadow;
        if (copy.ExtraCullMargin != source.ExtraCullMargin)
            copy.ExtraCullMargin = source.ExtraCullMargin;
        if (copy.CustomAabb != source.CustomAabb)
            copy.CustomAabb = source.CustomAabb;
        if (copy.SortingOffset != source.SortingOffset)
            copy.SortingOffset = source.SortingOffset;
        TransparencySortGroups.CopyShell(source, copy);
        if (copy.Transparency != source.Transparency)
            copy.Transparency = source.Transparency;
        if (copy.IgnoreOcclusionCulling != source.IgnoreOcclusionCulling)
            copy.IgnoreOcclusionCulling = source.IgnoreOcclusionCulling;
        if (copy.GIMode != source.GIMode)
            copy.GIMode = source.GIMode;
        if (copy.VisibilityRangeBegin != source.VisibilityRangeBegin)
            copy.VisibilityRangeBegin = source.VisibilityRangeBegin;
        if (copy.VisibilityRangeEnd != source.VisibilityRangeEnd)
            copy.VisibilityRangeEnd = source.VisibilityRangeEnd;
        if (copy.VisibilityRangeBeginMargin != source.VisibilityRangeBeginMargin)
            copy.VisibilityRangeBeginMargin = source.VisibilityRangeBeginMargin;
        if (copy.VisibilityRangeEndMargin != source.VisibilityRangeEndMargin)
            copy.VisibilityRangeEndMargin = source.VisibilityRangeEndMargin;
        if (copy.VisibilityRangeFadeMode != source.VisibilityRangeFadeMode)
            copy.VisibilityRangeFadeMode = source.VisibilityRangeFadeMode;
    }
}
