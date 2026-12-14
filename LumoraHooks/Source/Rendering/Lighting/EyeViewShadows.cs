// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// Hidden head meshes need eye-only shadow copies because Godot casts only camera-visible layers. Mirrors keep the original shadow. - xlinka
// Refresh each frame and drop copies when the source returns to view; rigid meshes here, skinned copies in EyeViewTwin. Main thread only. - xlinka
internal static class EyeViewShadows
{
    private static readonly StringName CopyMeta = "lumora_eye_shadow";
    private static readonly Dictionary<MeshInstance3D, MeshInstance3D> _copies = new();
    private static readonly List<MeshInstance3D> _drop = new();
    private static bool _ticking;

    // the head output's eye mask leaves these out
    private const uint EyesSkip = (uint)(RenderHelper.HIDDEN_LAYER | RenderHelper.OVERLAY_LAYER
        | RenderHelper.FREECAM_INDICATOR_LAYER | RenderHelper.LOCAL_HEAD_LAYER | RenderHelper.OWN_NAMEPLATE_LAYER);

    // drawn by mirrors and cameras, never by the eyes
    public static bool HiddenFromEyesOnly(uint layers)
        => (layers & (uint)RenderHelper.LOCAL_HEAD_LAYER) != 0 && (layers & ~EyesSkip) == 0;

    public static bool IsCopy(Node node) => node.HasMeta(CopyMeta);

    public static MeshInstance3D Create(string name)
    {
        var copy = new MeshInstance3D
        {
            Name = name,
            Layers = (uint)RenderHelper.EYES_ONLY_LAYER,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            Transform = Transform3D.Identity,
        };
        copy.SetMeta(CopyMeta, true);
        return copy;
    }

    public static void Follow(MeshInstance3D source)
    {
        if (source == null || !GodotObject.IsInstanceValid(source) || source.Skin != null || IsCopy(source)
            || _copies.ContainsKey(source) || !HiddenFromEyesOnly(source.Layers))
            return;
        var copy = Create("EyeViewShadow");
        source.AddChild(copy);
        _copies[source] = copy;
        Mirror(source, copy);
        if (!_ticking && global::Godot.Engine.GetMainLoop() is SceneTree tree)
        {
            _ticking = true;
            tree.ProcessFrame += Tick;
        }
    }

    private static void Tick()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("EyeViewShadows");
        if (_copies.Count == 0)
            return;
        _drop.Clear();
        foreach (var (source, copy) in _copies)
        {
            if (!GodotObject.IsInstanceValid(source) || source.IsQueuedForDeletion() || !GodotObject.IsInstanceValid(copy)
                || copy.IsQueuedForDeletion() || source.Skin != null || !HiddenFromEyesOnly(source.Layers))
            {
                _drop.Add(source);
                continue;
            }
            Mirror(source, copy);
        }
        foreach (var source in _drop)
        {
            Drop(source);
        }
    }

    // An inventory mesh can spend its first frame under its slot before its skin arrives.
    internal static void Drop(MeshInstance3D source)
    {
        if (_copies.Remove(source, out var copy) && GodotObject.IsInstanceValid(copy) && !copy.IsQueuedForDeletion())
        {
            copy.Visible = false;
            copy.QueueFree();
        }
    }

    // only writes changes, each one re-renders the lights around it
    private static void Mirror(MeshInstance3D source, MeshInstance3D copy)
    {
        bool casts = source.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off && source.Mesh != null;
        if (copy.Visible != casts)
            copy.Visible = casts;
        if (!casts)
            return;
        if (!ReferenceEquals(copy.Mesh, source.Mesh))
            copy.Mesh = source.Mesh;
        if (!ReferenceEquals(copy.MaterialOverride, source.MaterialOverride))
            copy.MaterialOverride = source.MaterialOverride;
        int surfaces = System.Math.Min(source.GetSurfaceOverrideMaterialCount(), copy.GetSurfaceOverrideMaterialCount());
        for (int i = 0; i < surfaces; i++)
        {
            var material = source.GetSurfaceOverrideMaterial(i);
            if (!ReferenceEquals(copy.GetSurfaceOverrideMaterial(i), material))
                copy.SetSurfaceOverrideMaterial(i, material);
        }
        if (copy.ExtraCullMargin != source.ExtraCullMargin)
            copy.ExtraCullMargin = source.ExtraCullMargin;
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
