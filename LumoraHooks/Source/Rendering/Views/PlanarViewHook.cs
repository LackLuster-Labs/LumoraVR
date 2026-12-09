// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Godot.Helpers;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// rectangular mirrors use a glass-aligned off-axis frustum per eye and surface UVs, through the part of the glass
// that eye sees. generic PlanarView surfaces keep screen projection, cut to the part of the screen the surface covers,
// with a square near plane at the nearest glass. reflection_window tells the material which part a capture holds
[ImplementableHook(typeof(PlanarView), typeof(Lumora.Core.Components.Mirror))]
public sealed partial class PlanarViewHook : ComponentHook<PlanarView>, IViewCapture
{
    private const int MaxViews = 2;
    private const int MinSide = 16;
    // surface is pulled this far toward the capture camera so geometry resting on the glass reflects whole, not cut
    // where it touches
    private const float ClipSlack = 0.0005f;
    private const int ShadowAtlas = 1024;
    // rect mirror capture follows the glass on-screen size, this much finer than the pixels it covers, in steps of
    // this, never under the floor
    private const float MirrorOversample = 1.25f;
    private const int MirrorStep = 128;
    private const int MirrorFloor = 256;
    private const int MirrorFirstPicture = 512;
    // a capture cut to what an eye sees keeps this much extra view on each side, a share of its half size, for a head
    // that turns before the frame is shown
    // resized in these steps, grown with room to spare and kept till it needs under ViewShrink of itself
    private const float ViewMargin = 0.08f;
    private const int ViewStep = 64;
    private const float ViewGrow = 1.1f;
    private const float ViewShrink = 0.7f;
    private const int ScreenFloor = 128;
    private const float ViewScreens = 4f;
    private static readonly StringName WindowName = "reflection_window";
    private static readonly StringName WindowRightName = "reflection_window_right";
    private static readonly StringName ProjectiveName = "reflection_projective";
    private static readonly StringName[] LensNames =
    {
        "reflection_lens_x", "reflection_lens_y", "reflection_lens_w",
        "reflection_lens_right_x", "reflection_lens_right_y", "reflection_lens_right_w",
    };
    private readonly CaptureHold[] _holds = new CaptureHold[MaxViews];
    private readonly bool[] _everRendered = new bool[MaxViews];
    private readonly Vector4[] _windows = { MirrorCaptureMath.WholeTexture, MirrorCaptureMath.WholeTexture };
    private Rid _windowedInstance;
    private Vector4 _shownLeft, _shownRight;
    // each eye's capture lens as world to clip rows x, y and w, what the material puts the glass point through
    private readonly Vector4[] _lenses = new Vector4[MaxViews * 3];
    private readonly Vector4[] _shownLenses = new Vector4[MaxViews * 3];
    private bool _shownProjective;
    private Rid _lensedInstance;

    private PortalProcessNode _processNode = null!;
    private readonly SubViewport?[] _viewports = new SubViewport?[MaxViews];
    private readonly Camera3D?[] _cameras = new Camera3D?[MaxViews];
    // one projection array per capture, handed to the renderer every frame. a godot array made per call is a fucking
    // finalizer job per eye per frame
    private readonly global::Godot.Collections.Array<Projection>?[] _projections = new global::Godot.Collections.Array<Projection>?[MaxViews];
    private static readonly global::Godot.Collections.Array<Transform3D> NoOffset = new() { Transform3D.Identity };
    private static readonly List<SubViewport> _liveViewports = new();
    private static readonly object _liveViewportLock = new();
    public static void CollectLiveViewports(List<SubViewport> into)
    {
        lock (_liveViewportLock)
        {
            for (int i = _liveViewports.Count - 1; i >= 0; i--)
            {
                var viewport = _liveViewports[i];
                if (viewport == null || !GodotObject.IsInstanceValid(viewport))
                {
                    _liveViewports.RemoveAt(i);
                    continue;
                }
                into.Add(viewport);
            }
        }
    }
    private RenderTextureHook? _boundTexture;
    private global::Godot.Environment? _clearEnvironment;
    private int _publishedViews = -1;
    private bool _parked = true;
    private bool _loggedNoViewer;
    private Lumora.Core.Assets.RenderTexture? _boundAsset;
    private Texture2D? _offTexture;
    private global::Godot.Environment? _sourceEnvironment;
    private global::Godot.Environment? _captureEnvironment;
    private bool _environmentDirty = true;
    private bool _usersOnlyEnvironment;
    private MirrorCaptureScene? _captureScene;
    private readonly List<User> _captureUsers = new();
    private readonly List<Node3D> _captureUserRoots = new();

    public override void Initialize()
    {
        base.Initialize();
        _processNode = new PortalProcessNode(this) { Name = "PlanarView" };
        attachedNode.AddChild(_processNode);
        TextureViewers.Watch(this, true);
    }

    // what each eye's capture drew last, so a screen seen only in this mirror keeps its camera filming
    private readonly Transform3D[] _drawnFrom = new Transform3D[MaxViews];
    private readonly Projection[] _drawnWith = new Projection[MaxViews];
    private readonly float[] _drawnFar = new float[MaxViews];
    private readonly bool[] _drawing = new bool[MaxViews];

    int IViewCapture.Depth => 0;

    float IViewCapture.Share(in Vector3 centre, float radius, uint layers, object? asker)
    {
        if (ReferenceEquals(asker, _boundTexture))
            return 0f;
        float best = 0f;
        for (int v = 0; v < MaxViews; v++)
        {
            var camera = _cameras[v];
            if (!_drawing[v] || camera == null || !GodotObject.IsInstanceValid(camera) || (camera.CullMask & layers) == 0)
                continue;
            best = Mathf.Max(best, TextureViewers.ShareIn(_drawnFrom[v], _drawnWith[v], _drawnFar[v], centre, radius));
        }
        return best;
    }

