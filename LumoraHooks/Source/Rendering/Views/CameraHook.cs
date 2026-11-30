// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Godot.Helpers;

namespace Lumora.Godot.Hooks;

// Keep Camera3D out of the main scene tree to avoid taking over the local view. No target texture means no rendering. - xlinka
[ImplementableHook(typeof(Camera))]
public class CameraHook : ComponentHook<Camera>
{
    // camera is placed from the slot's own transform, nothing hangs under the node
    protected override bool ReadsNodePose => false;

    private RenderTexture? _boundTexture;
    private int _hiding = -1;
    private bool _warned;
    private bool _alone;
    private readonly List<Node3D> _solo = new();
    private readonly List<Node3D> _leftOut = new();

    // slot in CameraHiding, -1 while it has no lists
    internal int HidingIndex => _hiding;

    public override void ApplyChanges()
    {
        var target = Owner.TargetTexture.Target?.Asset;

        if (target != _boundTexture)
        {
            ReleaseTexture();
            _boundTexture = target;
        }

        if (target == null)
        {
            LeaveHiding();
            return;
        }

        UpdateHiding();
        // every camera filming one texture is a part of its picture and the texture decides the draw order
        if (target.Hook is RenderTextureHook textureHook)
            textureHook.SetPart(Owner, BuildParameters());
        else
            Owner.MarkChangeDirty();
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
            ReleaseTexture();
        LeaveHiding();

        base.Destroy(destroyingWorld);
    }

    private RenderCameraParameters BuildParameters()
    {
        var slot = Owner.Slot;
        float lens = Owner.LensScale;
        return new RenderCameraParameters
        {
            Perspective = Owner.Projection.Value != ProjectionType.Orthographic,
            FieldOfView = Owner.FieldOfView.Value,
            OrthographicSize = Owner.OrthographicSize.Value * lens,
            NearClip = Owner.NearClip.Value * lens,
            FarClip = Owner.FarClip.Value * lens,
            Position = slot.GlobalPosition,
            Rotation = Owner.ViewRotation,
            CullMask = _alone ? 0 : BandMask(),
            Clear = Owner.Clear.Value,
            BackgroundColor = Owner.BackgroundColor.Value,
            RenderShadows = Owner.RenderShadows.Value,
            OcclusionCulling = Owner.UseOcclusionCulling.Value,
            Msaa = Owner.AllowMSAA.Value,
            PostProcessing = Owner.RenderPostProcessing.Value,
            WearerView = Owner.WearerView.Value,
            StudioLight = Owner.StudioLight.Value,
            Viewport = Owner.Viewport.Value,
            Depth = Owner.Depth.Value,
            ScreenSpaceReflections = Owner.ScreenSpaceReflections.Value,
        };
    }

    // mask never shows private bands, a camera filming into a shared texture must not pick up private UI
    // eyes-only band, the wearers headless twin, is out of PUBLIC_RENDER_MASK too cos a mirror has to show the head
    // a camera filming only its lists starts from nothing and takes just its own group bits, see RenderTextureHook
    // the camera band carries what view overrides show only to cameras, filming as the wearer means the eyes view -xlinka
    private int BandMask()
    {
        int wanted = Owner.CullingMask.Value;
        int mask = wanted & (Owner.RenderPrivateUI.Value ? RenderHelper.PRIVATE_RENDER_MASK : RenderHelper.PUBLIC_RENDER_MASK);
        if (!Owner.WearerView.Value && (wanted & RenderHelper.CAMERA_VIEW_LAYER) != 0)
            mask |= RenderHelper.CAMERA_VIEW_LAYER;
        return mask;
    }

    private void UpdateHiding()
    {
        _alone = HasAny(Owner.SelectiveRender);
        if (!_alone && !HasAny(Owner.ExcludeRender))
        {
            LeaveHiding();
            return;
        }
        CollectRoots(Owner.SelectiveRender, _solo);
        CollectRoots(Owner.ExcludeRender, _leftOut);

        if (_hiding < 0)
        {
            _hiding = CameraHiding.Join();
            if (_hiding < 0)
            {
                if (!_warned)
                {
                    _warned = true;
                    Lumora.Core.Logging.Logger.Warn($"Camera '{Owner.Slot.SlotName.Value}': {CameraHiding.MaxCameras} cameras already keep lists; this one films everything.");
                }
                _alone = false;
                return;
            }
        }

        CameraHiding.Set(_hiding, _alone, _solo, _leftOut, unchecked((uint)BandMask()));
    }

    private void LeaveHiding()
    {
        if (_hiding < 0)
            return;
        CameraHiding.Leave(_hiding);
        _hiding = -1;
        _alone = false;
        _solo.Clear();
        _leftOut.Clear();
    }

    private void ReleaseTexture()
    {
        (_boundTexture?.Hook as RenderTextureHook)?.SetPart(Owner, null);
        _boundTexture = null;
    }

    private static bool HasAny(SyncRefList<Slot> list)
    {
        foreach (var slot in list)
        {
            if (slot != null)
                return true;
        }
        return false;
    }

    private static void CollectRoots(SyncRefList<Slot> list, List<Node3D> into)
    {
        into.Clear();
        foreach (var slot in list)
        {
            if (slot?.Hook is not SlotHook hook)
                continue;
            var node = hook.GeneratedNode3D;
            if (node != null && GodotObject.IsInstanceValid(node))
                into.Add(node);
        }
    }
}
