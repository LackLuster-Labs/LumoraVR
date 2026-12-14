// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;

namespace Lumora.Godot.Helpers;

public static class RenderHelper
{
    public static Action<Camera3D> RegisterCamera = null!;

    // in VR a hooks own viewport returns the desktop mirror camera, the XRCamera3D lives in the XR viewport, cheers
    // godot
    // null until the bootstrap has a camera -xlinka
    public static Func<Camera3D?>? ViewerCamera;

    public const int PUBLIC_LAYER = 1 << 0;
    public const int PRIVATE_LAYER = 1 << 1;
    public const int TEMP_LAYER = 1 << 2;
    // never drawn by eyes, the dashs offscreen UI and the cubemap boxes for probes showing a stored cubemap, see
    // ReflectionProbeHook.SyncSeed. no eye mask or scene-capturing probe includes this bit
    public const int HIDDEN_LAYER = 1 << 3;
    public const int OVERLAY_LAYER = 1 << 4;
    // free-cam position marker, sphere + label, drawn for others and culled from the local view so it doesnt sit on
    // your own camera -xlinka
    public const int FREECAM_INDICATOR_LAYER = 1 << 19;
    // culled from the eye cameras only. godot only casts a shadow for cameras that see the layer, brilliant, so the
    // eyes get it from a shadow-only copy on EYES_ONLY_LAYER, see EyeViewShadows and EyeViewTwin
    // while no other camera sees it ShadowBudget keeps shadowed lights off it -xlinka
    public const int LOCAL_HEAD_LAYER = 1 << 18;
    // eye cameras ONLY. headless twin of a skinned body and the shadow copies of what the eyes skip, real instance on
    // LOCAL_HEAD_LAYER. every single camera but the two eyes has to mask this bit off -xlinka
    public const int EYES_ONLY_LAYER = 1 << 17;
    public const int MIRROR_LAYER = Lumora.Core.Components.RenderLayerOverride.MirrorLayer;
    public const int NAMEPLATE_LAYER = Lumora.Core.Components.RenderLayerOverride.NameplateLayer;
    public const int POINTER_LAYER = Lumora.Core.Components.RenderLayerOverride.PointerLayer;
    public const int OWN_NAMEPLATE_LAYER = Lumora.Core.Components.RenderLayerOverride.OwnNameplateLayer;

    // View overrides use copies on view-specific bands because all views share one scene. Eye cameras use the lower twenty bits; captures select their own band. - xlinka
    public const int MIRROR_VIEW_LAYER = 1 << 20;
    public const int CAMERA_VIEW_LAYER = 1 << 21;
    public const int PORTAL_VIEW_LAYER = 1 << 22;
    public const int PROBE_VIEW_LAYER = 1 << 23;
    public const int VIEW_ONLY_LAYERS = MIRROR_VIEW_LAYER | CAMERA_VIEW_LAYER | PORTAL_VIEW_LAYER | PROBE_VIEW_LAYER;

    public const int PUBLIC_RENDER_MASK = ~(PRIVATE_LAYER | TEMP_LAYER | HIDDEN_LAYER | OVERLAY_LAYER | EYES_ONLY_LAYER | VIEW_ONLY_LAYERS);
    public const int PRIVATE_RENDER_MASK = ~(TEMP_LAYER | HIDDEN_LAYER | OVERLAY_LAYER | EYES_ONLY_LAYER | VIEW_ONLY_LAYERS);

    // mirror or portal capture mask before the hiding group bits are settled for it
    public static uint CaptureMask(bool portal) => unchecked((uint)(PUBLIC_RENDER_MASK & ~FREECAM_INDICATOR_LAYER & ~MIRROR_LAYER))
        | (uint)(portal ? PORTAL_VIEW_LAYER : MIRROR_VIEW_LAYER);