    // each eyes capture as drawn last, from the reflected or carried eye through its own projection
    void IViewCapture.AddStreamViews(List<TextureStreamView> into)
    {
        for (int v = 0; v < MaxViews; v++)
        {
            var viewport = _viewports[v];
            if (!_drawing[v] || viewport == null || !GodotObject.IsInstanceValid(viewport))
                continue;
            TextureStreaming.AddView(into, _drawnFrom[v].Origin, _drawnWith[v], viewport.Size.Y);
        }
    }

    float IViewCapture.GlassPixels(in Transform3D glass, Vector2 size, uint layers, object? asker)
    {
        if (ReferenceEquals(asker, this))
            return 0f;
        float most = 0f;
        for (int v = 0; v < MaxViews; v++)
        {
            var camera = _cameras[v];
            var viewport = _viewports[v];
            if (!_drawing[v] || camera == null || !GodotObject.IsInstanceValid(camera) || viewport == null
                || !GodotObject.IsInstanceValid(viewport) || (camera.CullMask & layers) == 0)
                continue;
            most = Mathf.Max(most, MirrorCaptureMath.GlassPixels(_drawnFrom[v], _drawnWith[v], glass, size,
                new Vector2(viewport.Size.X, viewport.Size.Y), 0f, out _));
        }
        return most;
    }

    // everything here is per frame, a changed member is picked up next tick
    public override void ApplyChanges() { }

    public override void Destroy(bool destroyingWorld)
    {
        TextureViewers.Watch(this, false);
        // viewports live outside the owning world, so world teardown must free them too
        {
            ReleaseTexture();
            for (int i = 0; i < MaxViews; i++)
            {
                var viewport = _viewports[i];
                if (viewport != null && GodotObject.IsInstanceValid(viewport))
                    viewport.QueueFree();
                _viewports[i] = null;
                _cameras[i] = null;
                _projections[i] = null;
            }
            _clearEnvironment?.Dispose();
            _clearEnvironment = null;
            if (_sourceEnvironment != null && GodotObject.IsInstanceValid(_sourceEnvironment))
                _sourceEnvironment.Changed -= EnvironmentChanged;
            _sourceEnvironment = null;
            _captureEnvironment?.Dispose();
            _captureEnvironment = null;
            _offTexture?.Dispose();
            _offTexture = null;
            _captureScene?.Dispose();
            _captureScene = null;
            if (_processNode != null && GodotObject.IsInstanceValid(_processNode))
                _processNode.QueueFree();
        }
        _processNode = null!;
        base.Destroy(destroyingWorld);
    }

