// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

#if GODOT_PC
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using LibVLCSharp.Shared;
using Lumora.Core.Media;
using Lumora.Godot.Helpers;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks.Video;

// libVLC calls back on its own bloody threads. Tick on main is the only publishing point, nothing else touches godot -xlinka
public sealed class LibVlcBackend : IVideoDecoderBackend
{
    private const int MaxDimension = 4096;

    // PICTURES COME OUT AS PLANES
    // I420 = one luma byte per pixel, one byte of each chroma per 2x2 block, 1.5 bytes a pixel vs 4 for RGB
    // frames go up from the main thread and RGB costs most of 3 ms a frame at 1080p. the GPU recombines colour -xlinka
    private static readonly byte[] ChromaI420 = { (byte)'I', (byte)'4', (byte)'2', (byte)'0' };

    private const double CatchUpAfterSeconds = 0.05;
    private const double PaceSlack = 0.85;

    private static readonly string[] LiveSchemes = { "rtsp", "rtmp", "rtmps", "rtp", "udp", "mms", "mmsh", "srt", "rist" };

    private readonly object _frameSync = new();

    private readonly MediaPlayer.LibVLCVideoFormatCb _formatCb;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _videoCleanupCb;
    private readonly MediaPlayer.LibVLCVideoLockCb _lockCb;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlockCb;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _displayCb;
    private readonly MediaPlayer.LibVLCAudioPlayCb _audioPlayCb;
    private readonly MediaPlayer.LibVLCAudioPauseCb _audioPauseCb;
    private readonly MediaPlayer.LibVLCAudioResumeCb _audioResumeCb;
    private readonly MediaPlayer.LibVLCAudioFlushCb _audioFlushCb;
    private readonly MediaPlayer.LibVLCAudioDrainCb _audioDrainCb;
    private readonly MediaPlayer.LibVLCAudioSetupCb _audioSetupCb;
    private readonly MediaPlayer.LibVLCAudioCleanupCb _audioCleanupCb;

    private LibVLC? _libvlc;
    private Media? _media;
    private MediaPlayer? _player;

    // libVLC holds _frameGate from its lock to its unlock callback while it writes and every read takes it, so
    // nothing reads a half-written frame
    private VideoFrameBuffer? _frame;
    private readonly SemaphoreSlim _frameGate = new(1, 1);
    // keep till the players gone, the decoder can still be writing into one, freed memory crashes the fucking runtime -xlinka
    private readonly List<VideoFrameBuffer> _retiredFrames = new();

    private RenderingDevice? _device;
    private readonly RDTextureView _deviceView = new();
    private volatile bool _deviceRefused;
    private bool _uploadedAny;
    private long _paceTicks;
    private long _lastUploadTicks;
    private long _lastDisplayTicks;
    private volatile bool _unsent;
    private volatile bool _catchUpQueued;
    // paused libVLC still re-displays its held picture about 14 times a second ffs. one upload is enough till
    // position or play state changes
    private volatile bool _paused;
    private volatile bool _pausedPictureSent;

    private struct DeviceFrame
    {
        public Rid Texture;
        public int Width;
        public int Height;
        public int Pitch;
        public int LumaLines;
        public int ChromaLines;
    }

    // handover to the main thread, the newest device picture not taken yet, the ones it replaced, sent from main to
    // the render thread to free since thats the only thread the device frees on, and a flag for a picture that has to
    // go up from main
    private readonly object _publishSync = new();
    private DeviceFrame _published;
    private bool _hasPublished;
    private readonly List<Rid> _superseded = new();
    private bool _mainFrameReady;
    private bool _closed;

    private int _frameWidth;
    private int _frameHeight;
    private int _visibleWidth;
    private int _visibleHeight;
    private volatile bool _sizeKnown;

    private IVideoAudioSink? _sink;
    private float _volume = 1f;
    private float[] _audioScratch = Array.Empty<float>();
    private short[] _audioBlock = Array.Empty<short>();

    // hold each block till due plus a small lead, push on arrival and it plays a second early and floods the ring -xlinka
    private readonly object _audioQueueSync = new object();
    private long _audioBlocksReceived;
    private long _audioBlocksPushed;
    private long _audioBlocksLate;
    private long _audioLastLeadMicro;
    private long _framesDisplayed;
    private double _audioLeadSeconds;
    private VLCState _lastState;
    private readonly Queue<PacedAudioBlock> _audioQueue = new Queue<PacedAudioBlock>();
    private readonly Stack<float[]> _audioPool = new Stack<float[]>();
    private const long AudioLeadMicroseconds = 60_000;
    private const long AudioBacklogMicroseconds = 4_000_000;

    // own release thread with a 4 ms sleep keeps audio within a few ms of due whatever the renderer does
    // releasing from the frame tick ties sound to the bloody frame rate, one main thread hitch holds every due block
    // back and the ring runs dry in a burst -xlinka
    private Thread? _releaseThread;
    private volatile bool _releaseRunning;

    private struct PacedAudioBlock
    {
        public long Pts;
        public float[] Data;
        public int Count;
    }
    private const int AudioSampleRate = 48000;

    // TRACK CHANNELS
    // a tracks own channels from three up, in the daft orders this libVLC hands them over, 5.1 as FL FR BL BR FC LFE,
    // 7.1 as FL FR SL SR BL BR FC LFE, quad as is
    // 3 and 5 channels go out as 5.1, 7 as 7.1, libVLC fills the gaps. one or two channels stay stereo
    // pushed on in device order, centre third, sub fourth -xlinka
    private volatile int _audioChannels = 2;

    private static readonly int[] FromVlc51 = { 0, 1, 4, 5, 2, 3 };
    private static readonly int[] FromVlc71 = { 0, 1, 6, 7, 4, 5, 2, 3 };

    private static uint ChannelMaskFor(int channels) => channels switch
    {
        4 => 0x33,
        6 => 0x3F,
        8 => 0x63F,
        _ => 0,
    };

