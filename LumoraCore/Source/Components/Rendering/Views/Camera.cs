// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering")]
public class Camera : ImplementableComponent
{
    [Group("Projection")]
    public readonly Sync<ProjectionType> Projection = new();

    // degrees, Perspective only
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FieldOfView = new();

    // full height in world units, slot units with ScaleWithSlot, Orthographic only
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OrthographicSize = new();

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> NearClip = new();

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> FarClip = new();

    // ortho size and both clip planes are in the slot's scaled units, not metres
    // a camera built into an object frames the same part of it at any scale
    public readonly Sync<bool> ScaleWithSlot = new();

    [Group("Clear")]
    public readonly Sync<ClearMode> Clear = new();

    // used when Clear = Color
    public readonly Sync<color> BackgroundColor = new();

    // null = renders nothing
    [Group("Output")]
    public readonly AssetRef<RenderTexture> TargetTexture = new();

    // layer bitmask, -1 = everything. layers 1-5 are fixed (public, private, temp, hidden, overlay), the rest are free
    public readonly Sync<int> CullingMask = new();

    // the part of the texture this camera draws into, 0..1 from the bottom left. cameras can share one texture,
    // lowest Depth draws first and the rest draw over it in their own part. defaults keep old saves unchanged
    public readonly Sync<Rect> Viewport = new(Rect.UnitRect);

    public readonly Sync<float> Depth = new();

    [Group("Rendering")]
    // off drops point and spot shadows for this view only. the suns shadow is a light setting not a viewport one and
    // cant be switched per camera, annoyingly, so directional shadows still show -xlinka
    public readonly Sync<bool> RenderShadows = new();

    public readonly Sync<bool> UseOcclusionCulling = new();

    public readonly Sync<bool> AllowMSAA = new();

    public readonly Sync<bool> RenderPostProcessing = new();

    // off = no SSR in this camera, whatever the post settings say
    public readonly Sync<bool> ScreenSpaceReflections = new(true);

    public readonly Sync<bool> WearerView = new();

    [OldName("RenderPrivateUI")]
    public readonly Sync<bool> ShowPrivateUI = new();

    // studio rig for this camera only, soft key over the lens left shoulder, rim behind, dim fill all round, on top
    // of the world lights
    // for shooting one object that might sit in the dark
    public readonly Sync<bool> StudioLight = new();

    // empty = everything the culling mask allows, listed = only these subtrees, this camera only
    [Group("Selective Rendering")]
    public readonly SyncRefList<Slot> SelectiveRender;

    // hidden from this camera only, any number of cameras can exclude the same object
    // with a selective list too, it gets cut from what that list renders
    public readonly SyncRefList<Slot> ExcludeRender;

    // lens rotation relative to the slot. identity looks down the slot's -Z
    // content cameras aimed along +Z get a half turn here, not a turned slot
    public readonly Sync<floatQ> RotationOffset = new();

    // slot rotation then RotationOffset
    public floatQ ViewRotation
    {
        get
        {
            var q = RotationOffset.Value;
            var slot = Slot?.GlobalRotation ?? floatQ.Identity;
            return q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f ? slot : slot * q.Normalized;
        }
    }

    public Camera()
    {
        SelectiveRender = new SyncRefList<Slot>(this);
        ExcludeRender = new SyncRefList<Slot>(this);
        // a list edit applies at once, emptied the timer below stops and nothing would ever take it back -xlinka
        SelectiveRender.OnChanged += _ => ListsChanged();
        ExcludeRender.OnChanged += _ => ListsChanged();
    }

    private void ListsChanged()
    {
        if (!IsDestroyed && TargetTexture.Target != null)
            MarkChangeDirty();
    }

    public override void OnInit()
    {
        base.OnInit();

        FieldOfView.Value        = 60f;
        OrthographicSize.Value   = 5f;
        NearClip.Value           = 0.05f;
        // 1 km clips the far side of big worlds out of mirrors and camera feeds
        FarClip.Value            = 4096f;
        BackgroundColor.Value    = new color(0.2f, 0.2f, 0.2f, 1f);
        CullingMask.Value        = -1;
        RenderShadows.Value      = true;
        UseOcclusionCulling.Value = true;
        AllowMSAA.Value          = true;
        RenderPostProcessing.Value = true;
        RotationOffset.Value     = floatQ.Identity;
    }

    // 0 with no render target, the gizmo uses its own display aspect then
    public float AspectRatio
    {
        get
        {
            var target = TargetTexture.Target?.Asset;
            if (target != null && target.RenderHeight > 0)
                return (float)target.RenderWidth / target.RenderHeight;

            return 0f;
        }
    }

    public bool IsRenderTexture => TargetTexture.Target != null;

    // multiplier on lens size and clip planes, mean of the slots three scale axes with ScaleWithSlot, else 1
    public float LensScale
    {
        get
        {
            if (!ScaleWithSlot.Value || Slot == null)
                return 1f;
            var scale = Slot.GlobalScale;
            float mean = (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f;
            return float.IsFinite(mean) ? MathF.Max(mean, 1e-5f) : 1f;
        }
    }

    // slot moves dont dirty its components, without this a camera on a moving mount films one frame and stops, for
    // fucks sake -xlinka
    private float3 _lastPosition;
    private floatQ _lastRotation;
    private float _lastLens;
    private Slot? _watched;
    private Action<Slot>? _moved;
    private bool _hasLastTransform;
    private float _layerRescanTimer;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (TargetTexture.Target == null)
            return;

        var slot = Slot;
        if (slot == null)
            return;

        // check below misses moves later in the update order like a route or an anchor, so the picture holds one
        // frame and jumps two -xlinka
        if (!ReferenceEquals(_watched, slot))
        {
            if (_watched != null && _moved != null)
                _watched.WorldTransformChanged -= _moved;
            _watched = slot;
            slot.WorldTransformChanged += _moved ??= _ =>
            {
                if (!IsDestroyed && TargetTexture.Target != null)
                    MarkChangeDirty();
            };
        }

        // a listed slot whose node the platform builds later fires no event, and a still camera never rescans,
        // so the hook polls on a timer. ugly as hell but nothing else catches it -xlinka
        if (SelectiveRender.Count > 0 || ExcludeRender.Count > 0)
        {
            _layerRescanTimer += delta;
            if (_layerRescanTimer >= 0.5f)
            {
                _layerRescanTimer = 0f;
                MarkChangeDirty();
                return;
            }
        }

        float3 position = slot.GlobalPosition;
        floatQ rotation = slot.GlobalRotation;
        float lens = LensScale;

        if (_hasLastTransform && position == _lastPosition && rotation == _lastRotation && lens == _lastLens)
            return;

        _lastPosition = position;
        _lastRotation = rotation;
        _lastLens = lens;
        _hasLastTransform = true;
        MarkChangeDirty();
    }

    public override void OnDestroy()
    {
        if (_watched != null && _moved != null)
            _watched.WorldTransformChanged -= _moved;
        _watched = null;
        base.OnDestroy();
    }
}
