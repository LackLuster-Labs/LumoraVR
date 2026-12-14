// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;

namespace Lumora.Godot.Hooks;

[ImplementableHook(typeof(LodGroup))]
public sealed class LodGroupHook : ComponentHook<LodGroup>
{
    private readonly HashSet<ILodRangeTarget> _applied = new();
    private readonly HashSet<ILodRangeTarget> _current = new();
    private readonly List<Component> _scratch = new();
    private bool _subscribed;

    public static IHook<LodGroup> Constructor() => new LodGroupHook();

    protected override bool ReadsNodePose => false;

    public override void Initialize()
    {
        base.Initialize();
        Owner.BandsInvalidated += OnBandsInvalidated;
        _subscribed = true;
        ApplyChanges();
    }

    // GROUPS SWITCHING BY SCREEN HEIGHT
    // the bands are distances worked out from this machines view height so a changed lens like desktop fov or a
    // headset going on moves them all. checked a few times a second, groups only told on a change -xlinka
    private const int LensFrames = 15;
    private const float LensTolerance = 0.01f;
    private static readonly List<LodGroupHook> ByScreen = new();
    private static bool _watchingLens;
    private static int _lensIn;
    private int _measureRetries = 240;

    private static void WatchLens()
    {
        if (_watchingLens || global::Godot.Engine.GetMainLoop() is not SceneTree tree)
            return;
        _watchingLens = true;
        tree.ProcessFrame += LookAtLens;
    }

    private static void LookAtLens()
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("LodGroupHook.LookAtLens");
        if (ByScreen.Count == 0 || --_lensIn > 0)
            return;
        _lensIn = LensFrames;
        float tan = ViewTanHalfHeight();
        if (!(tan > 0f) || System.Math.Abs(tan - LodGroup.ViewTanHalfHeight) <= LensTolerance * LodGroup.ViewTanHalfHeight)
            return;
        LodGroup.ViewTanHalfHeight = tan;
        foreach (var hook in ByScreen.ToArray())
        {
            if (hook.Owner is { IsDestroyed: false } owner)
                owner.MarkChangeDirty();
        }
    }

    // tan of half the eyes view height, the headsets own projection when ones on, else the viewer cameras
    internal static float ViewTanHalfHeight()
    {
        var camera = Helpers.RenderHelper.ViewerCamera?.Invoke();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            camera = (global::Godot.Engine.GetMainLoop() as SceneTree)?.Root?.GetCamera3D();
        if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
            return 0f;
        Projection projection;
        var xr = XRServer.PrimaryInterface;
        if (camera is XRCamera3D && xr != null && xr.IsInitialized() && camera.GetViewport() is { UseXR: true })
        {
            var size = xr.GetRenderTargetSize();
            projection = xr.GetProjectionForView(0, size.Y > 0f ? size.X / size.Y : 1f, camera.Near, camera.Far);
        }
        else
        {
            if (camera.Projection != Camera3D.ProjectionType.Perspective)
                return 0f;
            projection = camera.GetCameraProjection();
        }
        float yy = projection.Y.Y;
        return yy > 1e-4f && float.IsFinite(yy) ? 1f / yy : 0f;
    }

    public override void ApplyChanges()
    {
        _current.Clear();

        bool enabled = Owner.Enabled && Owner.Slot != null && Owner.Slot.IsActive;
        float fade = Owner.ScaledCrossfade;

        bool byScreen = Owner.SwitchBy.Value == LodSwitch.ScreenHeight;
        if (byScreen != ByScreen.Contains(this))
        {
            if (byScreen)
            {
                ByScreen.Add(this);
                WatchLens();
                if (ViewTanHalfHeight() is var tan and > 0f)
                    LodGroup.ViewTanHalfHeight = tan;
            }
            else
            {
                ByScreen.Remove(this);
            }
        }
        if (byScreen && Owner.Size.Value <= 0f)
        {
            Owner.MeasuredSize = MeasureNearest();
            // a mesh still loading measures nothing yet, keep retrying a while since its arrival dirties nothing here
            if (Owner.MeasuredSize <= 0f && _measureRetries-- > 0)
                Owner.MarkChangeDirty();
        }

        for (int i = 0; i < Owner.Levels.Count; i++)
        {
            var (begin, end) = Owner.BandFor(i);

            // the nearest level has no inner edge to fade across, and fading the outer edge of an unbounded last
            // level fades it out at no particular distance
            var range = enabled
                ? new LodVisibilityRange(
                    begin,
                    begin > 0f ? fade : 0f,
                    end,
                    end > 0f ? fade : 0f,
                    fade > 0f)
                : LodVisibilityRange.Unbounded;

            foreach (var target in TargetsOf(Owner.Levels[i]))
            {
                target.SetLodVisibilityRange(in range);
                _current.Add(target);
            }
        }

        ReleaseDropped();
    }

    // world metres, largest measurable renderer of the nearest level, 0 when none can be measured
    private float MeasureNearest()
    {
        float largest = 0f;
        for (int i = 0; i < Owner.Levels.Count && largest <= 0f; i++)
        {
            foreach (var target in TargetsOf(Owner.Levels[i]))
            {
                if (target.TryGetLargestDimension(out float size) && size > largest)
                    largest = size;
            }
        }
        return largest;
    }

    private IEnumerable<ILodRangeTarget> TargetsOf(LodLevel level)
    {
        foreach (var root in level.Renderers)
        {
            if (root == null || root.IsDestroyed)
                continue;

            _scratch.Clear();
            Lumora.Core.OwnParts.Components(root, _scratch);
            foreach (var component in _scratch)
            {
                if (component == null || component.IsDestroyed)
                    continue;
                if (component is IImplementable implementable && implementable.Hook is ILodRangeTarget target)
                    yield return target;
            }
        }
    }

    private void ReleaseDropped()
    {
        if (_applied.Count > 0)
        {
            foreach (var target in _applied)
            {
                if (!_current.Contains(target))
                    target.SetLodVisibilityRange(LodVisibilityRange.Unbounded);
            }
        }

        _applied.Clear();
        foreach (var target in _current)
            _applied.Add(target);
    }

    private void OnBandsInvalidated()
    {
        // mark dirty instead of applying inline, this comes from a structure or transform event and the hook contract
        // is ApplyChanges runs on the drain with a consistent snapshot of the component
        if (Owner is { IsDestroyed: false })
            Owner.MarkChangeDirty();
    }

    public override void Destroy(bool destroyingWorld)
    {
        ByScreen.Remove(this);
        if (_subscribed && Owner != null)
        {
            Owner.BandsInvalidated -= OnBandsInvalidated;
            _subscribed = false;
        }

        if (!destroyingWorld)
        {
            foreach (var target in _applied)
                target.SetLodVisibilityRange(LodVisibilityRange.Unbounded);
        }
        _applied.Clear();
        _current.Clear();

        base.Destroy(destroyingWorld);
    }
}