    private volatile bool _parseDone;
    private volatile bool _parseSucceeded;
    private volatile bool _parseHasVideo;
    private volatile bool _endReached;
    private volatile bool _errored;
    private volatile bool _restarting;
    private volatile bool _disposed;
    private volatile bool _stopping;
    private volatile bool _isLive;
    private bool _declaredLive;
    private bool _slaved;
    private double _lastWantPosition;
    private double _lastWantSeconds;
    private string? _errorReason;

    private bool _wantPlay = true;
    private bool _wantLoop;
    private double _wantPosition;
    private float _wantSpeed = 1f;
    private bool _readyRaised;
    private bool _readyAudioOnly;
    private bool _readyClassified;
    private volatile int _lengthSeenMs;
    private long _firstFrameTicks;
    private const double UnclassifiedLiveAfterSeconds = 4.0;
    private bool _remote;
    private long _audioFirstSeenTicks;
    private const double RemoteAudioOnlyAfterSeconds = 5.0;
    private bool _firstFrameSeen;
    private readonly LibVlcTracks _tracks = new();
    private double _lastSeekSeconds;
    private const double MaxDeviationSeconds = 2.0;
    private const double SeekSettleSeconds = 5.0;
    private const double PlayCooloffSeconds = 2.0;
    private const double MaxSeekErrorSeconds = 30.0;
    private double _lastReportedPosition;
    private double _lastReportedAt;
    private double _lastReportedBeforeSeek;
    private double _lastReportedAtBeforeSeek;
    private double _lastSeekError;
    private double _playCooloffUntil;
    private volatile bool _seeking;
    private volatile bool _firstReportAfterSeek;
    private float _clockError;

    private string _source = string.Empty;
    // kept till media and player are gone, both still call into these callbacks
    private MediaInput? _input;
    private System.IO.Stream? _inputStream;

    public LibVlcBackend()
    {
        _formatCb = OnVideoFormat;
        _videoCleanupCb = OnVideoCleanup;
        _lockCb = OnVideoLock;
        _unlockCb = OnVideoUnlock;
        _displayCb = OnVideoDisplay;
        _audioPlayCb = OnAudioPlay;
        _audioPauseCb = OnAudioPause;
        _audioResumeCb = OnAudioResume;
        _audioFlushCb = OnAudioFlush;
        _audioDrainCb = OnAudioDrain;
        _audioSetupCb = OnAudioSetup;
        _audioCleanupCb = OnAudioCleanup;
    }

    public string EngineName => MediaServices.EngineLibVlc;

    public float ClockDrift => _clockError;

    public VideoStats Stats
    {
        get
        {
            var stats = new VideoStats
            {
                VideoFrames = Interlocked.Read(ref _framesDisplayed),
                WantedSeconds = _wantPosition,
                State = _lastState.ToString(),
            };
            lock (_audioQueueSync)
            {
                stats.AudioBlocks = _audioBlocksReceived;
                stats.AudioBlocksPushed = _audioBlocksPushed;
                stats.AudioBlocksLate = _audioBlocksLate;
                stats.AudioQueued = _audioQueue.Count;
                stats.AudioLeadSeconds = _audioLeadSeconds;
            }
            double reportedAt = _lastReportedAt;
            stats.DecoderSeconds = reportedAt > 0.0
                ? EstimatedPosition(global::Godot.Time.GetTicksMsec() / 1000.0, _wantSpeed <= 0f ? 1f : _wantSpeed)
                : -1.0;
            return stats;
        }
    }

    public event Action<VideoReadyInfo>? Ready;
    public event Action<string>? Failed;
    public event Action<VideoTrackState>? TracksChanged;

