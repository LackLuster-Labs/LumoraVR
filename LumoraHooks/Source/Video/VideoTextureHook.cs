// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Media;
using Lumora.Godot.Helpers;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks.Video;

// the core can call Load/UpdateState/SetVolume from the world thread so anything touching godot defers to main
// decoder threads never touch a godot object, publish through the backends Tick which only runs here -xlinka
[ImplementableHook(typeof(VideoTexture))]
public sealed partial class VideoTextureHook : AssetHook, IVideoTextureAssetHook, IGodotTexture, IVideoFrameTarget
{
    private const double FirstFrameTimeoutSeconds = 20.0;

    private readonly object _requestSync = new();

    private ImageTexture? _imageTexture;
    private Image? _image;

    // UNSEEN FRAMES STAY ON THE DECODER
    // first frame always goes up so the texture is valid from the start. sound plays regardless -xlinka
    private readonly TextureViewers _viewers = new();
    private const float FullRateShare = 0.5f;
    private const double FullRateFramesPerSecond = 60.0;
    private const double MinFramesPerSecond = 15.0;
    private Texture2D? _presented;

    private IVideoDecoderBackend? _backend;
    private VideoProcessNode? _processNode;

    private LoadRequest? _pendingRequest;
    private double _loadStartSeconds;
    private bool _sawFirstFrame;
    private bool _sawReady;
    private bool _timedOut;
    private volatile bool _unloaded;

    private bool _wantPlay = true;
    private bool _wantLoop;
    private double _wantPosition;
    private float _wantSpeed = 1f;
    private float _volume = 1f;
    private int? _audioTrack;
    private int? _subtitleTrack;
    private IVideoAudioSink? _sink;

    public VideoFilterMode Filter { get; private set; } = VideoFilterMode.Bilinear;
    public int AnisotropicLevel { get; private set; }
    public TextureWrapMode WrapU { get; private set; } = TextureWrapMode.Clamp;
    public TextureWrapMode WrapV { get; private set; } = TextureWrapMode.Clamp;

    public int VideoWidth { get; private set; }
    public int VideoHeight { get; private set; }

    public Texture2D? GodotTexture2D => _presented != null && GodotObject.IsInstanceValid(_presented) ? _presented : null;

    public bool IsValid => GodotTexture2D != null;

    public float ClockDrift => _backend?.ClockDrift ?? 0f;
    public VideoStats Stats => _backend?.Stats ?? default;

    public event Action<VideoReadyInfo>? Ready;
    public event Action<VideoTrackState>? TracksChanged;
    public event Action? TextureChanged;
    public event Action<string>? Failed;

    private sealed record LoadRequest(string Source, string? AudioSource, string? ForceEngine, string? Mime, int? AudioTrackIndex, bool IsStream, bool IsLive, int MaxWidth, int MaxHeight, VideoSourceHints Hints);

    public void Load(string source, string? audioSource, string? forceEngine, string? mime, int? audioTrackIndex, bool isStream, bool isLive, int maxWidth, int maxHeight, VideoSourceHints? hints)
    {
        lock (_requestSync)
        {
            _unloaded = false;
            _pendingRequest = new LoadRequest(source ?? string.Empty, audioSource, forceEngine, mime, audioTrackIndex, isStream, isLive, maxWidth, maxHeight, hints ?? VideoSourceHints.None);
        }
        _audioTrack = audioTrackIndex;
        Callable.From(StartPendingLoad).CallDeferred();
    }

    public void UpdateState(bool play, bool loop, double position, float speed)
    {
        _wantPlay = play;
        _wantLoop = loop;
        _wantPosition = position;
        _wantSpeed = speed;
        _backend?.UpdateState(play, loop, position, speed);
    }

    public void SetVolume(float volume)
    {
        _volume = volume;
        _backend?.SetVolume(volume);
    }

    public void SetAudioTrack(int? index)
    {
        _audioTrack = index;
        _backend?.SetAudioTrack(index);
    }

