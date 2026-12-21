// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Media;
using Lumora.Core.Media;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Assets;

// title, engine, error, clock error are local and written silently cos each peer has its own URL, engine and drift -xlinka
[ComponentCategory("Assets/Video")]
public sealed class VideoProvider : DynamicAssetProvider<VideoTexture>, IPlayable, IWorldAudioFeed, IVideoAudioSink, IUrlAssetProvider
{
    public readonly Sync<Uri> URL;

    // local file plays streamed, not as a decoded clip, http and https always stream
    public readonly Sync<bool> Stream;

    // MediaServices.EngineNative / EngineLibVlc, empty = auto
    [OldName("ForcePlaybackEngine")]
    public readonly Sync<string> PreferredBackend;

    // send the URL through the service resolver even for unknown hosts
    [OldName("ForceVideoStreamingServiceParsing")]
    public readonly Sync<bool> AlwaysResolveLink;

    public readonly Sync<VideoFilterMode> FilterMode;
    public readonly Sync<int> AnisotropicLevel;
    public readonly Sync<TextureWrapMode> WrapModeU;
    public readonly Sync<TextureWrapMode> WrapModeV;

    // -1 = the containers default track. sentinel cos theres no nullable int coder and a nullable member would
    // silently never replicate, lovely
    [OldName("AudioTrackIndex")]
    public readonly Sync<int> AudioTrack;

    [OldName("PreferAudioOnly")]
    public readonly Sync<bool> AudioOnly;

    // 0 = no cap here, height falls back to the engine setting
    public readonly Sync<int> MaxWidth;
    public readonly Sync<int> MaxHeight;

    [NonPersistent]
    [OldName("VideoTitle")]
    public readonly Sync<string> Title;
    [NonPersistent]
    [OldName("CurrentPlaybackEngine")]
    public readonly Sync<string> ActiveBackend;
    [NonPersistent]
    public readonly Sync<string> LoadError;
    [NonPersistent]
    [Quantity(typeof(TimeKind))]
    [OldName("CurrentClockError")]
    public readonly Sync<float> ClockDrift;

    public readonly SyncPlayback Playback;

    private VideoTexture? _hooked;
    private CancellationTokenSource? _resolve;

    // inputs of the last Load. a change that moves none of these must not restart the decoder, a reload drops the
    // frame, audio and position
    private string? _loadedSource;
    private bool _loadedStream;
    private bool _loadedLive;
    private string? _loadedEngine;
    private int _loadedMaxWidth;
    private int _loadedMaxHeight;
    private bool _loadedAudioOnly;
    private string? _loadedAudioSource;
    private int _loadedAudioTrack = int.MinValue;
    private int _loadedSubtitle = int.MinValue;

    // LOCAL PICKS
    // this machines own audio track, subtitles and dub. plain fields so nothing is ever sent or saved, everyone else
    // and every late joiner keeps their own. dropped when the source changes, track ids belong to the media -xlinka
    private int? _localAudio;
    private int? _localSubtitle;
    private string? _localDub;
    private string? _picksFor;
    private VideoServiceResolution? _resolution;

    // service request of the running resolve, so a change doesn't spawn a second yt-dlp for a link already resolving
    private string? _serviceKey;

    private bool _isLive;
    private bool _autoPlayed;
    private bool _sourceIsHere;
    private bool _ranLive;

    // below this a correction isn't worth a change event, the decoder reports a new number every frame
    private const float ClockErrorEpsilon = 0.01f;

    public VideoProvider()
    {
        URL = new Sync<Uri>(this, null!);
        Stream = new Sync<bool>(this, false);
        PreferredBackend = new Sync<string>(this, string.Empty);
        AlwaysResolveLink = new Sync<bool>(this, false);
        FilterMode = new Sync<VideoFilterMode>(this, VideoFilterMode.Bilinear);
        AnisotropicLevel = new Sync<int>(this, 8);
        WrapModeU = new Sync<TextureWrapMode>(this, TextureWrapMode.Repeat);
        WrapModeV = new Sync<TextureWrapMode>(this, TextureWrapMode.Repeat);
        AudioTrack = new Sync<int>(this, -1);
        AudioOnly = new Sync<bool>(this, false);
        MaxWidth = new Sync<int>(this, 0);
        MaxHeight = new Sync<int>(this, 0);
        Title = new Sync<string>(this, string.Empty);
        ActiveBackend = new Sync<string>(this, string.Empty);
        LoadError = new Sync<string>(this, string.Empty);
        ClockDrift = new Sync<float>(this, 0f);
        Playback = new SyncPlayback();
    }