    public void Open(string source, string? audioSource, int? audioTrackIndex, int? subtitleTrackIndex, bool isStream, bool isLive, int maxWidth, int maxHeight, VideoSourceHints hints)
    {
        _source = source ?? string.Empty;
        _tracks.Reset(audioTrackIndex, subtitleTrackIndex, hints);
        // declared live is final. libVLC reports the DVR window as a live HLS playlists length ffs, re-enabling the
        // chase and every corrective seek re-opens the playlist for two frames -xlinka
        _declaredLive = isLive || IsLiveScheme(_source);
        _isLive = _declaredLive;
        _slaved = !string.IsNullOrEmpty(audioSource);
        _lastWantSeconds = 0;
        _lastReportedPosition = 0.0;
        _lastReportedAt = 0.0;
        _lastReportedBeforeSeek = 0.0;
        _lastReportedAtBeforeSeek = 0.0;
        _lastSeekError = 0.0;
        _seeking = false;
        _firstReportAfterSeek = false;
        _playCooloffUntil = 0.0;
        _readyClassified = false;
        _lengthSeenMs = 0;
        _firstFrameTicks = 0;
        // a stream with its playlist on disk, master written by the resolver, is still remote. the picture comes over
        // the network so never judge it like a local file
        _remote = isStream || LooksRemote(_source);
        _audioFirstSeenTicks = 0;
        _readyAudioOnly = false;
        _device = RenderingServer.GetRenderingDevice();

        _libvlc = LibVlcRuntime.Instance;
        if (_libvlc == null)
        {
            Fail($"libVLC unavailable: {LibVlcRuntime.UnavailableReason ?? "not initialised"}");
            return;
        }

        try
        {
            var options = new List<string>();
            if (isStream || _isLive || LooksRemote(_source))
            {
                // 1 s of buffer stops a stream stuttering on every network hiccup, the transport chase absorbs the latency
                options.Add(":network-caching=1000");
                options.Add(":live-caching=1000");
            }
            else
            {
                options.Add(":file-caching=300");
            }
            options.Add(":no-video-title-show");
            // subtitles start off whatever the file flags as default, libVLC just turns those on by itself otherwise, cheers
            options.Add(":sub-language=none");

            // DASH-split services give picture and sound as two URLs, annoyingly. libVLC takes the second as an input
            // slave and syncs on timestamps, the sink only ever sees one input
            if (!string.IsNullOrEmpty(audioSource))
                options.Add(":input-slave=" + audioSource);

            if (maxWidth > 0)
                options.Add($":adaptive-maxwidth={maxWidth}");
            if (maxHeight > 0)
                options.Add($":adaptive-maxheight={maxHeight}");

            if (IsStored(_source))
            {
                // sealed in the asset db so libVLC reads through read/seek callbacks on a decrypting stream a chunk
                // at a time, nothing plain ever hits disk -xlinka
                var stream = Lumora.Core.Engine.Current?.LocalDB?.OpenRead(_source);
                if (stream == null)
                {
                    Fail("the stored video could not be opened");
                    return;
                }
                _inputStream = stream;
                _input = new StreamMediaInput(stream);
                _media = new Media(_libvlc, _input, options.ToArray());
            }
            else
            {
                var fromType = LooksRemote(_source) ? FromType.FromLocation : FromType.FromPath;
                _media = new Media(_libvlc, _source, fromType, options.ToArray());
            }

            _player = new MediaPlayer(_media);
            _player.EnableKeyInput = false;
            _player.EnableMouseInput = false;

            // hw decoding stays at libVLC's default. force avcodec-hw=any and some shitty driver quirk turns into a
            // black frame or a crash on hardware we never see, and CPU decode is fast enough for world panel sizes -xlinka

            _player.SetVideoFormatCallbacks(_formatCb, _videoCleanupCb);
            _player.SetVideoCallbacks(_lockCb, _unlockCb, _displayCb);

            // fixed rate, libVLC resamples to it so a track change cant switch rate mid-buffer. channel count is the
            // tracks, asked in the setup callback each time libVLC opens its output. format stays the S16N libVLC
            // starts the callback with, this libVLC delivers S16N for any float fourcc, lying bastard, measured at 2
            // bytes a sample, and reading floats reads twice the block size, an access violation at a page boundary -xlinka
            _player.SetAudioFormatCallback(_audioSetupCb, _audioCleanupCb);
            _player.SetAudioCallbacks(_audioPlayCb, _audioPauseCb, _audioResumeCb, _audioFlushCb, _audioDrainCb);

            // libVLC gain stays at 100, user volume is applied in the sink so a spatial emitter folds it into its falloff
            _player.Volume = 100;

            _player.EndReached += OnEndReached;
            _player.EncounteredError += OnEncounteredError;
            _player.Playing += OnPlaying;
            _player.Paused += OnPaused;
            _player.Stopped += OnStopped;
            _player.LengthChanged += OnLengthChanged;
            _player.TimeChanged += OnTimeChanged;
            _player.Vout += OnVout;
            _player.ESAdded += OnEsAdded;
            _player.ESDeleted += OnEsChanged;
            _player.ESSelected += OnEsChanged;

            _sink?.Configure(_audioChannels, AudioSampleRate, ChannelMaskFor(_audioChannels));
            _sink?.SetVolume(_volume);

            // play even when paused was asked for, size, length and tracks are unknown till libVLC opens the media
            // and the first frame is the paused poster. Tick applies the real pause state after
            _player.Play();
            StartReleaseThread();

            // no parse for remote or stored sources, thats a second connection to the stream or a second open under the player
            if (_remote || _input != null)
                _parseDone = true;
            else
                _ = ParseAsync(_media);
        }
        catch (Exception ex)
        {
            Fail($"libVLC could not open the media: {ex.Message}");
        }
    }

