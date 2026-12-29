// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Source.Godot.Rendering;

// batch these reads on the render thread so main never waits for the current draw - xlinka
// separate-thread readings lag one or two frames, same-thread reads are immediate - xlinka
internal sealed class ViewportReadings
{
    private readonly Rid _viewport;
    private readonly bool _counts;
    private readonly Callable _read;
    private readonly object _gate = new();
    private int _queued;

    private double _cpuMs, _gpuMs;
    private long _drawsVisible, _drawsShadow, _drawsCanvas, _objectsVisible, _objectsShadow;

    // debug-only empty compositor effects timestamp Forward+ pass boundaries without requesting buffers - xlinka
    // Mobile splits passes around effects so skip them there, missing timings are -1 - xlinka
    public const int PassCount = 6;
    private static readonly RenderingServer.CompositorEffectCallbackType[] PassStamps =
    {
        RenderingServer.CompositorEffectCallbackType.PreOpaque,
        RenderingServer.CompositorEffectCallbackType.PostOpaque,
        RenderingServer.CompositorEffectCallbackType.PostSky,
        RenderingServer.CompositorEffectCallbackType.PreTransparent,
        RenderingServer.CompositorEffectCallbackType.PostTransparent,
    };
    private static readonly string[] PassMarks = { "lumora_pass_0", "lumora_pass_1", "lumora_pass_2", "lumora_pass_3", "lumora_pass_4" };
    private static Rid _passCompositor;
    private static bool _passesRefused;
    private static Camera3D? _passCamera;
    private readonly double[] _passMs = { -1, -1, -1, -1, -1, -1 };
    private readonly ulong[] _passStamp = new ulong[5];

    // main readings only
    public bool Passes { get; set; }

    public double PassMs(int pass) { lock (_gate) return _passMs[pass]; }

    private static FlashLimiter? _limiter;
    private static Rid _filter;
    private static readonly Rid[] Stamps = new Rid[PassStamps.Length];
    private static bool _timing, _filtering;

    // Camera has one compositor slot. Keep timing probes and the local filter on the same stack.
    public static void FollowCamera(Camera3D? camera, bool timing, bool filtering)
    {
        if (!GodotObject.IsInstanceValid(camera)) camera = null;
        if (_passesRefused || (ReferenceEquals(camera, _passCamera) && timing == _timing && filtering == _filtering))
            return;
        if (!_passCompositor.IsValid)
        {
            if (!timing && !filtering) return;
            if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus")
            {
                _passesRefused = true;
                return;
            }
            _passCompositor = RenderingServer.CompositorCreate();
        }
        if (_passCamera != camera && GodotObject.IsInstanceValid(_passCamera))
            RenderingServer.CameraSetCompositor(_passCamera!.GetCameraRid(), default);
        if (filtering && (!_filtering || _passCamera != camera))
        {
            _limiter ??= new FlashLimiter();
            _limiter.Reset();
        }
        if (timing != _timing || filtering != _filtering)
        {
            var effects = new global::Godot.Collections.Array<Rid>();
            for (int i = 0; timing && i < PassStamps.Length; i++)
            {
                if (!Stamps[i].IsValid)
                {
                    Stamps[i] = RenderingServer.CompositorEffectCreate();
                    string mark = PassMarks[i];
                    RenderingServer.CompositorEffectSetCallback(Stamps[i], PassStamps[i],
                        Callable.From<int, int>((_, _) => RenderingServer.GetRenderingDevice()?.CaptureTimestamp(mark)));
                }
                effects.Add(Stamps[i]);
            }
            if (filtering)
            {
                if (!_filter.IsValid)
                {
                    _filter = RenderingServer.CompositorEffectCreate();
                    RenderingServer.CompositorEffectSetFlag(_filter, RenderingServer.CompositorEffectFlags.AccessResolvedColor, true);
                    RenderingServer.CompositorEffectSetCallback(_filter, RenderingServer.CompositorEffectCallbackType.PostTransparent,
                        Callable.From<int, RenderData>(_limiter!.Render));
                }
                effects.Add(_filter);
            }
            RenderingServer.CompositorSetCompositorEffects(_passCompositor, effects);
        }
        _passCamera = camera;
        _timing = timing;
        _filtering = filtering;
        if (camera != null)
            RenderingServer.CameraSetCompositor(camera.GetCameraRid(), timing || filtering ? _passCompositor : default);
    }