    public void SetSubtitleTrack(int? index)
    {
        _subtitleTrack = index;
        _backend?.SetSubtitleTrack(index);
    }

    public void SetAudioSink(IVideoAudioSink? sink)
    {
        _sink = sink;
        _backend?.SetAudioSink(sink);
    }

    public void SetTextureProperties(VideoFilterMode filter, int anisotropicLevel, TextureWrapMode wrapU, TextureWrapMode wrapV)
    {
        Filter = filter;
        AnisotropicLevel = anisotropicLevel;
        WrapU = wrapU;
        WrapV = wrapV;
    }

    // ITextureAssetHook, a provider can push a poster or placeholder into the decoders texture so a panel shows
    // something before the first frame
    public void UploadData(byte[] pixels, int width, int height, bool hasMipmaps)
    {
        if (pixels == null || pixels.Length == 0) return;
        Callable.From(() => BuildFromUpload(pixels, width, height)).CallDeferred();
    }

    // nothing to wait on, the asset is usable as an empty texture from creation
    public System.Threading.Tasks.Task WaitForUploadAsync() => System.Threading.Tasks.Task.CompletedTask;

    public void SetWrapMode(TextureWrapMode wrapU, TextureWrapMode wrapV)
    {
        WrapU = wrapU;
        WrapV = wrapV;
    }

    public override void Unload()
    {
        lock (_requestSync)
        {
            _unloaded = true;
            _pendingRequest = null;
        }

        var backend = _backend;
        var node = _processNode;
        var texture = _imageTexture;
        var converter = _converter;
        var planesView = _planesView;
        var planesTexture = _planesTexture;
        var planesImageTexture = _planesImageTexture;
        _converter = null;
        _converterRect = null;
        _converterMaterial = null;
        _boundPlanes = null;
        _planesView = null;
        _planesTexture = default;
        _planesUpdatable = false;
        _planesImage = null;
        _planesImageTexture = null;
        _backend = null;
        _processNode = null;
        _imageTexture = null;
        _image = null;
        _presented = null;

        Callable.From(() =>
        {
            backend?.Stop();
            backend?.Dispose();
            if (node != null && GodotObject.IsInstanceValid(node))
                node.QueueFree();
            texture?.Dispose();
            FreePlanes(converter, planesView, planesTexture, planesImageTexture);
        }).CallDeferred();
    }

    // MAIN THREAD

    private void StartPendingLoad()
    {
        LoadRequest? request;
        lock (_requestSync)
        {
            // Unload can land between the request and this deferred call, a decoder started for a gone asset leaks
            // the whole bloody pipeline -xlinka
            request = _unloaded ? null : _pendingRequest;
            _pendingRequest = null;
        }
        // a server never starts a decoder, libVLC included - xlinka
        if (request == null || Lumora.Core.Engine.IsDedicatedServer) return;

        var previous = _backend;
        _backend = null;
        if (previous != null)
        {
            previous.Ready -= OnBackendReady;
            previous.Failed -= OnBackendFailed;
            previous.TracksChanged -= OnBackendTracksChanged;
            previous.Stop();
            previous.Dispose();
        }

        _sawFirstFrame = false;
        _sawReady = false;
        _timedOut = false;
        _loadStartSeconds = global::Godot.Time.GetTicksMsec() / 1000.0;

        var host = EnsureProcessNode();
        if (host == null)
        {
            OnBackendFailed("no scene tree to host the decoder");
            return;
        }

        var backend = CreateBackend(request, host, out var source);
        if (backend == null)
            return;

        backend.Ready += OnBackendReady;
        backend.Failed += OnBackendFailed;
        backend.TracksChanged += OnBackendTracksChanged;
        _backend = backend;

        backend.SetAudioSink(_sink);
        backend.SetVolume(_volume);
        backend.UpdateState(_wantPlay, _wantLoop, _wantPosition, _wantSpeed);
        backend.Open(source, request.AudioSource, _audioTrack, _subtitleTrack, request.IsStream, request.IsLive, request.MaxWidth, request.MaxHeight, request.Hints);
    }