    internal void Tick()
    {
        var owner = Owner;
        if (owner == null || owner.IsDestroyed || owner.Slot == null)
        {
            Park();
            return;
        }

        var textureHook = owner.ViewTexture.Target?.Asset?.Hook as RenderTextureHook;
        if (!ReferenceEquals(textureHook, _boundTexture))
        {
            ReleaseTexture();
            _boundTexture = textureHook;
            _boundAsset = owner.ViewTexture.Target?.Asset;
            _publishedViews = -1;
            _parked = false;
        }

        if (!owner.Enabled || !owner.LocalRenderingEnabled || textureHook == null || !owner.Slot.IsActive
            || !owner.World.IsFocused)
        {
            Park();
            return;
        }

        var viewer = RenderHelper.ViewerCamera?.Invoke() ?? _processNode.GetViewport()?.GetCamera3D();
        if (viewer == null || !GodotObject.IsInstanceValid(viewer) || !viewer.IsInsideTree())
        {
            if (!_loggedNoViewer)
            {
                _loggedNoViewer = true;
                LumoraLogger.Warn($"PlanarView '{owner.Slot.SlotName.Value}': no viewer camera to render from.");
            }
            Park();
            return;
        }
        var viewerViewport = viewer.GetViewport();
        if (viewerViewport == null)
        {
            Park();
            return;
        }

        // plane off the node this hook owns, current for this frame whatever moved the slot
        var portalXf = attachedNode.GlobalTransform;
        if (portalXf.Basis.Determinant() == 0f)
        {
            Park();
            return;
        }
        var localNormal = owner.SurfaceNormal.Value;
        if (localNormal.LengthSquared < 1e-8f)
            localNormal = Lumora.Core.Math.float3.Backward;
        var planeNormal = (portalXf.Basis.Inverse().Transposed()
            * new Vector3(localNormal.x, localNormal.y, localNormal.z)).Normalized();
        var planePos = portalXf.Origin + planeNormal * owner.SurfaceOffset.Value;
        var glassPos = planePos;

        bool portal = owner.Kind.Value == PlanarView.ViewKind.Portal;
        bool rectangularMirror = !portal && owner is Lumora.Core.Components.Mirror;
        var portalMap = Transform3D.Identity;
        if (portal)
        {
            var target = owner.Destination.Target;
            if (target == null || target.IsDestroyed)
            {
                Park();
                return;
            }
            var tp = target.GlobalPosition;
            var tr = target.GlobalRotation;
            var targetXf = new Transform3D(new Basis(new Quaternion(tr.x, tr.y, tr.z, tr.w)), new Vector3(tp.x, tp.y, tp.z));
            var here = new Transform3D(portalXf.Basis.Orthonormalized(), portalXf.Origin);
            portalMap = targetXf * here.AffineInverse();
            // portal clip plane is the far end: anything between the mapped camera and the target surface is behind
            // the target, not in the picture
            planeNormal = (targetXf.Basis * new Vector3(localNormal.x, localNormal.y, localNormal.z)).Normalized();
            planePos = targetXf.Origin + planeNormal * owner.SurfaceOffset.Value;
        }

        var viewerPos = viewer.GlobalTransform.Origin;
        if (owner.ActivationDistance.Value > 0f
            && viewerPos.DistanceTo(portal ? glassPos : planePos) > owner.ActivationDistance.Value)
        {
            Park();
            return;
        }
        // package mirrors have the normal either way round, bloody hell, default out of the glass, canvas one into
        // the wall
        // own Mirror is one-sided and keeps the cut below
        if (!portal && !rectangularMirror && (viewerPos - planePos).Dot(planeNormal) <= 0f)
        {
            planeNormal = -planeNormal;
            planePos = portalXf.Origin + planeNormal * owner.SurfaceOffset.Value;
            glassPos = planePos;
        }
        if (!portal && (viewerPos - planePos).Dot(planeNormal) <= 0f)
        {
            // nothing to reflect behind the glass, so nothing to pay for
            Park();
            return;
        }

        var host = WorldManagerHook.Instance?.Root;
        if (host == null || !GodotObject.IsInstanceValid(host))
        {
            Park();
            return;
        }

        var xr = XRServer.PrimaryInterface;
        bool stereo = viewerViewport.UseXR && xr != null && xr.IsInitialized() && xr.GetViewCount() >= 2;
        int views = stereo ? 2 : 1;

        // match XRCamera3D's tracker and camera transform, recentering and user scale included
        // the deprecated GetTransformForView rebuilds a different head pose on newer XR drivers, cheers
        var viewerSize = ViewerPixels(viewerViewport);
        float viewerAspect = viewerSize.Y > 0f ? viewerSize.X / viewerSize.Y : 1f;

        // mirrors allocate the selected longest side, generic screen-projected portals keep a ceiling on the eye's pixel size
        var asset = owner.ViewTexture.Target?.Asset;
        int ceiling = System.Math.Clamp(
            owner.LocalResolution > 0 ? owner.LocalResolution
                : owner is Lumora.Core.Components.Mirror mirrorOwner ? mirrorOwner.Resolution.Value
                : System.Math.Max(asset?.RenderWidth ?? 2048, asset?.RenderHeight ?? 2048),
            Lumora.Core.Components.Mirror.MinimumResolution, Lumora.Core.Components.Mirror.MaximumResolution);
        float renderScale = viewerViewport.Scaling3DScale > 0f && float.IsFinite(viewerViewport.Scaling3DScale)
            ? viewerViewport.Scaling3DScale : 1f;
        Vector2 eyePixels = (stereo ? xr!.GetRenderTargetSize() : viewerSize) * renderScale;
        var surfacePixels = new Vector2(owner.SurfaceSize.Value.x * portalXf.Basis.X.Length(),
            owner.SurfaceSize.Value.y * portalXf.Basis.Y.Length());
        var size = rectangularMirror ? MirrorCaptureMath.TextureSize(surfacePixels, ceiling)
            : FitResolution(eyePixels, ceiling);
        // never more texels than the whole glass at the ceiling, nor than a few of the eye's own pictures
        float budget = System.MathF.Min(size.X * (float)size.Y, ViewScreens * eyePixels.X * eyePixels.Y);
        double now = owner.World.TotalTime;

        float near = System.Math.Max(0.001f, owner.NearClip.Value ?? viewer.Near);
        float far = System.Math.Max(near + 0.01f, owner.LocalRenderDistance ?? owner.FarClip.Value ?? viewer.Far);
        var glassSize = owner.SurfaceSize.Value;
        bool hasGlass = glassSize.x > 0f && glassSize.y > 0f;
        var glass = new Transform3D(portalXf.Basis, glassPos);
        // a mirror keeps what's in front of its glass, a portal keeps what's beyond its target
        var keepNormal = portal ? -planeNormal : planeNormal;

        var eyeOffsets = stereo && viewer is XRCamera3D xrCamera
            ? XRServer.GetCameraOffsets(xrCamera.Tracker) : null;
        var eyeProjections = stereo && viewer is XRCamera3D xrLens
            ? XRServer.GetCameraProjections(xrLens.Tracker, viewerAspect, near, far) : null;

        // a capture cut to what the eye sees needs the surfaces own instance to know which part it holds
        // without one, with a material that wont read it, or while a camera films the surface and needs all of it,
        // the capture covers everything
        var surface = SurfaceInstance(owner);
        bool cut = surface != null;
        Span<Vector3> bounds = stackalloc Vector3[8];
        int boundCount = 0;
        if (surface != null)
        {
            var box = surface.GlobalTransform * surface.GetAabb();
            cut = !TextureViewers.DrawnElsewhere(box.GetCenter(), box.Size.Length() * 0.5f, surface.Layers, this);
            if (cut && !rectangularMirror)
            {
                if (hasGlass)
                {
                    for (int i = 0; i < 4; i++)
                        bounds[boundCount++] = glass.Origin + glass.Basis.X * (glassSize.x * ((i & 1) == 0 ? -0.5f : 0.5f))
                            + glass.Basis.Y * (glassSize.y * ((i & 2) == 0 ? -0.5f : 0.5f));
                }
                else
                {
                    for (int i = 0; i < 8; i++)
                        bounds[boundCount++] = box.GetEndpoint(i);
                }
            }
        }

        var captureWorld = host.GetWorld3D();
        if (owner.ShadowsDisabled || owner.LightsDisabled || owner.LocalUsersOnly)
        {
            _captureScene ??= new MirrorCaptureScene();
            _captureUserRoots.Clear();
            if (owner.LocalUsersOnly)
            {
                owner.World.GetAllUsers(_captureUsers);
                foreach (var user in _captureUsers)
                    if (user.Root?.Slot?.Hook is SlotHook hook && hook.GeneratedNode3D is { } root)
                        _captureUserRoots.Add(root);
            }
            _captureScene.Update((owner.World.Hook as WorldHook)?.WorldRoot ?? host, _captureUserRoots,
                owner.LocalUsersOnly, owner.ShadowsDisabled || owner.LightsDisabled, owner.LightsDisabled);
            captureWorld = _captureScene.World;
        }
        else if (_captureScene != null)
        {
            // detach both eyes before releasing the private scenario
            foreach (var oldViewport in _viewports)
                if (oldViewport != null && GodotObject.IsInstanceValid(oldViewport)) oldViewport.World3D = captureWorld;
            _captureScene.Dispose();
            _captureScene = null;
        }

        int renderedViews = 0;
        var renderedSize = size;

        for (int v = 0; v < views; v++)
        {
            Transform3D eye;
            Projection projection;
            if (stereo)
            {
                if (eyeOffsets?.Count >= views && eyeProjections?.Count >= views)
                {
                    eye = viewer.GetCameraTransform() * eyeOffsets[v];
                    projection = eyeProjections[v];
                }
                else
                {
#pragma warning disable CS0618 // fallback for XR interfaces without camera tracker support
                    // interface eye offsets go on the same viewer camera the headset uses. user scale lives in XR world scale, not
                    // the origin node, going through that node puts scaled eyes at unscaled height - xlinka
                    eye = viewer.GetCameraTransform() * (XRServer.GetHmdTransform().AffineInverse() * xr!.GetTransformForView((uint)v, Transform3D.Identity));
                    projection = xr.GetProjectionForView((uint)v, viewerAspect, near, far);
#pragma warning restore CS0618
                }
            }
            else
            {
                eye = viewer.GetCameraTransform();
                projection = WithDepthRange(viewer.GetCameraProjection(), near, far);
            }
            // for a few frames after the headset gets focus back the runtime hands out empty views, the engine logs
            // set_frustum and the lens comes back as identity. nothing to film through that, the eye waits -xlinka
            if (stereo && projection.Z.W > -0.5f)
            {
                SuspendView(v);
                continue;
            }

            var glassExtent = new Vector2(glassSize.x, glassSize.y);
            var window = MirrorCaptureMath.WholeGlass;
            var screen = new Rect2(-1f, -1f, 2f, 2f);
            var texels = Vector2.Zero;
            bool inView;
            if (cut && rectangularMirror)
                inView = MirrorCaptureMath.Window(eye, projection, glass, glassExtent, eyePixels, ViewMargin, out window, out texels);
            else if (cut && boundCount > 0)
                inView = MirrorCaptureMath.ScreenRect(eye, projection, bounds[..boundCount], ViewMargin, out screen);
            else
                inView = !hasGlass || SurfaceInView(eye, projection, glass, glassExtent);
            if (!inView && _everRendered[v])
            {
                SuspendView(v);
                continue;
            }
            // the first picture of an eye that does not see the surface yet covers all of it
            if (!inView)
            {
                window = MirrorCaptureMath.WholeGlass;
                screen = new Rect2(-1f, -1f, 2f, 2f);
            }

            var viewSize = size;
            var shows = MirrorCaptureMath.WholeTexture;
            Transform3D cam;
            if (rectangularMirror)
            {
                if (!inView)
                    viewSize = MirrorCaptureMath.TextureSize(surfacePixels, System.Math.Min(ceiling, MirrorFirstPicture));
                else if (cut)
                    viewSize = MirrorCaptureMath.Fit(texels, ref _holds[v], now, ceiling, MirrorOversample,
                        ViewStep, MirrorFloor, ViewGrow, ViewShrink, budget);
                else
                {
                    // part of the glass out of this eyes view, what each view filming it needs counts too, up to what
                    // its corners span
                    float pixels = MirrorCaptureMath.GlassPixels(eye, projection, glass, glassExtent, eyePixels, ViewMargin, out float span);
                    if (pixels != span)
                    {
                        float elsewhere = TextureViewers.GlassPixelsElsewhere(glass, glassExtent, surface?.Layers ?? uint.MaxValue, this);
                        pixels = System.MathF.Max(pixels, span < 0f ? elsewhere : System.MathF.Min(span, elsewhere));
                    }
                    viewSize = MirrorCaptureMath.FitGlass(pixels, ref _holds[v], now, surfacePixels, ceiling, MirrorOversample,
                        MirrorStep, MirrorFloor, ViewShrink);
                }
                if (!MirrorCaptureMath.TryFrame(eye.Origin, MirrorCaptureMath.SubGlass(glass, glassExtent, window), Vector2.One,
                    far, out cam, out projection))
                {
                    SuspendView(v);
                    continue;
                }
                shows = MirrorCaptureMath.SurfaceWindow(window);
            }
            else
            {
                // cut in the eye's own screen before the mirror turns it round
                if (cut && inView && boundCount > 0)
                {
                    projection = MirrorCaptureMath.Crop(projection, screen);
                    viewSize = MirrorCaptureMath.Fit(screen.Size * 0.5f * eyePixels, ref _holds[v], now, ceiling, 1f,
                        ViewStep, ScreenFloor, ViewGrow, ViewShrink, 0f);
                    shows = MirrorCaptureMath.ScreenWindow(screen, !portal);
                }
                if (portal)
                {
                    cam = portalMap * eye;
                }
                else
                {
                    // a camera cant carry a reflection, its basis would be left-handed, so turn it round and mirror
                    // its projection left to right
                    // the material flips the picture back when sampling
                    var pos = ReflectPoint(eye.Origin, planeNormal, planePos);
                    var forward = ReflectDirection(-eye.Basis.Z, planeNormal);
                    var up = ReflectDirection(eye.Basis.Y, planeNormal);
                    cam = new Transform3D(Basis.LookingAt(forward, up), pos);
                    projection = MirrorProjection(projection);
                }
            }

            // surface in this camera's view space, facing away from it. a camera on the kept side of its own plane
            // sees the back of the glass, nothing to show
            if (!rectangularMirror)
            {
                var toView = cam.AffineInverse();
                var clipNormal = (toView.Basis * keepNormal).Normalized();
                float clipDistance = clipNormal.Dot(toView * planePos) - ClipSlack;
                if (!(clipDistance > 1e-5f) || !clipNormal.IsFinite())
                {
                    SuspendView(v);
                    continue;
                }
                // near plane stays square to the view at the nearest visible glass, an oblique one breaks godots reconstructed
                // depth range, light clusters, fog and sorting, the whole bloody lot - xlinka
                float nearest = NearestGlass(projection, toView, glass, glassSize, hasGlass, clipNormal, clipDistance);
                projection = WithDepthRange(projection, System.Math.Clamp(nearest, near, far * 0.5f), far);
            }
            if (!IsFinite(projection))
            {
                SuspendView(v);
                continue;
            }

            var viewport = EnsureViewport(v, host);
            var camera = _cameras[v]!;
            if (!ReferenceEquals(viewport.World3D, captureWorld)) viewport.World3D = captureWorld;
            if (viewport.Size != viewSize)
                viewport.Size = viewSize;
            if (renderedViews == 0 || viewSize.X * viewSize.Y > renderedSize.X * renderedSize.Y)
                renderedSize = viewSize;
            ConfigureCapture(camera, viewport, owner, viewerViewport);
            camera.GlobalTransform = cam;
            // renderer transform set directly, node transforms only flush next frame and this frames projection needs this
            // frames pose - xlinka
            RenderingServer.CameraSetTransform(camera.GetCameraRid(), camera.GetCameraTransform());
            // last, cos changing the cameras own lens settings resets the projection to the nodes, of course
            var projections = _projections[v] ??= new global::Godot.Collections.Array<Projection> { Projection.Identity };
            projections[0] = projection;
            RenderingServer.CameraSetXRProjections(camera.GetCameraRid(), projections, NoOffset);
            _everRendered[v] = true;
            _windows[v] = shows;
            if (!rectangularMirror)
                StoreLens(v, projection, cam);
            _drawnFrom[v] = cam;
            _drawnWith[v] = projection;
            _drawnFar[v] = rectangularMirror ? far + glassPos.DistanceTo(cam.Origin) : far;
            _drawing[v] = true;
            renderedViews++;
        }

        // an eye unused this frame stops rendering instead of showing a stale picture
        for (int v = views; v < MaxViews; v++)
            SuspendView(v);
        ShowWindows(surface, _windows[0], views > 1 ? _windows[1] : _windows[0]);
        if (views == 1)
            System.Array.Copy(_lenses, 0, _lenses, 3, 3);
        ShowLenses(surface, !rectangularMirror && renderedViews > 0);

        _parked = false;
        // avatars this view shows keep their full pose rate, see AvatarViewLod
        if (renderedViews > 0)
        {
            if (portal)
            {
                var from = portalMap * viewer.GetCameraTransform();
                var ahead = -from.Basis.Z;
                Lumora.Core.Components.Avatar.AvatarViewLod.NoteViewpoint(owner.World, new Lumora.Core.Math.float3(from.Origin.X, from.Origin.Y, from.Origin.Z),
                    new Lumora.Core.Math.float3(ahead.X, ahead.Y, ahead.Z));
            }
            else
            {
                Lumora.Core.Components.Avatar.AvatarViewLod.NoteMirror(owner.World, new Lumora.Core.Math.float3(viewerPos.X, viewerPos.Y, viewerPos.Z),
                    new Lumora.Core.Math.float3(planePos.X, planePos.Y, planePos.Z), new Lumora.Core.Math.float3(planeNormal.X, planeNormal.Y, planeNormal.Z));
            }
        }
        owner.LocalRenderedResolution = renderedViews > 0 ? new Lumora.Core.Math.int2(renderedSize.X, renderedSize.Y) : default;
        owner.LocalRenderedViews = renderedViews;
        Publish(views);
    }