    public static uint OnlyIn(Lumora.Core.Components.Avatar.ViewContext context) => context switch
    {
        Lumora.Core.Components.Avatar.ViewContext.UserView or Lumora.Core.Components.Avatar.ViewContext.ExternalView => (uint)EYES_ONLY_LAYER,
        Lumora.Core.Components.Avatar.ViewContext.Mirror => (uint)MIRROR_VIEW_LAYER,
        Lumora.Core.Components.Avatar.ViewContext.Portal => (uint)PORTAL_VIEW_LAYER,
        Lumora.Core.Components.Avatar.ViewContext.Camera => (uint)CAMERA_VIEW_LAYER,
        _ => 0u,
    };

    // the most the eyes ever draw, before CameraHiding takes its groups out
    public const uint EYES_MASK = ~(uint)(HIDDEN_LAYER | OVERLAY_LAYER | FREECAM_INDICATOR_LAYER | LOCAL_HEAD_LAYER
        | OWN_NAMEPLATE_LAYER | VIEW_ONLY_LAYERS);

    private const uint PROBE_MASK = unchecked((uint)(PUBLIC_RENDER_MASK & ~FREECAM_INDICATOR_LAYER & ~MIRROR_LAYER)) | PROBE_VIEW_LAYER;

    // indexed eyes, mirror, portal, camera, probe
    private static readonly uint[] KindSees =
    {
        EYES_MASK,
        CaptureMask(false),
        CaptureMask(true),
        unchecked((uint)PUBLIC_RENDER_MASK) | CAMERA_VIEW_LAYER,
        PROBE_MASK,
    };

    private static readonly uint[] KindOnly =
    {
        EYES_ONLY_LAYER, MIRROR_VIEW_LAYER, PORTAL_VIEW_LAYER, CAMERA_VIEW_LAYER, PROBE_VIEW_LAYER,
    };

    private static int KindOf(Lumora.Core.Components.Avatar.ViewContext context) => context switch
    {
        Lumora.Core.Components.Avatar.ViewContext.UserView or Lumora.Core.Components.Avatar.ViewContext.ExternalView => 0,
        Lumora.Core.Components.Avatar.ViewContext.Mirror => 1,
        Lumora.Core.Components.Avatar.ViewContext.Portal => 2,
        Lumora.Core.Components.Avatar.ViewContext.Camera => 3,
        _ => -1,
    };

    public static uint OtherViewsSee => KindSees[1] | KindSees[2] | KindSees[3] | KindSees[4];

    // an instance on none of these looks the same in that context either way
    public static uint SeenIn(Lumora.Core.Components.Avatar.ViewContext context)
        => KindOf(context) is var kind and >= 0 ? KindSees[kind] : ~0u;

    // layers an original that had `before` gets while a context shows its copy, the own band of every other view kind
    // that drew it
    // when all of them did, the head band the zero scale hide uses. every view but the eyes draws it and the eye
    // shadow copies and shadow budget already handle it
    public static uint NotIn(Lumora.Core.Components.Avatar.ViewContext context, uint before)
    {
        int own = KindOf(context);
        if (own < 0)
            return 0u;
        uint bands = 0u;
        bool allOthers = true;
        for (int kind = 0; kind < KindSees.Length; kind++)
        {
            if (kind == own)
                continue;
            if ((before & KindSees[kind]) != 0)
                bands |= KindOnly[kind];
            else
                allOthers = false;
        }
        return own == 0 && allOthers ? (uint)LOCAL_HEAD_LAYER : bands;
    }

    // shadow-only stand-ins of moving objects, MovingShadowCasters, one copy per band, each shadowed light takes one
    // band via ShadowBudget
    // every camera draws both bands, the stand-ins only ever show as shadows
    public const int SHADOW_BAND_0 = 1 << 11;
    public const int SHADOW_BAND_1 = 1 << 12;
    public const int SHADOW_BANDS = SHADOW_BAND_0 | SHADOW_BAND_1;