    // local:// is sealed and only opens through a decrypting stream. libVLC reads that, Theora needs a path, so
    // libVLC
    // no libVLC means the store keeps Theora plain (LocalDB.KeepsTheoraPlain) and Theora gets its file
    private IVideoDecoderBackend? CreateBackend(LoadRequest request, Node host, out string source)
    {
        source = request.Source;
        bool stored = request.Source.StartsWith("local://", StringComparison.Ordinal);
        bool isOgg = HasOggExtension(request.Source) || string.Equals(request.Mime, "video/ogg", StringComparison.OrdinalIgnoreCase);
        // Theora only opens files on this machine, and an .ogg is nearly always sound with no picture in it
        bool remote = !stored && request.Source.Contains("://", StringComparison.Ordinal) && !request.Source.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
        bool soundOnly = HasExtension(request.Source, ".ogg") && request.ForceEngine != MediaServices.EngineNative;
        bool wantsLibVlc = request.ForceEngine == MediaServices.EngineLibVlc || !isOgg || stored || remote || soundOnly;

        if (!wantsLibVlc)
            return new TheoraBackend(host);

#if GODOT_PC
        if (LibVlcRuntime.IsAvailable)
            return new LibVlcBackend();
        string reason = LibVlcRuntime.UnavailableReason ?? "not initialised";
#else
        const string reason = "this platform has no libVLC build";
#endif
        if (isOgg && !stored)
            return new TheoraBackend(host);
        if (isOgg && stored)
        {
            var path = Lumora.Core.Engine.Current?.LocalDB?.GetFilePath(request.Source);
            if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path) && !Lumora.Nexus.Storage.SealedFile.IsSealed(path))
            {
                source = path!;
                return new TheoraBackend(host);
            }
            OnBackendFailed($"a stored video plays through a decrypting stream, and the built-in decoder here only opens files ({reason})");
            return null;
        }

        OnBackendFailed($"libVLC unavailable: {reason}");
        return null;
    }

    private static bool HasOggExtension(string source) => HasExtension(source, ".ogv") || HasExtension(source, ".ogg");

    private static bool HasExtension(string source, string extension)
    {
        if (string.IsNullOrEmpty(source)) return false;
        string path = source;
        int query = path.IndexOfAny(new[] { '?', '#' });
        if (query >= 0)
            path = path.Substring(0, query);
        return path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
    }

    private Node? EnsureProcessNode()
    {
        if (_processNode != null && GodotObject.IsInstanceValid(_processNode))
            return _processNode;

        if (global::Godot.Engine.GetMainLoop() is not SceneTree tree || tree.Root == null)
            return null;

        // under the scene tree root not a world, assets outlive worlds and a decoder stopped with a backgrounded world desyncs
        _processNode = new VideoProcessNode(this)
        {
            Name = "VideoDecoder",
            ProcessMode = Node.ProcessModeEnum.Always,
        };
        tree.Root.AddChild(_processNode);
        return _processNode;
    }

    internal void Tick()
    {
        var backend = _backend;
        if (backend == null) return;

        try
        {
            backend.Tick(this);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"VideoTextureHook: decoder tick failed: {ex.Message}");
        }

        if (_timedOut || _sawFirstFrame || _sawReady) return;
        if (global::Godot.Time.GetTicksMsec() / 1000.0 - _loadStartSeconds < FirstFrameTimeoutSeconds) return;

        _timedOut = true;
        OnBackendFailed($"no video after {FirstFrameTimeoutSeconds:0} s");
    }

    double IVideoFrameTarget.FrameInterval
    {
        get
        {
            if (!_sawFirstFrame)
                return 0.0;
            if (!_viewers.InView(asset))
                return -1.0;
            float share = _viewers.LargestShare;
            if (share >= FullRateShare)
                return 0.0;
            return 1.0 / System.Math.Max(MinFramesPerSecond, FullRateFramesPerSecond * share / FullRateShare);
        }
    }

    // COLOUR IS PUT BACK TOGETHER ON THE CARD.
    private const string PlaneShaderCode = @"shader_type canvas_item;