    private async Task ParseAsync(Media media)
    {
        try
        {
            var status = await media.Parse(MediaParseOptions.ParseNetwork, 15000).ConfigureAwait(false);
            if (status == MediaParsedStatus.Done)
            {
                _parseSucceeded = true;
                foreach (var track in media.Tracks)
                {
                    if (track.TrackType == TrackType.Video)
                    {
                        _parseHasVideo = true;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"LibVlcBackend: parse failed for '{_source}': {ex.Message}");
        }
        finally
        {
            _parseDone = true;
        }
    }

    public void UpdateState(bool play, bool loop, double position, float speed)
    {
        _wantPlay = play;
        _wantLoop = loop;
        _wantPosition = position;
        _wantSpeed = speed;
    }

    public void SetVolume(float volume)
    {
        _volume = volume;
        _sink?.SetVolume(volume);
    }

    // libVLC flushes its own output on a switch, one flush callback and the sink with it. flushing here as well made two
    public void SetAudioTrack(int? index) => _tracks.WantAudio(index);

    public void SetSubtitleTrack(int? index) => _tracks.WantSubtitle(index);

    public void SetAudioSink(IVideoAudioSink? sink)
    {
        if (ReferenceEquals(sink, _sink)) return;
        var previous = _sink;
        _sink = sink;
        previous?.Flush();
        if (sink != null)
        {
            int channels = _audioChannels;
            sink.Configure(channels, AudioSampleRate, ChannelMaskFor(channels));
            sink.SetVolume(_volume);
        }
    }

    public void Tick(IVideoFrameTarget target)
    {
        if (_disposed) return;

        if (_errored)
        {
            _errored = false;
            Fail(_errorReason ?? "libVLC reported a playback error");
            return;
        }

        PublishFrame(target);
        RaiseReadyIfKnown();
        ReleaseDueAudio(false);
        ApplyTracks();
        ApplyTransport();
    }

    private void PublishFrame(IVideoFrameTarget target)
    {
        if (_visibleWidth == 0 && _sizeKnown)
            ReadVisibleSize();

        double interval = target.FrameInterval;
        long pace = interval < 0.0 ? -1 : (long)(interval * PaceSlack * System.Diagnostics.Stopwatch.Frequency);
        Volatile.Write(ref _paceTicks, pace);

        DeviceFrame frame;
        bool haveDevice;
        bool haveMain;
        lock (_publishSync)
        {
            frame = _published;
            haveDevice = _hasPublished;
            _published = default;
            _hasPublished = false;
            haveMain = _mainFrameReady;
            _mainFrameReady = false;
            FreeSuperseded();
        }

        int width;
        int height;
        if (haveDevice)
        {
            VisibleSize(frame.Width, frame.Height, out width, out height);
            target.PresentPlanes(frame.Texture, width, height, frame.Pitch, frame.LumaLines, frame.ChromaLines);
        }
        else if (haveMain && _frameGate.Wait(0))
        {
            try
            {
                var buffer = _frame;
                if (buffer == null) return;
                VisibleSize(buffer.Width, buffer.Height, out width, out height);
                target.SubmitPlanes(buffer.Span, width, height, buffer.Pitch, buffer.LumaLines, buffer.ChromaLines);
            }
            finally
            {
                _frameGate.Release();
            }
        }
        else
        {
            if (haveMain)
                lock (_publishSync) _mainFrameReady = true;
            QueueCatchUp(pace);
            return;
        }
        if (!_firstFrameSeen)
        {
            _firstFrameSeen = true;
            _firstFrameTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            LumoraLogger.Debug($"LibVlcBackend: first frame {width}x{height} from {Describe(_source)}");
        }
    }

    private void VisibleSize(int bufferWidth, int bufferHeight, out int width, out int height)
    {
        width = _visibleWidth > 0 && _visibleWidth <= bufferWidth ? _visibleWidth : bufferWidth;
        height = _visibleHeight > 0 && _visibleHeight <= bufferHeight ? _visibleHeight : bufferHeight;
    }

    // under _publishSync, main thread
    private void FreeSuperseded()
    {
        if (_superseded.Count == 0) return;
        foreach (var texture in _superseded)
            RenderThread.Free(_device, texture);
        _superseded.Clear();
    }

    // frame held back while hidden and the decoder idle, paused or stalled, nothing else brings it up so a pool thread does
    private void QueueCatchUp(long pace)
    {
        if (!_unsent || pace < 0 || _catchUpQueued || _disposed) return;
        long since = System.Diagnostics.Stopwatch.GetTimestamp() - Volatile.Read(ref _lastDisplayTicks);
        if (since < CatchUpAfterSeconds * System.Diagnostics.Stopwatch.Frequency) return;
        _catchUpQueued = true;
        ThreadPool.UnsafeQueueUserWorkItem(static backend =>
        {
            try
            {
                if (!backend._disposed && backend._unsent)
                    backend.Upload(System.Diagnostics.Stopwatch.GetTimestamp());
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"LibVlcBackend: picture catch-up failed: {ex.Message}");
            }
            finally
            {
                backend._catchUpQueued = false;
            }
        }, this, preferLocal: false);
    }

    // libVLC display thread or a pool thread. uploads the current picture and publishes it to main, or flags it for
    // main when the device refuses the upload from here
    private void Upload(long now)
    {
        _frameGate.Wait();
        try
        {
            var buffer = _frame;
            if (buffer == null || _disposed || _stopping) return;
            _unsent = false;
            _uploadedAny = true;
            if (_paused)
                _pausedPictureSent = true;
            Volatile.Write(ref _lastUploadTicks, now);

            var device = _device;
            if (device != null && !_deviceRefused)
            {
                Rid texture = default;
                try
                {
                    texture = device.TextureCreate(buffer.Format, _deviceView, buffer.Layers);
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"LibVlcBackend: frame texture failed: {ex.Message}");
                }
                GC.KeepAlive(buffer);
                if (texture.IsValid)
                {
                    Publish(new DeviceFrame
                    {
                        Texture = texture,
                        Width = buffer.Width,
                        Height = buffer.Height,
                        Pitch = buffer.Pitch,
                        LumaLines = buffer.LumaLines,
                        ChromaLines = buffer.ChromaLines,
                    });
                    return;
                }
                _deviceRefused = true;
                LumoraLogger.Warn("LibVlcBackend: the device refused a frame texture from the decoder thread; pictures go up from the main thread");
            }
            lock (_publishSync)
                _mainFrameReady = true;
        }
        finally
        {
            _frameGate.Release();
        }
    }

    private void Publish(in DeviceFrame frame)
    {
        lock (_publishSync)
        {
            if (_closed)
            {
                // made after teardown started so no taker, and only the render thread can free it
                RenderThread.Free(_device, frame.Texture);
                return;
            }
            if (_hasPublished)
                _superseded.Add(_published.Texture);
            _published = frame;
            _hasPublished = true;
        }
    }