    // the viewers real pixels. under canvas stretch the visible rect is the design size so a mirror sized from it
    // comes out 1152 wide on any window, stretched onto the glass, lovely -xlinka
    private static Vector2 ViewerPixels(Viewport viewport) => viewport switch
    {
        Window window => new Vector2(window.Size.X, window.Size.Y),
        SubViewport sub => new Vector2(sub.Size.X, sub.Size.Y),
        _ => viewport.GetVisibleRect().Size,
    };

    private static Vector2I FitResolution(Vector2 eyePixels, int ceiling)
    {
        if (!(eyePixels.X >= 1f) || !(eyePixels.Y >= 1f) || !eyePixels.IsFinite())
            eyePixels = new Vector2(1024f, 1024f);
        float longSide = System.MathF.Max(eyePixels.X, eyePixels.Y);
        float scale = longSide > ceiling ? ceiling / longSide : 1f;
        return new Vector2I(
            System.Math.Max(MinSide, (int)System.MathF.Round(eyePixels.X * scale)),
            System.Math.Max(MinSide, (int)System.MathF.Round(eyePixels.Y * scale)));
    }

    // viewer's perspective with its depth range swapped. the surface replaces the near plane later, far is where the
    // reflection stops
    private static Projection WithDepthRange(Projection projection, float near, float far)
    {
        float depth = far - near;
        projection.Z.Z = -(far + near) / depth;
        projection.W.Z = -2f * near * far / depth;
        return projection;
    }