uniform sampler2D planes : filter_linear;
uniform vec2 picture = vec2(1.0);
uniform float luma_lines = 1.0;
uniform bool bt709 = true;
void fragment() {
	vec2 size = vec2(textureSize(planes, 0));
	vec2 p = UV * picture;
	vec2 luma = vec2(p.x, min(p.y, picture.y - 0.5));
	vec2 c = clamp(p * 0.5, vec2(0.5), ceil(picture * 0.5) - 0.5);
	vec2 cu = vec2(c.x, luma_lines + c.y);
	float y = (texture(planes, luma / size).r - 16.0 / 255.0) * (255.0 / 219.0);
	float u = (texture(planes, cu / size).r - 0.5) * (255.0 / 224.0);
	float v = (texture(planes, (cu + vec2(size.x * 0.5, 0.0)) / size).r - 0.5) * (255.0 / 224.0);
	vec3 rgb = bt709
		? vec3(y + 1.5748 * v, y - 0.1873 * u - 0.4681 * v, y + 1.8556 * u)
		: vec3(y + 1.402 * v, y - 0.344136 * u - 0.714136 * v, y + 1.772 * u);
	COLOR = vec4(clamp(rgb, 0.0, 1.0), 1.0);
}
";
    private static readonly StringName PlanesParam = "planes";
    private static readonly StringName PictureParam = "picture";
    private static readonly StringName LumaLinesParam = "luma_lines";
    private static readonly StringName Bt709Param = "bt709";
    // passed instead of null since GodotSharp makes a fucking temp array per call that nothing keeps alive
    private static readonly global::Godot.Collections.Array<byte[]> NoLayers = new();
    private static Shader? s_planeShader;

    private SubViewport? _converter;
    private ColorRect? _converterRect;
    private ShaderMaterial? _converterMaterial;
    private Texture2D? _boundPlanes;
    private Texture2Drd? _planesView;
    // a backends texture is ours to free once a newer one replaces it, one made here for main-thread uploads gets
    // updated in place
    private Rid _planesTexture;
    private bool _planesUpdatable;
    private int _planesWidth;
    private int _planesHeight;
    private Image? _planesImage;
    private ImageTexture? _planesImageTexture;
    private int _layoutWidth;
    private int _layoutHeight;
    private int _layoutPitch;
    private int _layoutLumaLines;

    void IVideoFrameTarget.PresentPlanes(Rid texture, int width, int height, int pitch, int lumaLines, int chromaLines)
    {
        var device = RenderingServer.GetRenderingDevice();
        if (device == null || !texture.IsValid)
            return;
        if (width <= 0 || height <= 0 || pitch <= 0 || lumaLines <= 0 || chromaLines <= 0
            || !EnsureConverter(width, height, pitch, lumaLines))
        {
            RenderThread.Free(device, texture);
            return;
        }

        var previous = _planesTexture;
        _planesTexture = texture;
        _planesUpdatable = false;
        _planesView ??= new Texture2Drd();
        _planesView.TextureRdRid = texture;
        BindPlanes(_planesView);
        if (previous.IsValid && previous != texture)
            RenderThread.Free(device, previous);
        ShowPlanes(width, height);
    }

    void IVideoFrameTarget.SubmitPlanes(ReadOnlySpan<byte> planes, int width, int height, int pitch, int lumaLines, int chromaLines)
    {
        if (width <= 0 || height <= 0 || pitch <= 0 || lumaLines <= 0 || chromaLines <= 0)
            return;
        int rows = lumaLines + chromaLines;
        if (planes.Length < pitch * rows)
            return;
        if (_sawFirstFrame && ((IVideoFrameTarget)this).FrameInterval < 0.0)
            return;

        try
        {
            if (!EnsureConverter(width, height, pitch, lumaLines))
                return;
            UploadPlanes(planes.Slice(0, pitch * rows), pitch, rows);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"VideoTextureHook: plane upload failed: {ex.Message}");
            return;
        }
        ShowPlanes(width, height);
    }

    private void ShowPlanes(int width, int height)
    {
        _converter!.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        VideoWidth = width;
        VideoHeight = height;
        _sawFirstFrame = true;
        Present(_converter.GetTexture());
    }

    private void BindPlanes(Texture2D texture)
    {
        if (ReferenceEquals(_boundPlanes, texture))
            return;
        _boundPlanes = texture;
        _converterMaterial!.SetShaderParameter(PlanesParam, texture);
    }

    // uniforms only change with the picture size, not per frame
    private bool EnsureConverter(int width, int height, int pitch, int lumaLines)
    {
        if (_converter == null || !GodotObject.IsInstanceValid(_converter))
        {
            var host = EnsureProcessNode();
            if (host == null)
                return false;
            s_planeShader ??= new Shader { Code = PlaneShaderCode };
            _converterMaterial = new ShaderMaterial { Shader = s_planeShader };
            _converterRect = new ColorRect { Material = _converterMaterial };
            _converter = new SubViewport
            {
                Name = "VideoPlanes",
                Disable3D = true,
                TransparentBg = false,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            };
            _converter.AddChild(_converterRect);
            host.AddChild(_converter);
            _boundPlanes = null;
            _layoutWidth = 0;
        }
        if (_layoutWidth == width && _layoutHeight == height && _layoutPitch == pitch && _layoutLumaLines == lumaLines)
            return true;

        _layoutWidth = width;
        _layoutHeight = height;
        _layoutPitch = pitch;
        _layoutLumaLines = lumaLines;
        var size = new Vector2I(width, height);
        if (_converter.Size != size)
            _converter.Size = size;
        _converterRect!.Size = new Vector2(width, height);
        _converterMaterial!.SetShaderParameter(PictureParam, new Vector2(width, height));
        _converterMaterial.SetShaderParameter(LumaLinesParam, (float)lumaLines);
        _converterMaterial.SetShaderParameter(Bt709Param, height >= 720);
        return true;
    }

    // main thread, planes go into our own texture in place
    private void UploadPlanes(ReadOnlySpan<byte> planes, int pitch, int rows)
    {
        var device = RenderingServer.GetRenderingDevice();
        if (device != null)
        {
            if (_planesUpdatable && _planesTexture.IsValid && _planesWidth == pitch && _planesHeight == rows)
            {
                UpdateOnDevice(device, _planesTexture, planes);
                return;
            }
            var format = new RDTextureFormat
            {
                Format = RenderingDevice.DataFormat.R8Unorm,
                Width = (uint)pitch,
                Height = (uint)rows,
                UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
            };
            var view = new RDTextureView();
            var created = device.TextureCreate(format, view, NoLayers);
            GC.KeepAlive(format);
            GC.KeepAlive(view);
            GC.KeepAlive(NoLayers);
            if (!created.IsValid)
                throw new InvalidOperationException("no device texture for the planes");
            UpdateOnDevice(device, created, planes);
            var previous = _planesTexture;
            _planesTexture = created;
            _planesUpdatable = true;
            _planesWidth = pitch;
            _planesHeight = rows;
            _planesView ??= new Texture2Drd();
            _planesView.TextureRdRid = created;
            BindPlanes(_planesView);
            if (previous.IsValid)
                RenderThread.Free(device, previous);
            return;
        }

        if (_planesImage != null && _planesImageTexture != null && _planesWidth == pitch && _planesHeight == rows)
        {
            _planesImage.SetData(pitch, rows, false, Image.Format.L8, planes);
            _planesImageTexture.Update(_planesImage);
            return;
        }
        _planesImage = Image.CreateFromData(pitch, rows, false, Image.Format.L8, planes);
        _planesImageTexture = ImageTexture.CreateFromImage(_planesImage);
        _planesWidth = pitch;
        _planesHeight = rows;
        BindPlanes(_planesImageTexture);
    }

    // the device only takes an update on the bloody render thread, so off it the planes get copied and sent there.
    // into one buffer once the last send has landed, a fresh one if it hasnt
    private byte[]? _sendBuffer;
    private int _sendBusy;

    private void UpdateOnDevice(RenderingDevice device, Rid texture, ReadOnlySpan<byte> planes)
    {
        if (RenderingServer.IsOnRenderThread())
        {
            device.TextureUpdate(texture, 0, planes);
            return;
        }
        bool own = System.Threading.Interlocked.CompareExchange(ref _sendBusy, 1, 0) == 0;
        byte[] buffer;
        if (own)
        {
            if (_sendBuffer == null || _sendBuffer.Length != planes.Length)
                _sendBuffer = new byte[planes.Length];
            buffer = _sendBuffer;
        }
        else
        {
            buffer = new byte[planes.Length];
        }
        planes.CopyTo(buffer);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            device.TextureUpdate(texture, 0, buffer);
            if (own)
                System.Threading.Volatile.Write(ref _sendBusy, 0);
        }));
    }

    private static void FreePlanes(SubViewport? converter, Texture2Drd? view, Rid texture, ImageTexture? imageTexture)
    {
        if (converter != null && GodotObject.IsInstanceValid(converter))
            converter.QueueFree();
        if (view != null && GodotObject.IsInstanceValid(view))
        {
            view.TextureRdRid = new Rid();
            view.Dispose();
        }
        if (texture.IsValid)
            RenderThread.Free(RenderingServer.GetRenderingDevice(), texture);
        imageTexture?.Dispose();
    }

    void IVideoFrameTarget.PresentTexture(Texture2D? texture, int width, int height)
    {
        if (texture == null || !GodotObject.IsInstanceValid(texture)) return;
        VideoWidth = width;
        VideoHeight = height;
        _sawFirstFrame = true;
        Present(texture);
    }

    // TextureChanged means bind a different object not new pixels, pixels go into the same ImageTexture in place
    // first frame is the exception, Ready fires once the size is known before decode so a material bound then keeps
    // its white fallback till notified -xlinka
    private void Present(Texture2D? texture)
    {
        bool changed = !ReferenceEquals(_presented, texture);
        _presented = texture;
        if (changed)
            TextureChanged?.Invoke();
    }

    private void BuildFromUpload(byte[] pixels, int width, int height)
    {
        try
        {
            Image image;
            if (width > 0 && height > 0 && pixels.Length == width * height * 4)
            {
                image = Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
            }
            else
            {
                image = new Image();
                if (image.LoadPngFromBuffer(pixels) != Error.Ok && image.LoadJpgFromBuffer(pixels) != Error.Ok)
                {
                    LumoraLogger.Warn("VideoTextureHook: UploadData could not decode the supplied image");
                    return;
                }
            }

            _image = image;
            Adopt(image);
            VideoWidth = image.GetWidth();
            VideoHeight = image.GetHeight();
            Present(_imageTexture);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"VideoTextureHook: UploadData failed: {ex.Message}");
        }
    }

    private void Adopt(Image image)
    {
        if (_imageTexture == null || !GodotObject.IsInstanceValid(_imageTexture))
            _imageTexture = ImageTexture.CreateFromImage(image);
        else
            _imageTexture.SetImage(image);
    }

    private void OnBackendReady(VideoReadyInfo info)
    {
        _sawReady = true;
        if (info.Width > 0) VideoWidth = info.Width;
        if (info.Height > 0) VideoHeight = info.Height;
        Ready?.Invoke(info);
    }

    private void OnBackendFailed(string reason)
    {
        // the first frame timer would write over the real reason later
        _timedOut = true;
        Failed?.Invoke(reason);
    }

    private void OnBackendTracksChanged(VideoTrackState state) => TracksChanged?.Invoke(state);

    private sealed partial class VideoProcessNode : Node
    {
        private readonly VideoTextureHook _hook;
        public VideoProcessNode(VideoTextureHook hook) => _hook = hook;
        public VideoProcessNode() => _hook = null!;

        public override void _Process(double delta)
        {
            using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("VideoTextureHook");
            _hook?.Tick();
        }
    }
}