    private void RaiseReadyIfKnown()
    {
        bool sizeKnown = _sizeKnown && _frameWidth > 0 && _frameHeight > 0;

        // Ready can be superseded, audio-only by a frame size, unknown length by the real one or by live after a
        // while
        // unclassified sources skip the chase, chasing an undeclared live stream seeks every bloody second -xlinka
        bool lengthArrived = _readyRaised && !_readyClassified && _lengthSeenMs > 0;
        bool looksLive = _readyRaised && !_readyClassified && !_declaredLive && UnclassifiedLooksLive();
        if (_readyRaised && !(_readyAudioOnly && sizeKnown) && !lengthArrived && !looksLive) return;

        // a failed or timed-out parse proves fuck all, a network HLS/DASH parse shows no elementary streams even at
        // 1080p so remote sources are never judged by parse
        // local = successful parse with no video track means audio. remote = audio-only after a few seconds of sound
        // with no video format callback. else wait for a real frame size, the hooks timeout catches a dead source -xlinka
        bool audioOnly = false;
        if (!sizeKnown)
        {
            if (!_remote && _parseSucceeded && _parseDone && !_parseHasVideo)
                audioOnly = true;
            else if (_remote && _audioFirstSeenTicks != 0
                     && (System.Diagnostics.Stopwatch.GetTimestamp() - _audioFirstSeenTicks) / (double)System.Diagnostics.Stopwatch.Frequency > RemoteAudioOnlyAfterSeconds)
                audioOnly = true;
            if (!audioOnly) return;
        }

        var player = _player;
        var media = _media;
        if (player == null || media == null) return;

        _readyRaised = true;
        _readyAudioOnly = audioOnly;

        long durationMs = 0;
        try { durationMs = media.Duration; }
        catch (Exception ex) { LumoraLogger.Debug($"LibVlcBackend: duration unavailable: {ex.Message}"); }
        if (durationMs <= 0)
            durationMs = _lengthSeenMs;

        bool live = _declaredLive || looksLive;
        bool lengthKnown = durationMs > 0;
        double length = live ? double.PositiveInfinity : (lengthKnown ? durationMs / 1000.0 : -1.0);
        _readyClassified = live || lengthKnown;

        int width = 0;
        int height = 0;
        lock (_frameSync)
        {
            width = _frameWidth;
            height = _frameHeight;
        }
        if (width > 0 && _visibleWidth == 0)
            ReadVisibleSize();
        if (_visibleWidth > 0 && _visibleWidth <= width && _visibleHeight <= height)
        {
            width = _visibleWidth;
            height = _visibleHeight;
        }

        List<VideoAudioTrack> tracks;
        try { tracks = LibVlcTracks.Audio(player, media); }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"LibVlcBackend: audio track list unavailable: {ex.Message}");
            tracks = new List<VideoAudioTrack>();
        }
        _tracks.MarkDirty();
        _isLive = live;
        Ready?.Invoke(new VideoReadyInfo(length, width, height, false, EngineName, tracks, live));
        LumoraLogger.Debug($"LibVlcBackend: ready {width}x{height} live={live} audioOnly={audioOnly} length={(live ? "-" : (lengthKnown ? length.ToString("0.0") : "?"))}s from {Describe(_source)}");
    }

    private bool UnclassifiedLooksLive()
    {
        if (!_firstFrameSeen || _firstFrameTicks == 0) return false;
        double running = (System.Diagnostics.Stopwatch.GetTimestamp() - _firstFrameTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
        if (running < UnclassifiedLiveAfterSeconds) return false;
        try { return _player != null && !_player.IsSeekable; }
        catch (Exception) { return false; }
    }

    private static string Describe(string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            string path = uri.AbsolutePath;
            if (path.Length > 48) path = path.Substring(0, 48) + "...";
            return uri.Host + path;
        }
        return source;
    }

    // vmem gets the coded size (1920x1090 for 1080p h264) ffs, submit the tracks visible size or padding skews aspect
    // call off the frame lock, this fetches libVLC's track list -xlinka
    private void ReadVisibleSize()
    {
        var media = _media;
        if (media == null) return;
        int bufferWidth;
        int bufferHeight;
        lock (_frameSync)
        {
            bufferWidth = _frameWidth;
            bufferHeight = _frameHeight;
        }
        try
        {
            foreach (var track in media.Tracks)
            {
                if (track.TrackType != TrackType.Video) continue;
                int w = (int)track.Data.Video.Width;
                int h = (int)track.Data.Video.Height;
                if (w > 0 && h > 0 && w <= bufferWidth && h <= bufferHeight)
                {
                    _visibleWidth = w;
                    _visibleHeight = h;
                }
                return;
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"LibVlcBackend: visible size unavailable: {ex.Message}");
        }
    }

    private void ApplyTracks()
    {
        var player = _player;
        var media = _media;
        if (player == null || media == null || !_tracks.NeedsApply)
            return;
        try
        {
            var changed = _tracks.Apply(player, media, global::Godot.Time.GetTicksMsec() / 1000.0);
            if (changed != null)
                TracksChanged?.Invoke(changed);
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"LibVlcBackend: track update failed: {ex.Message}");
        }
    }

    private void ApplyTransport()
    {
        var player = _player;
        if (player == null) return;

        if (_endReached)
        {
            _endReached = false;
            if (_wantLoop)
                Restart(player);
            return;
        }

        try
        {
            float speed = _wantSpeed <= 0f ? 1f : _wantSpeed;
            if (System.Math.Abs(player.Rate - speed) > 0.01f)
                player.SetRate(speed);

            // never pause before the first frame, a paused decoder that decoded nothing leaves a blank texture and no
            // poster
            // Ready is raised on the frame size before the picture so it isnt enough on its own
            if (_firstFrameSeen || _readyAudioOnly)
            {
                var state = player.State;
                _lastState = state;
                if (_wantPlay)
                {
                    if (state == VLCState.Paused)
                        player.SetPause(false);
                    else if (state is VLCState.Stopped or VLCState.Ended or VLCState.NothingSpecial)
                        Restart(player);
                }
                else if (state == VLCState.Playing)
                {
                    player.SetPause(true);
                }
            }

            ChaseClock(player);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"LibVlcBackend: transport update failed: {ex.Message}");
        }
    }

    // live stream has no position to chase, seeking just throws away the buffer
    // files get a dead band and a minimum seek interval since seeking every frame only re-opens keyframes -xlinka
    private void ChaseClock(MediaPlayer player)
    {
        if (_isLive || !_wantPlay || !_readyClassified)
        {
            _clockError = 0f;
            // paused libVLC reports nothing at all so hold the position where it stopped or the resume reads as a
            // huge drift and seeks
            if (_lastReportedAt > 0.0)
                _lastReportedAt = global::Godot.Time.GetTicksMsec() / 1000.0;
            return;
        }

        if (_slaved)
        {
            ChaseBySeekOnly(player);
            return;
        }

        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        float speed = _wantSpeed <= 0f ? 1f : _wantSpeed;
        if (_lastReportedAt <= 0.0)
        {
            // nothing reported yet, decoder still opening, no drift to measure
            _clockError = 0f;
            return;
        }

        double estimated = EstimatedPosition(now, speed);
        double drift = estimated - _wantPosition;
        _clockError = (float)drift;

        // a couple of seconds either way is what a segmented stream costs to open and nobody notices it, below that a
        // seek costs more sync than it buys
        if (System.Math.Abs(drift) <= MaxDeviationSeconds)
            return;
        if (now < _playCooloffUntil)
            return;
        if (_seeking)
        {
            // a seek that never reports back died in the bloody demuxer, allow another after SeekSettleSeconds
            if (now - _lastSeekSeconds < SeekSettleSeconds)
                return;
            _seeking = false;
        }
        if (now - _lastSeekSeconds < 1.0)
            return;
        if (!player.IsSeekable)
            return;

        _lastSeekSeconds = now;
        _lastReportedBeforeSeek = _lastReportedPosition;
        _lastReportedAtBeforeSeek = _lastReportedAt;
        double target = System.Math.Max(0.0, _wantPosition + _lastSeekError);
        LumoraLogger.Debug($"LibVlcBackend: chase seek to {_wantPosition:0.00}s (correction {_lastSeekError:+0.00}s), decoder near {estimated:0.00}s, drift {drift:+0.00}s");
        player.Time = (long)(target * 1000.0);
        _lastReportedPosition = _wantPosition;
        _lastReportedAt = now;
        _seeking = true;
        _firstReportAfterSeek = true;
        _sink?.Flush();
    }

    // with an input slave libVLC's time freezes at the last seek target so drift means fuck all. honour scrubs only -xlinka
    private void ChaseBySeekOnly(MediaPlayer player)
    {
        _clockError = 0f;
        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        float speed = _wantSpeed <= 0f ? 1f : _wantSpeed;
        if (_lastWantSeconds > 0)
        {
            double expected = _lastWantPosition + (now - _lastWantSeconds) * speed;
            if (System.Math.Abs(_wantPosition - expected) > 1.0
                && now - _lastSeekSeconds >= 1.0
                && player.IsSeekable)
            {
                _lastSeekSeconds = now;
                LumoraLogger.Debug($"LibVlcBackend: scrub seek to {_wantPosition:0.00}s, expected {expected:0.00}s");
                player.Time = (long)(_wantPosition * 1000.0);
                _sink?.Flush();
            }
        }
        _lastWantPosition = _wantPosition;
        _lastWantSeconds = now;
    }

    // STOPPING NEVER RUNS ON THE FRAME THREAD
    // player.Stop waits till libVLC's own threads finish, a closing world held the frame inside it for 6 s and both
    // links timed out behind it. restart, stop and release go one after another on one chain off the frame, so a release
    // never lands while a stop or a restart is still inside the player - xlinka
    private readonly object _teardownSync = new();
    private Task _teardown = Task.CompletedTask;

    private void QueueTeardown(Action step)
    {
        lock (_teardownSync)
            _teardown = _teardown.ContinueWith(_ => step(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
    }

    // libVLC forbids restarting from inside EndReached ffs
    private void Restart(MediaPlayer player)
    {
        if (_restarting) return;
        _restarting = true;
        _tracks.SlavesLost();
        QueueTeardown(() =>
        {
            try
            {
                if (_stopping || _disposed)
                    return;
                player.Stop();
                player.Play();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"LibVlcBackend: restart failed: {ex.Message}");
            }
            finally
            {
                _restarting = false;
            }
        });
    }

    public void Stop()
    {
        // libVLC's threads leave the device alone from here so nothing they wait on can be waiting on the frame
        _stopping = true;
        StopReleaseThread();
        DropQueuedAudio();
        // the audio callbacks drop everything once stopping is set, so the sink empties now and a backend opened
        // straight after on the same sink keeps its first blocks
        _sink?.Flush();
        var player = _player;
        if (player == null) return;
        QueueTeardown(() =>
        {
            try { player.Stop(); }
            catch (Exception ex) { LumoraLogger.Debug($"LibVlcBackend: stop failed: {ex.Message}"); }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var player = _player;
        var media = _media;
        var input = _input;
        var inputStream = _inputStream;
        _player = null;
        _media = null;
        _input = null;
        _inputStream = null;
        _sink = null;

        if (player != null)
        {
            player.EndReached -= OnEndReached;
            player.EncounteredError -= OnEncounteredError;
            player.Playing -= OnPlaying;
            player.Paused -= OnPaused;
            player.Stopped -= OnStopped;
            player.LengthChanged -= OnLengthChanged;
            player.TimeChanged -= OnTimeChanged;
            player.Vout -= OnVout;
            player.ESAdded -= OnEsAdded;
            player.ESDeleted -= OnEsChanged;
            player.ESSelected -= OnEsChanged;
        }

        // uploaded but unshown pictures are freed by the device, on this thread
        lock (_publishSync)
        {
            _closed = true;
            if (_hasPublished)
                _superseded.Add(_published.Texture);
            _hasPublished = false;
            FreeSuperseded();
        }

        // off the frame thread, strictly ordered behind any stop or restart still running, buffers outlive the writing
        // player
        // delegates captured so the GC cant fucking collect them while libVLC holds the function pointers -xlinka
        List<VideoFrameBuffer> frames;
        lock (_frameSync)
        {
            frames = new List<VideoFrameBuffer>(_retiredFrames);
            if (_frame != null)
                frames.Add(_frame);
            _retiredFrames.Clear();
        }
        var view = _deviceView;
        var gate = _frameGate;
        var callbacks = new object[]
        {
            _formatCb, _videoCleanupCb, _lockCb, _unlockCb, _displayCb,
            _audioPlayCb, _audioPauseCb, _audioResumeCb, _audioFlushCb, _audioDrainCb, _audioSetupCb, _audioCleanupCb,
        };
        QueueTeardown(() =>
        {
            try
            {
                player?.Stop();
                player?.Dispose();
                media?.Dispose();
                input?.Dispose();
                inputStream?.Dispose();
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"LibVlcBackend: teardown failed: {ex.Message}");
            }
            finally
            {
                // a catch-up upload might still be reading the picture and holds the gate while it does. on gate
                // timeout leak the buffers, never free memory still in use
                if (gate.Wait(2000))
                {
                    foreach (var frame in frames)
                        frame.Dispose();
                    gate.Release();
                }
                view.Dispose();
                GC.KeepAlive(callbacks);
            }
        });
    }

    // libVLC CALLBACKS, all of these run on libVLC threads

    private uint OnVideoFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        int w = (int)System.Math.Clamp(width, 1u, (uint)MaxDimension);
        int h = (int)System.Math.Clamp(height, 1u, (uint)MaxDimension);
        width = (uint)w;
        height = (uint)h;

        // luma rows padded to 32 bytes. chroma planes share one stride, U at the left of each row and V half way
        // along, so the whole picture is one texture, see VideoFrameBuffer
        int pitch = (w + 31) & ~31;
        int lumaLines = (h + 1) & ~1;
        int chromaLines = lumaLines / 2;
        Marshal.Copy(ChromaI420, 0, chroma, 4);
        pitches = (uint)pitch;
        System.Runtime.CompilerServices.Unsafe.Add(ref pitches, 1) = (uint)pitch;
        System.Runtime.CompilerServices.Unsafe.Add(ref pitches, 2) = (uint)pitch;
        lines = (uint)lumaLines;
        System.Runtime.CompilerServices.Unsafe.Add(ref lines, 1) = (uint)chromaLines;
        System.Runtime.CompilerServices.Unsafe.Add(ref lines, 2) = (uint)chromaLines;

        AllocateBuffer(w, h, pitch, lumaLines, chromaLines);
        _sizeKnown = true;
        return 1;
    }

    private void OnVideoCleanup(ref IntPtr opaque)
    {
        lock (_publishSync)
            _mainFrameReady = false;
    }

    // lock, unlock and display all come on libVLC's single video output thread, lock/unlock wrap each picture copy
    // into our buffer. the gate taken here is released in OnVideoUnlock
    private IntPtr OnVideoLock(IntPtr opaque, IntPtr planes)
    {
        _frameGate.Wait();
        var buffer = _frame!;
        IntPtr pointer = buffer.Pointer;
        IntPtr colour = pointer + buffer.Pitch * buffer.LumaLines;
        Marshal.WriteIntPtr(planes, 0, pointer);
        Marshal.WriteIntPtr(planes, IntPtr.Size, colour);
        Marshal.WriteIntPtr(planes, 2 * IntPtr.Size, colour + buffer.Pitch / 2);
        return pointer;
    }

    private void OnVideoUnlock(IntPtr opaque, IntPtr picture, IntPtr planes) => _frameGate.Release();

    private void OnVideoDisplay(IntPtr opaque, IntPtr picture)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        Interlocked.Increment(ref _framesDisplayed);
        Volatile.Write(ref _lastDisplayTicks, now);
        if (_disposed || _stopping || (_paused && _pausedPictureSent)) return;

        // an untaken picture means main is slower than the video, this one would replace it unseen and a stalled main
        // thread piles textures up on the GPU
        // first picture of a size always goes up so the texture is valid from the start
        bool waiting;
        lock (_publishSync)
            waiting = _hasPublished || _mainFrameReady;
        long pace = Volatile.Read(ref _paceTicks);
        if (waiting || (_uploadedAny && (pace < 0 || (pace > 0 && now - Volatile.Read(ref _lastUploadTicks) < pace))))
        {
            _unsent = true;
            return;
        }
        Upload(now);
    }

    // format callback, libVLC video output thread
    private void AllocateBuffer(int width, int height, int pitch, int lumaLines, int chromaLines)
    {
        _frameGate.Wait();
        try
        {
            if (_frame != null && _frame.Matches(width, height, pitch, lumaLines))
                return;
            var buffer = new VideoFrameBuffer(width, height, pitch, lumaLines, chromaLines);
            lock (_frameSync)
            {
                if (_frame != null)
                    _retiredFrames.Add(_frame);
                _frame = buffer;
                _frameWidth = width;
                _frameHeight = height;
                _visibleWidth = 0;
                _visibleHeight = 0;
            }
            _uploadedAny = false;
            lock (_publishSync)
                _mainFrameReady = false;
        }
        finally
        {
            _frameGate.Release();
        }
    }

    // libVLC's audio output thread, every time it opens its output. offered the tracks channel count, format left as
    // the S16N it comes in
    private int OnAudioSetup(ref IntPtr opaque, ref IntPtr format, ref uint rate, ref uint channels)
    {
        int wanted = channels switch
        {
            3 or 5 or 6 => 6,
            4 => 4,
            7 or 8 => 8,
            _ => 2,
        };
        channels = (uint)wanted;
        rate = AudioSampleRate;
        if (wanted != _audioChannels)
        {
            _audioChannels = wanted;
            try { _sink?.Configure(wanted, AudioSampleRate, ChannelMaskFor(wanted)); }
            catch (Exception) { }
        }
        return 0;
    }

    private void OnAudioCleanup(IntPtr opaque)
    {
    }

    private void OnAudioPlay(IntPtr data, IntPtr samples, uint count, long pts)
    {
        if (_audioFirstSeenTicks == 0)
            _audioFirstSeenTicks = System.Diagnostics.Stopwatch.GetTimestamp();

        var sink = _sink;
        // the stop finishes off the frame now, sound libVLC still hands over before it does is dropped
        if (sink == null || count == 0 || _stopping) return;

        // count is frames, the block holds count * channels interleaved 16-bit samples
        int channels = _audioChannels;
        int values = (int)count * channels;
        if (_audioBlock.Length < values)
            _audioBlock = new short[values];
        Marshal.Copy(samples, _audioBlock, 0, values);

        float[] block;
        lock (_audioQueueSync)
        {
            block = _audioPool.Count > 0 ? _audioPool.Pop() : Array.Empty<float>();
        }
        if (block.Length < values)
            block = new float[System.Math.Max(values, 4096)];

        const float scale = 1f / 32768f;
        int[]? order = channels == 6 ? FromVlc51 : channels == 8 ? FromVlc71 : null;
        if (order == null)
        {
            for (int i = 0; i < values; i++)
                block[i] = _audioBlock[i] * scale;
        }
        else
        {
            for (int at = 0; at < values; at += channels)
            {
                for (int c = 0; c < channels; c++)
                    block[at + c] = _audioBlock[at + order[c]] * scale;
            }
        }

        lock (_audioQueueSync)
        {
            _audioQueue.Enqueue(new PacedAudioBlock { Pts = pts, Data = block, Count = values });
            _audioBlocksReceived++;
        }
        ReleaseDueAudio(false);
    }

    // runs on the decoder audio thread after every block and on main every tick, so a block never waits more than a
    // frame past due. everything = drain regardless of time
    private void ReleaseDueAudio(bool everything)
    {
        var sink = _sink;
        var libvlc = _libvlc;
        // released early by the sink's latency so sound and picture with the same timestamp land together -xlinka
        long lead = AudioLeadMicroseconds;
        if (sink != null)
        {
            try
            {
                double latency = sink.LatencySeconds;
                if (latency > 0.0 && latency < 2.0) lead = (long)(latency * 1_000_000.0);
            }
            catch (Exception) { }
        }
        lock (_audioQueueSync)
        {
            _audioLeadSeconds = lead / 1_000_000.0;
            long now = 0;
            if (!everything)
            {
                try { now = libvlc?.Clock ?? 0; }
                catch (Exception) { everything = true; }
            }
            while (_audioQueue.Count > 0)
            {
                var head = _audioQueue.Peek();
                if (!everything) _audioLastLeadMicro = head.Pts - now;
                if (!everything && head.Pts - now > lead)
                    break;
                _audioQueue.Dequeue();
                // a block due more than a few seconds ago is from a past stall, playing it just makes everything
                // after it late
                if (everything || now - head.Pts < AudioBacklogMicroseconds)
                {
                    try { sink?.Push(new ReadOnlySpan<float>(head.Data, 0, head.Count)); }
                    catch (Exception) { }
                    _audioBlocksPushed++;
                }
                else
                {
                    _audioBlocksLate++;
                }
                if (_audioPool.Count < 64)
                    _audioPool.Push(head.Data);
            }
        }
    }

    private void StartReleaseThread()
    {
        if (_releaseThread != null) return;
        _releaseRunning = true;
        _releaseThread = new Thread(() =>
        {
            while (_releaseRunning)
            {
                try { ReleaseDueAudio(false); }
                catch (Exception) { }
                Thread.Sleep(4);
            }
        })
        {
            Name = "Lumora video audio pacing",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
        };
        _releaseThread.Start();
    }

    private void StopReleaseThread()
    {
        _releaseRunning = false;
        var thread = _releaseThread;
        _releaseThread = null;
        if (thread != null && thread.IsAlive)
            thread.Join(200);
    }

    private void DropQueuedAudio()
    {
        lock (_audioQueueSync)
        {
            while (_audioQueue.Count > 0)
            {
                var head = _audioQueue.Dequeue();
                if (_audioPool.Count < 64)
                    _audioPool.Push(head.Data);
            }
        }
    }

    // libVLC doesnt resend handed-over blocks after a pause so drop them instead of playing them over the pause
    // resume brings fresh blocks with fresh times
    private void OnAudioPause(IntPtr data, long pts)
    {
        DropQueuedAudio();
        _sink?.Flush();
    }

    private void OnAudioResume(IntPtr data, long pts)
    {
    }

    private void OnAudioFlush(IntPtr data, long pts)
    {
        DropQueuedAudio();
        _sink?.Flush();
    }

    private void OnAudioDrain(IntPtr data) => ReleaseDueAudio(true);

    private void OnEndReached(object? sender, EventArgs e) => _endReached = true;

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        _errorReason = _libvlc?.LastLibVLCError;
        if (string.IsNullOrWhiteSpace(_errorReason))
            _errorReason = "libVLC could not play this source";
        _errored = true;
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        _paused = false;
        _tracks.MarkDirty();
        _playCooloffUntil = global::Godot.Time.GetTicksMsec() / 1000.0 + PlayCooloffSeconds;
        _seeking = false;
    }

    // only trust libVLC's time through its reports, the time property freezes for whole seconds on segmented streams
    // and reads the seek target before the seek lands, useless
    // so position = last report carried forward by wall time -xlinka
    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
    {
        double now = global::Godot.Time.GetTicksMsec() / 1000.0;
        double reported = e.Time / 1000.0;
        if (reported < 0.0) return;
        // a report while paused, a seek landing, means a new picture to upload
        if (_paused)
            _pausedPictureSent = false;
        if (_firstReportAfterSeek)
        {
            // first report after a seek is still the old position
            _firstReportAfterSeek = false;
            return;
        }
        if (_seeking)
        {
            float speed = _wantSpeed <= 0f ? 1f : _wantSpeed;
            double before = _lastReportedBeforeSeek + (now - _lastReportedAtBeforeSeek) * speed;
            // segmented streams snap to a segment or keyframe so remember the miss and the next seek lands on the target time
            if (System.Math.Abs(before - reported) > MaxDeviationSeconds)
            {
                _lastSeekError += EstimatedPosition(now, speed) - reported;
                if (_lastSeekError > MaxSeekErrorSeconds) _lastSeekError = MaxSeekErrorSeconds;
                else if (_lastSeekError < -MaxSeekErrorSeconds) _lastSeekError = -MaxSeekErrorSeconds;
            }
            _seeking = false;
        }
        _lastReportedPosition = reported;
        _lastReportedAt = now;
    }

    private double EstimatedPosition(double now, float speed)
        => _lastReportedPosition + (now - _lastReportedAt) * speed;

    private void OnPaused(object? sender, EventArgs e)
    {
        _pausedPictureSent = false;
        _paused = true;
        _sink?.Flush();
    }

    private void OnStopped(object? sender, EventArgs e) => _sink?.Flush();

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        if (e.Length <= 0) return;
        _lengthSeenMs = (int)System.Math.Min(e.Length, int.MaxValue);
        if (!_declaredLive)
            _isLive = false;
    }

    private void OnEsAdded(object? sender, MediaPlayerESAddedEventArgs e) => _tracks.EsAdded(e.Type, e.Id);

    private void OnEsChanged(object? sender, EventArgs e) => _tracks.MarkDirty();

    private void OnVout(object? sender, MediaPlayerVoutEventArgs e)
    {
        if (e.Count > 0)
            _sizeKnown = true;
    }

    private void Fail(string reason)
    {
        LumoraLogger.Warn($"LibVlcBackend: {reason} ({_source})");
        Failed?.Invoke(reason);
    }

    private static bool LooksRemote(string source)
    {
        if (string.IsNullOrEmpty(source)) return false;
        int scheme = source.IndexOf("://", StringComparison.Ordinal);
        if (scheme <= 0) return false;
        return !source.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && !IsStored(source);
    }

    private static bool IsStored(string source) => source.StartsWith("local://", StringComparison.Ordinal);

    private static bool IsLiveScheme(string source)
    {
        if (string.IsNullOrEmpty(source)) return false;
        int scheme = source.IndexOf("://", StringComparison.Ordinal);
        if (scheme <= 0) return false;
        string prefix = source.Substring(0, scheme);
        foreach (var live in LiveSchemes)
        {
            if (string.Equals(prefix, live, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
#endif