    // projection seen in a mirror, negate x in and x out. keeps every off-axis and skew term of a headset eye frustum
    // and only swaps left and right
    private static Projection MirrorProjection(Projection p)
    {
        p.Y.X = -p.Y.X;
        p.Z.X = -p.Z.X;
        p.W.X = -p.W.X;
        p.X.Y = -p.X.Y;
        p.X.Z = -p.X.Z;
        p.X.W = -p.X.W;
        return p;
    }

    // view depth of the nearest glass this lens can see, plane given in view space as normal toward the kept side and
    // distance from the camera. depth over a plane is linear, so the least sits at a corner: where a frustum corner ray
    // meets the plane, or a glass corner in front. either can fall outside what is seen, which only brings it closer, so
    // nothing past the glass is ever cut. 0 when no ray reaches the plane
    private static float NearestGlass(in Projection projection, in Transform3D toView, in Transform3D glass, Lumora.Core.Math.float2 size,
        bool hasGlass, Vector3 normal, float distance)
    {
        float best = float.MaxValue;
        var inverse = projection.Inverse();
        for (int i = 0; i < 4; i++)
        {
            var far = inverse * new Vector4((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, 1f, 1f);
            if (!(System.MathF.Abs(far.W) > 1e-12f))
                continue;
            var ray = new Vector3(far.X, far.Y, far.Z) / far.W;
            float along = ray.Dot(normal);
            if (along > 1e-6f && ray.Z < 0f)
                best = System.MathF.Min(best, -ray.Z * distance / along);
        }
        if (hasGlass)
        {
            for (int i = 0; i < 4; i++)
            {
                var corner = toView * (glass.Origin + glass.Basis.X * (size.x * ((i & 1) == 0 ? -0.5f : 0.5f))
                    + glass.Basis.Y * (size.y * ((i & 2) == 0 ? -0.5f : 0.5f)));
                if (corner.Z < 0f)
                    best = System.MathF.Min(best, -corner.Z - ClipSlack);
            }
        }
        return best == float.MaxValue || !float.IsFinite(best) ? 0f : best;
    }

    private static bool IsFinite(in Projection p)
        => p.X.IsFinite() && p.Y.IsFinite() && p.Z.IsFinite() && p.W.IsFinite();

    private void ConfigureCapture(Camera3D camera, SubViewport viewport, PlanarView owner, Viewport viewerViewport)
    {
        // make the capture a render dependency of the eye viewport, after a VR mode switch too, or sibling viewport
        // order can make the glass sample last frame. ffs
        RenderingServer.ViewportSetParentViewport(viewport.GetViewportRid(), viewerViewport.GetViewportRid());
        camera.CullMask = RenderHelper.WithoutFilmedAlone(RenderHelper.CaptureMask(owner.Kind.Value == PlanarView.ViewKind.Portal));
        var viewer = RenderHelper.ViewerCamera?.Invoke();
        var source = owner.OwnBackground.Value ? ClearEnvironment(owner)
            : viewer?.Environment ?? viewer?.GetWorld3D()?.Environment;
        if (_usersOnlyEnvironment != owner.LocalUsersOnly)
        {
            _usersOnlyEnvironment = owner.LocalUsersOnly;
            _environmentDirty = true;
        }
        if (!ReferenceEquals(source, _sourceEnvironment))
        {
            if (_sourceEnvironment != null && GodotObject.IsInstanceValid(_sourceEnvironment))
                _sourceEnvironment.Changed -= EnvironmentChanged;
            _sourceEnvironment = source;
            if (source != null) source.Changed += EnvironmentChanged;
            _environmentDirty = true;
        }
        if (_environmentDirty)
        {
            _captureEnvironment?.Dispose();
            _captureEnvironment = source?.Duplicate() as global::Godot.Environment ?? new global::Godot.Environment();
            // keep scene lighting in linear HDR, the eye viewport applies the user's tonemap and bloom once, after
            // the mirror is composited into the world
            _captureEnvironment.TonemapMode = global::Godot.Environment.ToneMapper.Linear;
            _captureEnvironment.TonemapExposure = 1f;
            _captureEnvironment.GlowEnabled = false;
            _captureEnvironment.AdjustmentEnabled = false;
            _captureEnvironment.SsrEnabled = false;
            // SSAO and SSIL only know the captures own picture, which is cut to what the eye sees and changes shape every
            // frame, so they darken its edges as it moves and cost about a quarter of a captures GPU time on top, shit deal.
            // fog and the worlds GI stay - xlinka
            _captureEnvironment.SsaoEnabled = false;
            _captureEnvironment.SsilEnabled = false;
            if (owner.LocalUsersOnly)
            {
                _captureEnvironment.BackgroundMode = global::Godot.Environment.BGMode.Color;
                _captureEnvironment.BackgroundColor = new Color(0.018f, 0.025f, 0.04f);
                _captureEnvironment.FogEnabled = false;
                _captureEnvironment.VolumetricFogEnabled = false;
                _captureEnvironment.SdfgiEnabled = false;
            }
            _environmentDirty = false;
        }
        if (!ReferenceEquals(camera.Environment, _captureEnvironment))
            camera.Environment = _captureEnvironment;
        if (_captureScene != null && !ReferenceEquals(_captureScene.World.Environment, _captureEnvironment))
            _captureScene.World.Environment = _captureEnvironment;
        // match the viewer's edge AA, the reflection shader filters surface minification
        if (viewport.Msaa3D != viewerViewport.Msaa3D)
            viewport.Msaa3D = viewerViewport.Msaa3D;
        viewport.MeshLodThreshold = EngineSettings.MeshLodThreshold;
        viewport.PositionalShadowAtlasSize = owner.ShadowsDisabled || owner.LightsDisabled ? 0 : ShadowAtlas;
        if (viewport.DebugDraw != Viewport.DebugDrawEnum.Disabled)
            viewport.DebugDraw = Viewport.DebugDrawEnum.Disabled;
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        // this view shows the wearer's own body, so the lights have to reach it this frame
        ShadowBudget.FilmLocalHead();
    }

    private void EnvironmentChanged() => _environmentDirty = true;

    private static Vector3 ReflectPoint(Vector3 point, Vector3 normal, Vector3 planePoint)
        => point - normal * (2f * (point - planePoint).Dot(normal));

    private static Vector3 ReflectDirection(Vector3 direction, Vector3 normal)
        => direction - normal * (2f * direction.Dot(normal));

    private SubViewport EnsureViewport(int index, Node3D host)
    {
        var viewport = _viewports[index];
        if (viewport != null && GodotObject.IsInstanceValid(viewport))
            return viewport;

        viewport = new SubViewport
        {
            Name = index == 0 ? "PlanarViewLeft" : "PlanarViewRight",
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            RenderTargetClearMode = SubViewport.ClearMode.Always,
            OwnWorld3D = false,
            HandleInputLocally = false,
            Disable3D = false,
            // the reflected frustum changes with every step the viewer takes, mesh LOD must not pop with it
            MeshLodThreshold = EngineSettings.MeshLodThreshold,
            Scaling3DScale = 1f,
            UseTaa = false,
            PositionalShadowAtlas16Bits = false,
            UseOcclusionCulling = false,
            TransparentBg = false,
            UseHdr2D = true,
        };
        var camera = new Camera3D
        {
            Name = "PortalCamera",
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
        };
        viewport.AddChild(camera);
        host.AddChild(viewport);
        var world = host.GetWorld3D();
        if (world != null)
            viewport.World3D = world;
        camera.Current = true;

        _viewports[index] = viewport;
        _cameras[index] = camera;
        lock (_liveViewportLock)
            _liveViewports.Add(viewport);
        _publishedViews = -1;
        return viewport;
    }

    private static bool SurfaceInView(in Transform3D eye, in Projection projection, in Transform3D surface, Vector2 size)
    {
        var toView = eye.AffineInverse();
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        int behind = 0;
        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? -0.5f : 0.5f;
            float sy = (i & 2) == 0 ? -0.5f : 0.5f;
            var corner = surface.Origin + surface.Basis.X * (size.X * sx) + surface.Basis.Y * (size.Y * sy);
            var view = toView * corner;
            var clip = projection * new Vector4(view.X, view.Y, view.Z, 1f);
            if (!(clip.W > 1e-5f))
            {
                behind++;
                continue;
            }
            float nx = clip.X / clip.W;
            float ny = clip.Y / clip.W;
            if (!float.IsFinite(nx) || !float.IsFinite(ny))
                return true;
            minX = System.MathF.Min(minX, nx);
            maxX = System.MathF.Max(maxX, nx);
            minY = System.MathF.Min(minY, ny);
            maxY = System.MathF.Max(maxY, ny);
        }
        if (behind == 4)
            return false;
        if (behind > 0)
            return true;
        return maxX >= -1f && minX <= 1f && maxY >= -1f && minY <= 1f;
    }

