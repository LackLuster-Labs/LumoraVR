// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

// xr-mirror copies the drawn left eye so the window needs no second 3D render
// EyeMirrorView picks the crop, a Godot build without the patch keeps the head camera render - xlinka
public partial class EyeMirror : CanvasLayer
{
    private const string MirrorCall = "viewport_set_xr_mirror_texture";
    private const string WarpCall = "viewport_set_xr_mirror_warp";

    private static readonly StringName HeadTracker = "head";
    private static int _supported = -1;

    // texture creation and disposal go to the thread that draws, see Ask. engines without warp support keep their own
    // window render - xlinka
    public static bool Supported
    {
        get
        {
            if (_supported < 0)
                _supported = RenderingServer.Singleton.HasMethod(MirrorCall) && RenderingServer.Singleton.HasMethod(WarpCall)
                    && RenderingServer.GetRenderingDevice() != null ? 1 : 0;
            return _supported == 1;
        }
    }

    private TextureRect? _picture;
    private Texture2Drd? _texture;
    private Rid _textureRid;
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
        TakeMade();
        if (!_rdTexture.IsValid || (!minimised && size != _size))
        {
            var want = minimised ? new Vector2I(System.Math.Max(16, _size.X), System.Math.Max(16, _size.Y)) : size;
            if (!Ask(want))
            {
                Stop();
                return;
            }
            TakeMade();
            // the first texture still on its way from the render thread, the window renders its own view meanwhile
            if (!_rdTexture.IsValid)
            {
                Showing = false;
                Visible = false;
                return;
            }
        }

        bool ready;
        lock (_gate)
            ready = _bindingReady && !_failed;
        if (!ready)
        {
            Stop();
            return;
        }

        if (!ReferenceEquals(_source, source) || !Showing)
        {
            if (_source != null && GodotObject.IsInstanceValid(_source) && !ReferenceEquals(_source, source))
                SetCopy(_source, default);
            _source = source;
            _view.Reset();
            _lastTicks = 0;
            SetCopy(source, _textureRid);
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

    // the texture the window shows comes from the thread that draws. with the render on main it lands at once, with
    // the render on its own thread on a later frame. _gate covers the hand over - xlinka
    private readonly object _gate = new();
    private Rid _made;
    private Vector2I _madeSize;
    private bool _madeReady;
    private bool _closed;
    private Vector2I _asked;
    private bool _failed;
    private ulong _generation;
    private ulong _madeGeneration;
    private bool _bindingReady;

    // one texture the window's size, the engine draws the eye into it each frame. false once making one failed
    private bool Ask(Vector2I size)
    {
        var device = RenderingServer.GetRenderingDevice();
        if (device == null)
            return false;
        ulong generation;
        lock (_gate)
        {
            if (_closed || _failed)
                return false;
            if (_asked == size)
                return true;
            _asked = size;
            generation = ++_generation;
            _bindingReady = false;
        }
        if (RenderingServer.IsOnRenderThread())
            Make(device, size, generation);
        else
            RenderingServer.CallOnRenderThread(Callable.From(() => Make(device, size, generation)));
        return true;
    }

    // render thread
    private void Make(RenderingDevice device, Vector2I size, ulong generation)
    {
        lock (_gate)
            if (_closed || generation != _generation)
                return;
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
        // black till the first copy lands, a frame the headset skips would show whatever the memory held
        if (created.IsValid)
            device.TextureClear(created, new Color(0f, 0f, 0f, 1f), 0, 1, 0, 1);
        Rid unused = default;
        lock (_gate)
        {
            if (_closed || generation != _generation)
            {
                unused = created;
            }
            else
            {
                // one made for a size the window has left since, never taken
                unused = _made;
                _made = created;
                _madeSize = size;
                _madeGeneration = generation;
                _madeReady = true;
            }
        }
        if (unused.IsValid)
            device.FreeRid(unused);
    }

    // main thread, swaps in a texture the render thread made - xlinka
    private void TakeMade()
    {
        Rid created;
        Vector2I size;
        ulong generation;
        bool current;
        lock (_gate)
        {
            if (!_madeReady)
                return;
            created = _made;
            size = _madeSize;
            generation = _madeGeneration;
            current = !_closed && generation == _generation;
            _made = default;
            _madeReady = false;
            if (current && size == _asked)
                _asked = default;
        }
        if (!current)
        {
            if (created.IsValid)
                Free(created);
            return;
        }
        if (!created.IsValid)
        {
            lock (_gate)
                _failed = true;
            LumoraLogger.Warn($"EyeMirror: could not make a {size.X}x{size.Y} texture for the window, it renders its own view instead");
            return;
        }

        if (_texture == null)
            _texture = new Texture2Drd();
        if (_picture == null)
        {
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
        // prime the wrapper before the queued bind or Godot can race it with a bloody placeholder - xlinka
        _textureRid = _texture.GetRid();
        _texture.TextureRdRid = created;
        _rdTexture = created;
        if (size != _size && _size != default)
            LumoraLogger.Debug($"EyeMirror: window is {size.X}x{size.Y} now, eye copy resized");
        _size = size;
        if (_picture!.Texture != _texture)
            _picture.Texture = _texture;
        var wrapper = _textureRid;
        RenderingServer.CallOnRenderThread(Callable.From(() => CheckBinding(wrapper, size, generation)));
        if (old.IsValid)
            Free(old);
    }

    private void CheckBinding(Rid wrapper, Vector2I size, ulong generation)
    {
        lock (_gate)
            if (_closed || generation != _generation)
                return;
        bool ready = false;
        if (RenderingServer.GetRenderingDevice() is { } device)
        {
            var view = RenderingServer.TextureGetRdTexture(wrapper);
            if (view.IsValid && device.TextureIsValid(view))
            {
                using var format = device.TextureGetFormat(view);
                var usage = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.ColorAttachmentBit;
                ready = format.TextureType == RenderingDevice.TextureType.Type2D
                    && format.Width == (uint)size.X && format.Height == (uint)size.Y
                    && (format.UsageBits & usage) == usage;
            }
        }
        lock (_gate)
        {
            if (_closed || generation != _generation)
                return;
            _bindingReady = ready;
            if (!ready)
                _failed = true;
        }
        if (!ready)
            LumoraLogger.Warn("EyeMirror: texture binding failed, the window renders its own view instead");
    }

    // queued behind the texture swap, so the render thread lets go of the old one first
    private static void Free(Rid texture, Texture2Drd? resource = null)
    {
        if (RenderingServer.GetRenderingDevice() is not { } device)
            return;
        void Release()
        {
            if (resource != null)
            {
                resource.TextureRdRid = default;
                resource.Dispose();
            }
            if (texture.IsValid)
                device.FreeRid(texture);
        }
        if (RenderingServer.IsOnRenderThread())
            Release();
        else
            RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    public override void _EnterTree()
    {
        lock (_gate)
        {
            _closed = false;
            _failed = false;
        }
        base._EnterTree();
    }

    public override void _ExitTree()
    {
        Stop();
        _asked = default;
        Rid pending;
        lock (_gate)
        {
            _closed = true;
            ++_generation;
            _bindingReady = false;
            pending = _made;
            _made = default;
            _madeReady = false;
        }
        if (pending.IsValid)
            Free(pending);
        if (_picture != null)
            _picture.Texture = null;
        // the old wrapper stays on the render queue until its pending bind has finished - xlinka
        if (_texture != null || _rdTexture.IsValid)
            Free(_rdTexture, _texture);
        _texture = null;
        _textureRid = default;
        _rdTexture = default;
        base._ExitTree();
    }
}