    // bits 5..10 and 24..31 belong to CameraHiding, eyes drop them, other views get the mask from WithoutFilmedAlone
    public static uint FilmedAloneBits => CameraHiding.EyesSkip;

    // a camera starting from godots twenty bit default gets the hiding bits above twenty too, see CameraHiding
    public static uint WithHidingBits(uint mask) => CameraHiding.Widen(mask);

    // for views with no lists of their own, mirrors and probes
    public static uint WithoutFilmedAlone(uint mask) => CameraHiding.ViewMask(mask);

    public static void SetHierarchyLayer(List<Slot> slots, int layer, Dictionary<Node3D, int> previous)
    {
        var nodes = new List<Node3D>();
        GodotHelper.ConvertSlots(slots, nodes);
        SetHierarchyLayer(nodes, layer, previous);
    }

    public static void SetHierarchyLayer(List<Node3D> nodes, int layer, Dictionary<Node3D, int> previous)
    {
        if (nodes == null)
            return;

        foreach (var node in nodes)
        {
            if (node != null && GodotObject.IsInstanceValid(node))
            {
                SetHierarchyLayer(node, layer, previous);
            }
        }
    }

    public static void RestoreHierarchyLayer(List<Node3D> nodes, Dictionary<Node3D, int> previous)
    {
        if (nodes == null)
            return;

        foreach (var node in nodes)
        {
            if (node != null && GodotObject.IsInstanceValid(node))
            {
                RestoreHierarchyLayer(node, previous);
            }
        }
    }

    public static uint ForWorld(Lumora.Core.World? world, uint layers)
    {
        if (world == null || world.Focus != Lumora.Core.World.WorldFocus.PrivateOverlay)
            return layers;
        return (layers & unchecked((uint)PRIVATE_RENDER_MASK)) == 0 ? layers : (uint)PRIVATE_LAYER;
    }

    // every node under a world that went private, via ForWorld. old layers are kept so they can be restored if it
    // stops being private
    public static void MakePrivate(Node3D root, Lumora.Core.World world, Dictionary<Node3D, int> previous)
    {
        if (root is VisualInstance3D visual)
        {
            uint layers = ForWorld(world, visual.Layers);
            if (layers != visual.Layers)
            {
                if (!previous.ContainsKey(root))
                    previous.Add(root, (int)visual.Layers);
                visual.Layers = layers;
            }
        }

        foreach (Node child in root.GetChildren())
        {
            if (child is Node3D child3D)
                MakePrivate(child3D, world, previous);
        }
    }

    public static void SetHierarchyLayer(Node3D root, int layer, Dictionary<Node3D, int> previous)
    {
        if (root is VisualInstance3D visual && visual.Layers != (uint)layer && !Hooks.EyeViewShadows.IsCopy(visual)
            && !Hooks.ViewPoseCopies.IsCopy(visual))
        {
            if (!previous.ContainsKey(root))
            {
                previous.Add(root, (int)visual.Layers);
            }
            visual.Layers = (uint)layer;
        }

        foreach (Node child in root.GetChildren())
        {
            if (child is Node3D child3D)
            {
                SetHierarchyLayer(child3D, layer, previous);
            }
        }
    }

    public static void RestoreHierarchyLayer(Node3D root, Dictionary<Node3D, int> previous)
    {
        if (root is VisualInstance3D visual && previous.TryGetValue(root, out int previousLayer))
        {
            visual.Layers = (uint)previousLayer;
        }

        foreach (Node child in root.GetChildren())
        {
            if (child is Node3D child3D)
            {
                RestoreHierarchyLayer(child3D, previous);
            }
        }
    }

    public static void RestoreLayers(Dictionary<Node3D, int> previous)
    {
        foreach (var pair in previous)
        {
            if (pair.Key != null && GodotObject.IsInstanceValid(pair.Key) && pair.Key is VisualInstance3D visual)
            {
                visual.Layers = (uint)pair.Value;
            }
        }
    }
}