    // the surface's own drawn instance, only when every material it wears reads reflection_window
    private static MeshInstance3D? SurfaceInstance(PlanarView owner)
    {
        var renderer = owner.Renderer.Target;
        if (renderer == null || renderer.IsDestroyed || renderer.Hook is not IDrawnInstance drawn
            || drawn.DrawnInstance is not { } instance || !GodotObject.IsInstanceValid(instance) || !instance.IsInsideTree())
            return null;
        int count = renderer.Materials.Count;
        if (count == 0)
            return null;
        for (int i = 0; i < count; i++)
            if (renderer.Materials.GetElement(i).Target is not Lumora.Core.Assets.MirrorMaterial)
                return null;
        return instance;
    }

    // set on the instance the same frame its capture draws, so the part held and the part sampled never differ
    private void ShowWindows(MeshInstance3D? surface, Vector4 left, Vector4 right)
    {
        if (surface == null || !GodotObject.IsInstanceValid(surface))
            return;
        var instance = surface.GetInstance();
        if (!instance.IsValid || (instance == _windowedInstance && left == _shownLeft && right == _shownRight))
            return;
        _windowedInstance = instance;
        _shownLeft = left;
        _shownRight = right;
        InstanceUniforms.SetOnInstance(surface, WindowName, left);
        InstanceUniforms.SetOnInstance(surface, WindowRightName, right);
    }