    public bool IsLive => _isLive;

    // what is fetched before the decoder can open anything
    public VideoLookup Looking { get; private set; }

    // seconds this machines decoder was paused on a live stream, after a pause it plays on from there
    public double BehindLive { get; private set; }

    // 1 for a file on this machine, -1 = unknown. the decoder doesnt report how far ahead of a stream it is
    public float LoadedShare => _sourceIsHere && IsReady ? 1f : -1f;

    private bool IsReady => Asset is { IsReady: true };

    // opens the same source again on this machine only
    public void Reload()
    {
        if (Asset is not { } asset)
            return;
        CancelResolve();
        _loadedSource = null;
        _serviceKey = null;
        ClearError();
        UpdateAsset(asset);
    }

    public float Position
    {
        get => Playback.Position;
        set => Playback.Seek(value);
    }

    public float Speed
    {
        get => Playback.Speed;
        set => Playback.Speed = value;
    }

    public bool Loop
    {
        get => Playback.LoopMode != PlaybackLoopMode.Once;
        set => Playback.LoopMode = value ? PlaybackLoopMode.Loop : PlaybackLoopMode.Once;
    }

    // infinite = live, -1 = not probed. SyncPlayback refuses a non-finite length so live is tracked here
    public double ClipLength => Playback.HasLength
        ? Playback.Length
        : (_isLive ? double.PositiveInfinity : -1.0);

    public bool IsStreaming => double.IsPositiveInfinity(ClipLength);

    public bool IsPlaying => Playback.IsPlaying;

    public bool IsFinished => Playback.IsFinished;

    public float NormalizedPosition
    {
        get => IsStreaming || !Playback.HasLength ? -1f : Playback.NormalizedPosition;
        set
        {
            if (!IsStreaming)
                Playback.NormalizedPosition = value;
        }
    }

    [SyncMethod]
    public void Play() => Playback.Play();

    [SyncMethod]
    public void Stop() => Playback.Stop();

    [SyncMethod]
    public void Pause() => Playback.Pause();

    [SyncMethod]
    public void Resume() => Playback.Resume();

    [SyncMethod]
    public void TogglePlayback() => Playback.TogglePlayback();

    [SyncMethod]
    public void UseAutomaticEngine() => PreferredBackend.Value = string.Empty;

    [SyncMethod]
    public void UseNativeEngine() => PreferredBackend.Value = MediaServices.EngineNative;

    [SyncMethod]
    public void UseLibVlcEngine() => PreferredBackend.Value = MediaServices.EngineLibVlc;

    // what this machines decoder has and plays, see LOCAL PICKS

    public VideoTrackState Tracks => Asset?.Tracks ?? VideoTrackState.Empty;

    // the spoken language and every dub the service has, including ones the stream left out. empty for a file
    public string? OriginalAudioLanguage => _resolution?.OriginalLanguage;
    public IReadOnlyList<string> ServiceAudioLanguages => _resolution?.AudioLanguages ?? Array.Empty<string>();

    // a dub asked for that the stream is being rebuilt for
    public string? PendingAudioLanguage
    {
        get
        {
            if (_localDub == null)
                return null;
            foreach (var track in Tracks.AudioTracks)
            {
                if (string.Equals(track.Language, _localDub, StringComparison.OrdinalIgnoreCase))
                    return null;
            }
            return _localDub;
        }
    }

    // the subtitles picked on this machine, a service caption file can take a moment to show up as playing
    public int? ChosenSubtitle => _localSubtitle;

    public void ChooseAudioTrack(int index)
    {
        _localAudio = index;
        _loadedAudioTrack = index;
        Asset?.SetAudioTrack(index);
    }

    public void ChooseSubtitleTrack(int? index)
    {
        _localSubtitle = index;
        _loadedSubtitle = index ?? -1;
        Asset?.SetSubtitleTrack(index);
    }