    public static void ReleaseCamera()
    {
        if (!_passCompositor.IsValid) return;
        FollowCamera(null, false, false);
        RenderingServer.FreeRid(_passCompositor);
        if (_filter.IsValid) RenderingServer.FreeRid(_filter);
        foreach (var stamp in Stamps)
            if (stamp.IsValid) RenderingServer.FreeRid(stamp);
        System.Array.Clear(Stamps);
        _filter = _passCompositor = default;
        if (_limiter != null)
            RenderingServer.CallOnRenderThread(Callable.From(_limiter.Release));
        _limiter = null;
    }

    // counts = draw calls and objects too, not only the measured times
    public ViewportReadings(Rid viewport, bool counts)
    {
        _viewport = viewport;
        _counts = counts;
        _read = Callable.From(Read);
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
    }

    public Rid Viewport => _viewport;

    public double CpuMs { get { lock (_gate) return _cpuMs; } }
    public double GpuMs { get { lock (_gate) return _gpuMs; } }
    public long DrawsVisible { get { lock (_gate) return _drawsVisible; } }
    public long DrawsShadow { get { lock (_gate) return _drawsShadow; } }
    public long DrawsCanvas { get { lock (_gate) return _drawsCanvas; } }
    public long ObjectsVisible { get { lock (_gate) return _objectsVisible; } }
    public long ObjectsShadow { get { lock (_gate) return _objectsShadow; } }

    public void Refresh()
    {
        if (System.Threading.Interlocked.Exchange(ref _queued, 1) == 1)
            return;
        if (RenderingServer.IsOnRenderThread())
            Read();
        else
            RenderingServer.CallOnRenderThread(_read);
    }

    private void Read()
    {
        double cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewport);
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport);
        long drawsVisible = 0, drawsShadow = 0, drawsCanvas = 0, objectsVisible = 0, objectsShadow = 0;
        if (_counts)
        {
            drawsVisible = RenderingServer.ViewportGetRenderInfo(_viewport,
                RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
            drawsShadow = RenderingServer.ViewportGetRenderInfo(_viewport,
                RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
            drawsCanvas = RenderingServer.ViewportGetRenderInfo(_viewport,
                RenderingServer.ViewportRenderInfoType.Canvas, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
            objectsVisible = RenderingServer.ViewportGetRenderInfo(_viewport,
                RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.ObjectsInFrame);
            objectsShadow = RenderingServer.ViewportGetRenderInfo(_viewport,
                RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.ObjectsInFrame);
        }
        if (Passes)
            ReadPasses();
        lock (_gate)
        {
            _cpuMs = cpu;
            _gpuMs = gpu;
            _drawsVisible = drawsVisible;
            _drawsShadow = drawsShadow;
            _drawsCanvas = drawsCanvas;
            _objectsVisible = objectsVisible;
            _objectsShadow = objectsShadow;
        }
        System.Threading.Volatile.Write(ref _queued, 0);
    }

    private string? _beginMark, _endMark;

    // render thread. the devices last finished frame, stamps in the order the GPU took them, nanoseconds
    private void ReadPasses()
    {
        System.Span<double> ms = stackalloc double[PassCount];
        ms.Fill(-1.0);
        var rd = RenderingServer.GetRenderingDevice();
        if (rd != null)
        {
            _beginMark ??= "vp_begin_" + _viewport.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _endMark ??= "vp_end_" + _viewport.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            System.Array.Clear(_passStamp);
            ulong begin = 0, end = 0;
            uint count = rd.GetCapturedTimestampsCount();
            for (uint i = 0; i < count; i++)
            {
                string name = rd.GetCapturedTimestampName(i);
                if (begin == 0)
                {
                    if (name == _beginMark)
                        begin = rd.GetCapturedTimestampGpuTime(i);
                    continue;
                }
                if (name == _endMark)
                {
                    end = rd.GetCapturedTimestampGpuTime(i);
                    break;
                }
                if (name.Length == 13 && name.StartsWith("lumora_pass_", System.StringComparison.Ordinal))
                {
                    int pass = name[12] - '0';
                    if (pass >= 0 && pass < _passStamp.Length && _passStamp[pass] == 0)
                        _passStamp[pass] = rd.GetCapturedTimestampGpuTime(i);
                }
            }
            if (begin != 0 && end != 0)
            {
                for (int k = 0; k < PassCount; k++)
                {
                    ulong from = k == 0 ? begin : _passStamp[k - 1];
                    ulong to = k == PassCount - 1 ? end : _passStamp[k];
                    if (from != 0 && to >= from)
                        ms[k] = (to - from) / 1_000_000.0;
                }
            }
        }
        lock (_gate)
        {
            for (int k = 0; k < PassCount; k++)
                _passMs[k] = ms[k];
        }
    }
}