    private void ShowWholeTexture()
    {
        _windows[0] = _windows[1] = MirrorCaptureMath.WholeTexture;
        if (Owner != null && !Owner.IsDestroyed)
        {
            var surface = SurfaceInstance(Owner);
            ShowWindows(surface, MirrorCaptureMath.WholeTexture, MirrorCaptureMath.WholeTexture);
            ShowLenses(surface, false);
        }
    }

    // glass points go through the capture lens instead of mapping screen pixels, exact for the eye it was made for
    // and close enough for any other camera, the desktop view in VR included - xlinka
    private void StoreLens(int view, in Projection projection, in Transform3D cam)
    {
        var lens = projection * new Projection(cam.AffineInverse());
        _lenses[view * 3] = new Vector4(lens.X.X, lens.Y.X, lens.Z.X, lens.W.X);
        _lenses[view * 3 + 1] = new Vector4(lens.X.Y, lens.Y.Y, lens.Z.Y, lens.W.Y);
        _lenses[view * 3 + 2] = new Vector4(lens.X.W, lens.Y.W, lens.Z.W, lens.W.W);
    }

    private void ShowLenses(MeshInstance3D? surface, bool projective)
    {
        if (surface == null || !GodotObject.IsInstanceValid(surface))
            return;
        var instance = surface.GetInstance();
        if (!instance.IsValid)
            return;
        bool fresh = instance != _lensedInstance;
        _lensedInstance = instance;
        if (fresh || projective != _shownProjective)
        {
            _shownProjective = projective;
            InstanceUniforms.SetOnInstance(surface, ProjectiveName, projective ? 1f : 0f);
        }
        if (!projective)
            return;
        for (int i = 0; i < _lenses.Length; i++)
        {
            if (!fresh && _lenses[i] == _shownLenses[i])
                continue;
            _shownLenses[i] = _lenses[i];
            InstanceUniforms.SetOnInstance(surface, LensNames[i], _lenses[i]);
        }
    }