    // a dub the stream carries is a plain track switch. one it left out costs a reload of this machines decoder, the
    // master only holds a couple since each rendition is a playlist fetch before the first frame
    public void ChooseAudioLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return;
        foreach (var track in Tracks.AudioTracks)
        {
            if (string.Equals(track.Language, language, StringComparison.OrdinalIgnoreCase))
            {
                ChooseAudioTrack(track.Index);
                return;
            }
        }
        bool offered = false;
        foreach (var known in ServiceAudioLanguages)
            offered |= string.Equals(known, language, StringComparison.OrdinalIgnoreCase);
        if (!offered || string.Equals(_localDub, language, StringComparison.OrdinalIgnoreCase))
            return;
        _localDub = language;
        _localAudio = null;
        var asset = Asset;
        if (asset != null)
            UpdateAsset(asset);
    }

    private int? EffectiveAudioTrack => _localAudio ?? (AudioTrack.Value < 0 ? null : AudioTrack.Value);

    // AUDIO
    // DECODER via Configure/Push/Flush writes on the backend decode thread, MIXER via Read reads on the audio thread
    // lock covers both, the writer invalidates the readers position
    // no sync member here, Playback is read once a frame on the world thread into a plain bool or you get a torn read -xlinka

    private const double AudioStartDelaySeconds = 0.1;
    // decoder paces delivery so a reader this far behind is holding stale sound, bin it
    private const double AudioMaxLagSeconds = 0.5;
    private const int AudioRingSeconds = 2;
    public int AudioDrops { get; private set; }

    private readonly object _audioLock = new object();
    private CircularAudioBuffer<StereoSample>? _audioBuffer;
    private StereoSample[] _pushScratch = new StereoSample[2048];
    private readonly StereoSample[] _resampleScratch = new StereoSample[512];
    private int _incomingChannels = 2;
    private int _incomingRate;

    // more than two channels gets a ring of every one of them, beside the stereo ring that stays for stereo -xlinka
    private CircularAudioBuffer<WideSample>? _wideBuffer;
    private WideSample[] _widePush = Array.Empty<WideSample>();
    private WideSample[] _wideRead = Array.Empty<WideSample>();
    private double _wideResampleCursor;
    private WideSample _wideResampleLast;
    private float[] _wideFold = Array.Empty<float>();
    private volatile int _channelCount = 2;
    private volatile uint _channelMask;
    private int _mixerRate;
    private long _audioReadPosition;
    private bool _audioReadingStarted;
    private double _resampleCursor;
    private StereoSample _resampleLast;
    private bool _audioActive;

    public int AudioUnderruns { get; private set; }
    public int AudioWaits { get; private set; }
    public int AudioFlushes { get; private set; }

    public int ChannelCount => _channelCount;

    public uint ChannelMask => _channelMask;

    public bool IsActive => _audioActive;

    // IVideoAudioSink, decoder threads

    public void Configure(int channels, int sampleRate) => Configure(channels, sampleRate, 0);

    public void Configure(int channels, int sampleRate, uint channelMask)
    {
        lock (_audioLock)
        {
            _incomingChannels = channels < 1 ? 1 : channels;
            _incomingRate = sampleRate > 0 ? sampleRate : MixerSampleRate();
            EnsureBufferLocked();
            _audioBuffer?.Clear();
            bool wide = _incomingChannels > 2;
            if (wide)
            {
                _wideBuffer ??= new CircularAudioBuffer<WideSample>(_mixerRate * AudioRingSeconds);
                _wideBuffer.Clear();
                int played = System.Math.Min(_incomingChannels, WideSample.MaxChannels);
                var layout = AudioSpeakerLayout.For(played, channelMask);
                _wideFold = new float[2 * played];
                AudioChannelMap.FoldToStereo(layout, _wideFold);
            }
            _channelMask = wide ? channelMask : 0;
            _channelCount = wide ? System.Math.Min(_incomingChannels, WideSample.MaxChannels) : 2;
            ResetReaderLocked();
        }
    }

    public double LatencySeconds
        => AudioStartDelaySeconds + (Engine.Current?.AudioSystem?.OutputLatencySeconds ?? 0.0);

    public VideoStats DecoderStats => Asset?.Stats ?? default;

    public void Push(ReadOnlySpan<float> interleaved)
    {
        if (interleaved.Length == 0)
            return;

        lock (_audioLock)
        {
            var buffer = EnsureBufferLocked();
            if (buffer == null)
                return;

            int channels = _incomingChannels;
            int frames = interleaved.Length / channels;
            if (frames <= 0)
                return;

            if (channels > 2 && _wideBuffer != null)
            {
                PushWideLocked(_wideBuffer, interleaved, channels, frames);
                return;
            }

            if (_pushScratch.Length < frames)
                _pushScratch = new StereoSample[frames];

            for (int i = 0; i < frames; i++)
            {
                int at = i * channels;
                float left = interleaved[at];
                // mono to both ears, wider than stereo keeps the front pair here, folding down is the mixer's call
                float right = channels > 1 ? interleaved[at + 1] : left;
                _pushScratch[i] = new StereoSample(left, right);
            }

            var source = new ReadOnlySpan<StereoSample>(_pushScratch, 0, frames);
            if (_incomingRate == _mixerRate)
                buffer.Put(source);
            else
                PutResampledLocked(buffer, source);
        }
    }

    private void PushWideLocked(CircularAudioBuffer<WideSample> ring, ReadOnlySpan<float> interleaved, int channels, int frames)
    {
        if (_widePush.Length < frames)
            _widePush = new WideSample[frames];
        int played = System.Math.Min(channels, WideSample.MaxChannels);
        Span<float> into = _widePush.AsSpan(0, frames).AsFloats();
        into.Clear();
        for (int i = 0; i < frames; i++)
            interleaved.Slice(i * channels, played).CopyTo(into.Slice(i * WideSample.MaxChannels, played));
        var source = new ReadOnlySpan<WideSample>(_widePush, 0, frames);
        if (_incomingRate == _mixerRate)
            ring.Put(source);
        else
            ring.Put(source, ref _wideResampleCursor, ref _wideResampleLast, (double)_incomingRate / _mixerRate);
    }

    public void Flush()
    {
        lock (_audioLock)
        {
            AudioFlushes++;
            _audioBuffer?.Clear();
            _wideBuffer?.Clear();
            ResetReaderLocked();
        }
    }

    // volume lives on the AudioOutput pointing at this provider, no gain here
    public void SetVolume(float volume)
    {
    }

    // IAudioDataSource, audio thread

    public void Read(Span<StereoSample> buffer, AudioSimulator simulator)
    {
        if (_channelCount > 2)
        {
            ReadFolded(buffer);
            return;
        }
        ReadRing(_audioBuffer, buffer);
    }

    // every channel of a track with more than two
    public void Read(Span<WideSample> buffer, AudioSimulator simulator)
    {
        if (_channelCount <= 2)
        {
            StereoSample[] stereo = System.Buffers.ArrayPool<StereoSample>.Shared.Rent(buffer.Length);
            try
            {
                Span<StereoSample> span = stereo.AsSpan(0, buffer.Length);
                ReadRing(_audioBuffer, span);
                for (int i = 0; i < buffer.Length; i++)
                    buffer[i] = WideSample.FromStereo(span[i]);
            }
            finally
            {
                System.Buffers.ArrayPool<StereoSample>.Shared.Return(stereo);
            }
            return;
        }
        ReadRing(_wideBuffer, buffer);
    }

    // stereo read of a wider track, every channel folded down by its speaker position
    private void ReadFolded(Span<StereoSample> buffer)
    {
        if (_wideRead.Length < buffer.Length)
            _wideRead = new WideSample[buffer.Length];
        Span<WideSample> wide = _wideRead.AsSpan(0, buffer.Length);
        ReadRing(_wideBuffer, wide);
        float[] fold = _wideFold;
        int played = fold.Length / 2;
        ReadOnlySpan<float> floats = wide.AsFloats();
        for (int i = 0, at = 0; i < buffer.Length; i++, at += WideSample.MaxChannels)
        {
            float left = 0f;
            float right = 0f;
            for (int c = 0; c < played; c++)
            {
                left += floats[at + c] * fold[c];
                right += floats[at + c] * fold[played + c];
            }
            buffer[i] = new StereoSample(left, right);
        }
    }

    private void ReadRing<S>(CircularAudioBuffer<S>? source, Span<S> buffer) where S : unmanaged, IAudioSample<S>
    {
        lock (_audioLock)
        {
            var ring = source;
            if (ring == null)
            {
                buffer.Clear();
                return;
            }

            // reading the instant the first sample lands means outrunning the decoder for the whole stream
            // delay rebuilds after every flush, a seek is a new stream for the buffer
            long startDelay = (long)(_mixerRate * AudioStartDelaySeconds);
            long lag = ring.GlobalIndex - _audioReadPosition;
            if (lag > (long)(_mixerRate * AudioMaxLagSeconds))
            {
                _audioReadPosition = ring.GlobalIndex - startDelay;
                AudioDrops++;
                lag = startDelay;
            }
            if (!_audioReadingStarted)
            {
                if (lag < startDelay)
                {
                    AudioWaits++;
                    buffer.Clear();
                    return;
                }
                _audioReadingStarted = true;
            }

            int read = ring.Read(buffer, ref _audioReadPosition);
            if (read < buffer.Length)
            {
                // ran dry so silence the rest and wait for the delay to rebuild or every late block crackles with
                // one-sample gaps
                buffer.Slice(read).Clear();
                AudioUnderruns++;
                _audioReadingStarted = false;
            }
        }
    }

    private static int MixerSampleRate()
        => Engine.Current?.AudioSystem?.Simulator.SampleRate ?? AudioSimulator.DefaultSampleRate;

    private CircularAudioBuffer<StereoSample>? EnsureBufferLocked()
    {
        if (_mixerRate <= 0)
            _mixerRate = MixerSampleRate();
        if (_incomingRate <= 0)
            _incomingRate = _mixerRate;
        // 2s of slack so a paced writer can't lap the reader, a seek flushes it anyway
        return _audioBuffer ??= new CircularAudioBuffer<StereoSample>(_mixerRate * AudioRingSeconds);
    }

    private void ResetReaderLocked()
    {
        _audioReadPosition = 0;
        _audioReadingStarted = false;
        _resampleCursor = 0.0;
        _resampleLast = default;
        _wideResampleCursor = 0.0;
        _wideResampleLast = default;
    }

    // linear resample on arrival, cursor and last sample carried across calls so the seam between pushes interpolates
    // like the middle of one
    private void PutResampledLocked(CircularAudioBuffer<StereoSample> buffer, ReadOnlySpan<StereoSample> source)
    {
        double rate = (double)_incomingRate / _mixerRate;
        double position = _resampleCursor;
        int written = 0;

        while (true)
        {
            int index = (int)System.Math.Floor(position);
            if (index + 1 >= source.Length)
                break;

            var previous = index < 0 ? _resampleLast : source[index];
            var next = source[index + 1];
            _resampleScratch[written++] = previous.LerpTo(next, (float)(position - index));
            if (written == _resampleScratch.Length)
            {
                buffer.Put(_resampleScratch);
                written = 0;
            }
            position += rate;
        }

        if (written > 0)
            buffer.Put(new ReadOnlySpan<StereoSample>(_resampleScratch, 0, written));

        _resampleLast = source[source.Length - 1];
        _resampleCursor = position - source.Length;
    }

    public Uri? SourceUrl => URL.Value;

    public string? LoadFailure => URL.Value == null || string.IsNullOrEmpty(LoadError.Value) ? null : LoadError.Value;

    public bool IsLoadPending
    {
        get
        {
            if (URL.Value == null)
                return false;
            if (!string.IsNullOrEmpty(LoadError.Value))
                return false;
            var asset = Asset;
            return asset == null || !asset.IsReady;
        }
    }

    protected override void OnAssetCreated(VideoTexture asset)
    {
        DetachEvents();
        _hooked = asset;
        asset.Ready += HandleReady;
        asset.Failed += HandleFailed;
        // not per frame, pixels update the same texture object in place. fires when the bound object changes
        // mainly the first frame, when every material bound at Ready still shows its fallback -xlinka
        asset.FrameChanged += HandleFrameChanged;
    }

    protected override void OnAssetCleared()
    {
        CancelResolve();
        DetachEvents();
        // decoder stopped so the mixer has to stop pulling or it plays out the last second of a dead video
        _audioActive = false;
        Flush();
        _loadedSource = null;
        _serviceKey = null;
        _isLive = false;
        _autoPlayed = false;
    }

    public override void OnDestroy()
    {
        CancelResolve();
        DetachEvents();
        _audioActive = false;
        base.OnDestroy();
    }

    private void DetachEvents()
    {
        if (_hooked == null)
            return;
        _hooked.Ready -= HandleReady;
        _hooked.FrameChanged -= HandleFrameChanged;
        _hooked.Failed -= HandleFailed;
        _hooked = null;
    }

    protected override void UpdateAsset(VideoTexture asset)
    {
        asset.SetTextureProperties(FilterMode.Value, AnisotropicLevel.Value, WrapModeU.Value, WrapModeV.Value);
        asset.SetAudioSink(this);

        var url = URL.Value;
        string? picksFor = url?.OriginalString;
        if (!string.Equals(picksFor, _picksFor, StringComparison.Ordinal))
        {
            _picksFor = picksFor;
            _localAudio = null;
            _localSubtitle = null;
            _localDub = null;
            _resolution = null;
        }
        if (url == null || string.IsNullOrEmpty(url.OriginalString))
        {
            CancelResolve();
            _loadedSource = null;
            _serviceKey = null;
            ClearError();
            return;
        }

        // a server shows nobody a picture: no link lookup, no decoder. the player's play state still syncs to everyone - xlinka
        if (Engine.IsDedicatedServer)
        {
            CancelResolve();
            _serviceKey = null;
            return;
        }

        // an uploaded copy names its file by cloud address, if we hold it it plays from the store, otherwise it streams
        // from the content address
        var given = url;
        if (url.IsAbsoluteUri)
        {
            url = ProcessURL(url);
            if (url == null)
            {
                CancelResolve();
                _serviceKey = null;
                SetError($"cannot resolve {given.OriginalString}");
                return;
            }
        }

        string? engine = string.IsNullOrEmpty(PreferredBackend.Value) ? null : PreferredBackend.Value;

        if (AssetHelper.IsStreamingProtocol(url))
        {
            CancelResolve();
            _serviceKey = null;
            IssueLoad(asset, url.OriginalString, engine, null, isStream: true, isLive: true);
            return;
        }

        if (AssetHelper.IsVideoStreamingService(url) || AlwaysResolveLink.Value)
        {
            ResolveService(url, engine);
            return;
        }

        if (url.IsAbsoluteUri && string.Equals(url.Scheme, "local", StringComparison.OrdinalIgnoreCase))
        {
            var db = Engine.Current?.LocalDB;
            if (db != null && db.Exists(url.OriginalString))
            {
                CancelResolve();
                _serviceKey = null;
                IssueLoad(asset, url.OriginalString, engine, MimeFor(db.GetExtension(url.OriginalString)), Stream.Value);
                return;
            }
            GatherLocal(url, engine);
            return;
        }

        CancelResolve();
        _serviceKey = null;

        if (url.IsAbsoluteUri
            && (string.Equals(url.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            // always stream, a full download would delay the start and never get deleted
            IssueLoad(asset, url.OriginalString, engine, MimeFor(url.AbsolutePath), isStream: true);
            return;
        }

        string path = url.IsAbsoluteUri && string.Equals(url.Scheme, Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase)
            ? url.LocalPath
            : url.OriginalString;

        // a share path makes windows dial that machine with the signed-in persons login, so it is never looked at
        if (AssetFiles.IsNetworkPath(url) || AssetFiles.IsNetworkPath(path) || !Path.IsPathRooted(path) || !File.Exists(path))
        {
            SetError($"file not found: {path}");
            return;
        }
        IssueLoad(asset, path, engine, MimeFor(path), Stream.Value);
    }

    private void IssueLoad(VideoTexture asset, string source, string? engine, string? mime, bool isStream, bool isLive = false, string? audioSource = null, VideoSourceHints? hints = null)
    {
        Looking = VideoLookup.None;
        int track = EffectiveAudioTrack ?? -1;
        int subtitle = _localSubtitle ?? -1;
        int maxWidth = EffectiveMaxWidth ?? 0;
        int maxHeight = EffectiveMaxHeight ?? 0;

        if (_loadedSource == source
            && _loadedStream == isStream
            && _loadedLive == isLive
            && _loadedEngine == engine
            && _loadedMaxWidth == maxWidth
            && _loadedMaxHeight == maxHeight
            && _loadedAudioOnly == AudioOnly.Value
            && _loadedAudioSource == audioSource)
        {
            // track change switches decoder, no reload, frame and position stay
            if (_loadedAudioTrack != track)
            {
                _loadedAudioTrack = track;
                asset.SetAudioTrack(track < 0 ? null : track);
            }
            if (_loadedSubtitle != subtitle)
            {
                _loadedSubtitle = subtitle;
                asset.SetSubtitleTrack(subtitle < 0 ? null : subtitle);
            }
            return;
        }

        BehindLive = 0.0;
        _ranLive = false;
        _sourceIsHere = _resolution == null && !isLive && !source.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        _loadedSource = source;
        _loadedStream = isStream;
        _loadedLive = isLive;
        _loadedEngine = engine;
        _loadedMaxWidth = maxWidth;
        _loadedMaxHeight = maxHeight;
        _loadedAudioOnly = AudioOnly.Value;
        _loadedAudioSource = audioSource;
        _loadedAudioTrack = track;
        _loadedSubtitle = subtitle;
        _isLive = false;
        _autoPlayed = false;

        ClearError();
        asset.SetSubtitleTrack(subtitle < 0 ? null : subtitle);
        asset.Load(source, audioSource, engine, mime, track < 0 ? null : track, isStream, isLive, maxWidth, maxHeight, hints);
        asset.SetAudioSink(this);
    }

    private int? EffectiveMaxWidth => MaxWidth.Value > 0 ? MaxWidth.Value : null;

    private int? EffectiveMaxHeight
    {
        get
        {
            if (MaxHeight.Value > 0)
                return MaxHeight.Value;
            int setting = EngineSettings.VideoMaxHeight;
            return setting > 0 ? setting : null;
        }
    }

    // keyed like a service resolve so provider updates during the fetch dont restart or re-request
    private void GatherLocal(Uri url, string? engine)
    {
        string key = $"local|{url.OriginalString}|{engine}";
        if (key == _serviceKey)
            return;
        _serviceKey = key;

        CancelResolve();
        Looking = VideoLookup.File;
        var cancellation = new CancellationTokenSource();
        _resolve = cancellation;

        StartTask(async () =>
        {
            bool held = await Lumora.Core.Networking.AssetFetcher.EnsureLocalAsync(url.OriginalString);

            await WorldContext.ToWorld();

            if (cancellation.IsCancellationRequested || !ReferenceEquals(_resolve, cancellation))
                return;

            if (!held)
            {
                SetError($"could not fetch {url.OriginalString} from the session");
                return;
            }

            var asset = Asset;
            if (asset == null)
                return;
            IssueLoad(asset, url.OriginalString, engine, MimeFor(Engine.Current?.LocalDB?.GetExtension(url.OriginalString) ?? string.Empty),
                Stream.Value);
        });
    }

    private void ResolveService(Uri url, string? engine)
    {
        var cookies = EngineSettings.VideoCookiesBrowser;
        string key = $"{url}|{EffectiveMaxWidth}|{EffectiveMaxHeight}|{AudioOnly.Value}|{engine}|{cookies}|{_localDub}";
        if (key == _serviceKey)
            return;
        _serviceKey = key;

        CancelResolve();

        var resolver = MediaServices.VideoServiceResolver;
        if (resolver == null)
        {
            SetError("video services need the platform resolver");
            LumoraLogger.Warn($"VideoProvider: no video service resolver is registered; '{url}' cannot be played.");
            return;
        }

        // the dub picked here and the one in this machines own language ride along so switching to either is instant
        // the language is read now and not keyed, changing it in settings mustnt reload a playing video
        var dubs = new List<string>(2);
        if (_localDub != null)
            dubs.Add(_localDub);
        string locale = Lumora.Core.Localization.LocaleManager.CurrentLocale;
        if (!string.IsNullOrEmpty(locale))
            dubs.Add(locale);
        string? dub = _localDub;
        Looking = VideoLookup.Link;
        var request = new VideoServiceRequest(EffectiveMaxWidth, EffectiveMaxHeight, AudioOnly.Value, cookies, dubs);
        var cancellation = new CancellationTokenSource();
        _resolve = cancellation;

        StartTask(async () =>
        {
            await WorldContext.ToBackground();

            VideoServiceResolution? resolution = null;
            string? failure = null;
            try
            {
                resolution = await resolver.ResolveAsync(url, request, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }

            // ToWorld cancels the task if this component died during the resolve, nothing below needs a destroyed check
            await WorldContext.ToWorld();

            if (cancellation.IsCancellationRequested || !ReferenceEquals(_resolve, cancellation))
                return;

            if (resolution == null)
            {
                SetError(string.IsNullOrEmpty(failure) ? $"could not resolve {url}" : failure!);
                LumoraLogger.Warn($"VideoProvider: could not resolve '{url}'{(string.IsNullOrEmpty(failure) ? string.Empty : $": {failure}")}");
                return;
            }

            var asset = Asset;
            if (asset == null)
                return;

            // each machine's own decoder readings, never sent, not an edit no matter who owns the player
            using (World?.DataModelPermissions?.EnterSystemBypass())
                Title.SetValueSilently(resolution.Title ?? string.Empty);
            // left to the decoder unless forced, the built-in one only plays local Ogg files so a stream goes to libVLC
            string? chosen = engine;
            string source = resolution.StreamUrl.IsFile ? resolution.StreamUrl.LocalPath : resolution.StreamUrl.OriginalString;
            _resolution = resolution;
            var hints = new VideoSourceHints(dub ?? resolution.OriginalLanguage, resolution.Subtitles ?? Array.Empty<VideoSubtitleSource>());
            IssueLoad(asset, source, chosen, null, isStream: true, isLive: resolution.IsLive,
                audioSource: resolution.AudioStreamUrl?.OriginalString, hints: hints);
        });
    }

    private void CancelResolve()
    {
        Looking = VideoLookup.None;
        var running = _resolve;
        _resolve = null;
        if (running == null)
            return;
        try
        {
            running.Cancel();
            running.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        var asset = Asset;
        if (asset == null || !asset.IsReady)
        {
            _audioActive = false;
            return;
        }

        var world = World;
        bool background = world != null && world.Focus == Lumora.Core.World.WorldFocus.Background;
        bool play = Enabled.Value && Playback.IsPlaying && !background;

        // only write of the audio thread's playing state
        _audioActive = play;
        if (_isLive && play)
            _ranLive = true;
        else if (_isLive && _ranLive)
            BehindLive += world?.Time?.Delta ?? 0f;

        asset.UpdateState(play, Loop, IsStreaming ? 0.0 : Playback.Position, Playback.Speed);

        // readable, never an event. an event re-runs the whole asset update, rebinding the audio sink and flushing
        // its buffer every bloody frame the decoder clock moves -xlinka
        float error = asset.ClockDrift;
        if (System.Math.Abs(error - ClockDrift.Value) > ClockErrorEpsilon)
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                ClockDrift.SetValueSilently(error, change: false);
        }
    }

    // both arrive on a decoder thread, state changes run back on the world thread

    private void HandleReady(VideoTexture asset)
    {
        RunSynchronously(() =>
        {
            if (IsDestroyed || !ReferenceEquals(asset, Asset))
                return;

            _isLive = asset.IsLive;
            Playback.Length = asset.IsLive ? -1f : (float)asset.Length;
            LumoraLogger.Debug($"VideoProvider: ready {asset.VideoWidth}x{asset.VideoHeight} live={asset.IsLive}, notifying {AssetReferenceCount} references");
            using (World?.DataModelPermissions?.EnterSystemBypass())
                ActiveBackend.SetValueSilently(asset.Backend ?? string.Empty);
            ClearError();
            asset.SetAudioSink(this);
            AssetUpdated();

            // live stream has no frame 0 to pause on so it starts on open. files come up paused
            // one peer starts it via the synced transport, once per load, Ready upgrading audio-only to picture
            // mustnt restart -xlinka
            if (asset.IsLive && !_autoPlayed && World?.IsAuthority == true && !Playback.IsPlaying)
            {
                _autoPlayed = true;
                Playback.Play();
            }
        });
    }

    private void HandleFrameChanged(VideoTexture asset)
    {
        RunSynchronously(() =>
        {
            if (IsDestroyed || !ReferenceEquals(asset, Asset))
                return;
            LumoraLogger.Debug($"VideoProvider: texture bound {asset.VideoWidth}x{asset.VideoHeight}, rebinding {AssetReferenceCount} references");
            AssetUpdated();
        });
    }

    private void HandleFailed(VideoTexture asset, string reason)
    {
        RunSynchronously(() =>
        {
            if (IsDestroyed)
                return;
            SetError(reason);
            LumoraLogger.Warn($"VideoProvider: playback failed for '{URL.Value}': {reason}");
        });
    }

    // local decoder state like the title and engine, so it goes through the same bypass
    // a plain silent write gets refused for a viewer, who then never sees the failure -xlinka
    private void SetError(string reason)
    {
        if (!string.IsNullOrEmpty(reason))
            Looking = VideoLookup.None;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            LoadError.SetValueSilently(reason ?? string.Empty);
    }

    private void ClearError() => SetError(string.Empty);

    private static string? MimeFor(string path)
        => path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "video/mp4"
            : path.EndsWith(".ogv", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? "video/ogg"
            : null;
}
