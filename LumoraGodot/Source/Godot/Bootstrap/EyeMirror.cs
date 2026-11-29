// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// xr-mirror copies the drawn left eye so the window needs no second 3D render. - xlinka
// EyeMirrorView chooses the displayed crop; engines without support keep the head-camera render. - xlinka
public partial class EyeMirror : CanvasLayer
{
    private const string MirrorCall = "viewport_set_xr_mirror_texture";
    private const string WarpCall = "viewport_set_xr_mirror_warp";

    private static readonly StringName HeadTracker = "head";
    private static int _supported = -1;

    // texture creation and disposal require the render-device thread - xlinka
    // separate render threads and engines without warp support keep their own window render - xlinka
    public static bool Supported
    {
        get
        {
            if (_supported < 0)
                _supported = RenderingServer.Singleton.HasMethod(MirrorCall) && RenderingServer.Singleton.HasMethod(WarpCall)
                    && RenderingServer.GetRenderingDevice() != null && !RenderThreadModel.Separate ? 1 : 0;
            return _supported == 1;
        }
    }

    private TextureRect? _picture;
    private Texture2Drd? _texture;
    private Rid _rdTexture;
    private Vector2I _size;
    private Viewport? _source;
    private readonly EyeMirrorView _view = new();
    private ulong _lastTicks;
    private bool _warped;
    private bool _warpLogged;

    // true while the window shows the eye instead of its own render
    public bool Showing { get; private set; }

    public override void _Ready()
    {
        // under every other canvas layer so overlays and the camera feed still draw on top
        Layer = -100;
        Visible = false;
    }

    // source = the eyes' viewport, camera = the head camera in it. null source = stop. called every frame while it shows
    public void ShowFrom(Viewport? source, XRCamera3D? camera)
    {
        if (source == null || !GodotObject.IsInstanceValid(source) || !Supported)
        {
            Stop();
            return;
        }

        var window = GetWindow();
        if (window == null)
        {
            Stop();
            return;
        }

        // the window's real pixels, not the visible rect, thats the 1152x648 design size under canvas_items stretch and
        // would get scaled up blurry. a minimised window keeps what it had so coming back doesnt flash
        var size = window.Size;
        bool minimised = window.Mode == Window.ModeEnum.Minimized || size.X < 16 || size.Y < 16;
        if (!_rdTexture.IsValid || (!minimised && size != _size))
        {
            var want = minimised ? new Vector2I(System.Math.Max(16, _size.X), System.Math.Max(16, _size.Y)) : size;
            if (!Recreate(want))
            {
                Stop();
                return;
            }
        }

        if (!ReferenceEquals(_source, source) || !Showing)
        {
            if (_source != null && GodotObject.IsInstanceValid(_source) && !ReferenceEquals(_source, source))
                SetCopy(_source, default);
            _source = source;
            _view.Reset();
            _lastTicks = 0;
            SetCopy(source, _texture!.GetRid());
            if (!Showing)
                LumoraLogger.Log($"EyeMirror: the window shows the headset's left eye at {_size.X}x{_size.Y}, no second render of the scene");
        }

        Aim(source, camera);
        Showing = true;
        Visible = true;
    }

    public void Stop()
    {
        if (_source != null && GodotObject.IsInstanceValid(_source))
            SetCopy(_source, default);
        _source = null;
        _warped = false;
        _view.Reset();
        Showing = false;
        Visible = false;
    }

    private static void SetCopy(Viewport viewport, Rid texture)
    {
        var rid = viewport.GetViewportRid();
        RenderingServer.Singleton.Call(MirrorCall, rid, texture);
        // all zeros, not identity, tells the engine theres no warp -xlinka
        RenderingServer.Singleton.Call(WarpCall, rid, default(Basis));
    }

    // the head and left eye exactly as the renderer gets them this frame, the eye is drawn after this in the same frame.
    // the offsets and projections are the main thread's, the same ones the head camera hands the renderer -xlinka
    private void Aim(Viewport source, XRCamera3D? camera)
    {
        ulong now = Time.GetTicksUsec();
        double dt = _lastTicks == 0 ? 0.0 : (now - _lastTicks) / 1_000_000.0;
        _lastTicks = now;

        bool aimed = false;
        Basis warp = default;
        if (camera != null && GodotObject.IsInstanceValid(camera) && camera.IsInsideTree()
            && XRServer.PrimaryInterface is { } xr && xr.IsInitialized())
        {
            var visible = source.GetVisibleRect().Size;
            double sourceAspect = visible.Y > 0f ? visible.X / visible.Y : 1.0;
            var offsets = XRServer.GetCameraOffsets(HeadTracker);
            var projections = XRServer.GetCameraProjections(HeadTracker, sourceAspect, camera.Near, camera.Far);
            if (offsets.Count > 0 && projections.Count > 0)
                aimed = _view.Update(camera.Transform.Basis, offsets[0].Basis, projections[0], _size.X / (float)_size.Y, dt, out warp);
        }

        if (aimed)
        {
            RenderingServer.Singleton.Call(WarpCall, source.GetViewportRid(), warp);
            if (!_warpLogged)
            {
                _warpLogged = true;
                LumoraLogger.Log($"EyeMirror: steadied, level view of the eye, {_view.HorizontalFovDegrees:0}x{_view.VerticalFovDegrees:0} degrees");
            }
        }
        else if (_warped)
        {
            RenderingServer.Singleton.Call(WarpCall, source.GetViewportRid(), default(Basis));
            _view.Reset();
        }
        _warped = aimed;
    }

    // one texture the window's size, the engine draws the eye into it each frame
    private bool Recreate(Vector2I size)
    {
        var device = RenderingServer.GetRenderingDevice();
        if (device == null)
            return false;

        var format = new RDTextureFormat
        {
            Width = (uint)size.X,
            Height = (uint)size.Y,
            Format = RenderingDevice.DataFormat.R8G8B8A8Unorm,
            TextureType = RenderingDevice.TextureType.Type2D,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.ColorAttachmentBit
                | RenderingDevice.TextureUsageBits.CanCopyToBit,
        };
        var created = device.TextureCreate(format, new RDTextureView());
        if (!created.IsValid)
        {
            LumoraLogger.Warn($"EyeMirror: could not make a {size.X}x{size.Y} texture for the window, it renders its own view instead");
            return false;
        }
        // black till the first copy lands, a frame the headset skips would show whatever the memory held
        device.TextureClear(created, new Color(0f, 0f, 0f, 1f), 0, 1, 0, 1);

        if (_texture == null)
        {
            _texture = new Texture2Drd();
            _picture = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            AddChild(_picture);
            _picture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }

        // the texture resource keeps its id across the swap, so the engine side follows without being told again
        var old = _rdTexture;
        _texture.TextureRdRid = created;
        _rdTexture = created;
        if (size != _size && _size != default)
            LumoraLogger.Debug($"EyeMirror: window is {size.X}x{size.Y} now, eye copy resized");
        _size = size;
        if (_picture!.Texture != _texture)
            _picture.Texture = _texture;
        if (old.IsValid)
            device.FreeRid(old);
        return true;
    }

    public override void _ExitTree()
    {
        Stop();
        if (_rdTexture.IsValid && RenderingServer.GetRenderingDevice() is { } device)
        {
            if (_texture != null)
                _texture.TextureRdRid = default;
            device.FreeRid(_rdTexture);
            _rdTexture = default;
        }
        base._ExitTree();
    }
}