    private void SuspendView(int view)
    {
        _drawing[view] = false;
        var viewport = _viewports[view];
        if (viewport != null && GodotObject.IsInstanceValid(viewport))
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    // re-notifying the render texture asset rebinds the materials so only when the picture set changes -xlinka
    private void Publish(int views)
    {
        if (_boundTexture == null || _publishedViews == views)
            return;
        var left = _viewports[0];
        var right = views > 1 ? _viewports[1] : null;
        _boundTexture.SetPortalTextures(
            left != null && GodotObject.IsInstanceValid(left) ? left.GetTexture() : null,
            right != null && GodotObject.IsInstanceValid(right) ? right.GetTexture() : null);
        _publishedViews = views;
        _boundAsset?.NotifyBackingReady();
    }

    private global::Godot.Environment ClearEnvironment(PlanarView owner)
    {
        var env = _clearEnvironment ??= new global::Godot.Environment();
        switch (owner.Background.Value)
        {
            case ClearMode.Skybox:
                env.BackgroundMode = global::Godot.Environment.BGMode.Sky;
                env.Sky = SkyEnvironment.CurrentSky;
                break;
            case ClearMode.Color:
                env.BackgroundMode = global::Godot.Environment.BGMode.Color;
                var c = owner.BackgroundColor.Value;
                env.BackgroundColor = new Color(c.r, c.g, c.b, c.a);
                break;
            default:
                env.BackgroundMode = global::Godot.Environment.BGMode.Color;
                env.BackgroundColor = new Color(0f, 0f, 0f, 0f);
                break;
        }
        SkyEnvironment.WritePost(env);
        return env;
    }

    // a parked capture keeps its pictures and its own scene for a quick way back, off this long they go and the next
    // picture builds them again. building the scene again costs a frame, so a mirror flicked off and on keeps it - xlinka
    private const ulong ReleaseAfterMs = 30000;
    private ulong _parkedAt;

    private void Park()
    {
        if (Owner != null)
        {
            Owner.LocalRenderedResolution = default;
            Owner.LocalRenderedViews = 0;
        }
        if (_parked)
        {
            if (global::Godot.Time.GetTicksMsec() - _parkedAt >= ReleaseAfterMs)
                ReleaseCaptures();
            return;
        }
        _parked = true;
        _parkedAt = global::Godot.Time.GetTicksMsec();
        if (_boundTexture != null)
        {
            if (_offTexture == null)
            {
                using var offImage = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
                offImage.Fill(new Color(0.018f, 0.025f, 0.04f));
                _offTexture = ImageTexture.CreateFromImage(offImage);
            }
            _boundTexture.SetPortalTextures(_offTexture, null);
            _boundAsset?.NotifyBackingReady();
            _publishedViews = -1;
        }
        ShowWholeTexture();
        for (int i = 0; i < MaxViews; i++)
            SuspendView(i);
    }

    private void ReleaseCaptures()
    {
        if (_captureScene == null && _viewports[0] == null && _viewports[1] == null)
            return;
        for (int i = 0; i < MaxViews; i++)
        {
            var viewport = _viewports[i];
            if (viewport != null && GodotObject.IsInstanceValid(viewport))
            {
                lock (_liveViewportLock)
                    _liveViewports.Remove(viewport);
                viewport.QueueFree();
            }
            _viewports[i] = null;
            _cameras[i] = null;
            _projections[i] = null;
            _everRendered[i] = false;
            _drawing[i] = false;
            _holds[i] = default;
        }
        _captureScene?.Dispose();
        _captureScene = null;
    }

    private void ReleaseTexture()
    {
        if (_boundTexture == null)
            return;
        _boundTexture.SetPortalTextures(null, null);
        _boundAsset?.NotifyBackingReady();
        _boundTexture = null;
        _boundAsset = null;
        _publishedViews = -1;
    }

    private sealed partial class PortalProcessNode : Node3D
    {
        private readonly PlanarViewHook _hook;
        public PortalProcessNode(PlanarViewHook hook) => _hook = hook;
        public PortalProcessNode() => _hook = null!;

        public override void _EnterTree() => RenderingServer.FramePreDraw += UpdateView;
        public override void _ExitTree() => RenderingServer.FramePreDraw -= UpdateView;
        private void UpdateView()
        {
            using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("PlanarViewHook");
            _hook?.Tick();
        }
    }
}
