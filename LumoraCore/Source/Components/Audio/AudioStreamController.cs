// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;
using Lumora.Script;
using EndpointKind = Lumora.Audio.AudioEndpointKind;
using GroupKind = Lumora.Core.Audio.AudioTypeGroup;
using LumoraLogger = Lumora.Core.Logging.Logger;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Audio;

// capture is raw device samples not the voice path, the noise gate and normalizer eat the quiet half of non-speech
// owner alone creates the stream and writes synced state. panel is LOCAL per peer, locked for non-owners
// a replicated panel falls over, a guest press writes another users object and lock state differs per peer -xlinka
[ComponentCategory("Audio")]
public sealed class AudioStreamController : Component
{
    public readonly SyncRef<AudioStream> Stream;

    public readonly SyncRef<WorldAudioOutput> AudioOutput;

    // adapter, AudioOutput points at a component and a stream isn't one
    public readonly SyncRef<UserAudioStream> Source;

    // metres across, panel is authored in canvas units and scaled to this
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PanelWidth;

    public readonly Sync<AudioInputType> DeviceKind;

    // the streamers now-playing. written by the streamers machine alone and only while the stream is live and carries
    // what that machine plays
    // a microphone stream never fills them -xlinka
    public readonly Sync<string> NowPlayingTitle;
    public readonly Sync<string> NowPlayingArtist;
    public readonly Sync<Uri> NowPlayingArt;

    public const float DefaultReach = 25f;
    public const float MinReach = 2f;
    public const float MaxReach = 60f;
    public const int MaxNowPlayingLength = 120;

    private const float CanvasWidth = 660f;
    private const float CanvasHeight = 300f;

    // glass sits this far behind the face, its collider further back. a collider level with or in front of the face
    // catches the beam first
    // the beam then goes to the grab, never a button, and every control on the panel is fucking dead -xlinka
    private const float BackingMargin = 0.012f;
    private const float BackingDepth = 0.004f;
    private const float ColliderThickness = 0.012f;

    // gauge range, dB below full scale
    private const float GaugeRangeDb = 48f;
    private const float GaugeSweep = 270f;
    private const float GaugeStart = 135f;
    // gauge fall per second, rise is instant so no peak gets missed
    private const float GaugeRelease = 1.2f;
    private const float SignalHold = 0.5f;

    // the square fits inside the rings inner edge, its half diagonal is 59.4 against a radius of 60
    private const float CoverSide = 84f;
    private const float StatusTop = 156f;
    private const float StatusTopPlaying = 194f;
    private const float StatusHeight = 20f;
    private const float DeckWidth = 160f;

    private bool _built;
    private Slot? _panel;
    private Slot? _backing;
    private RoundedQuadMesh? _backingMesh;
    private BoxCollider? _backingCollider;
    private FontProvider? _font;
    private FontProvider? _strong;
    private FontProvider? _glyphs;

    private Text? _title;
    private Text? _device;
    private Text? _rolePill;
    private RoundedPanel? _rolePlate;
    private Text? _status;
    private Text? _levelText;
    private Text? _hint;
    private Text? _volumeLabel;
    private Text? _heardLabel;
    private Text? _reachLabel;
    private Text? _volumeValue;
    private Text? _reachValue;
    private Text? _playGlyph;
    private Slot? _pauseGlyph;
    private ArcSegment? _gaugeLevel;

    private Slot? _cover;
    private Slot? _coverPicture;
    private ImageProvider? _coverArt;
    private ColorDriver? _shadeDriver;
    private readonly List<ColorDriver> _holdDrivers = new(2);
    private Text? _track;
    private Text? _artist;
    private Slot? _transport;
    private Image? _playIcon;
    private Image? _pauseIcon;

    private Control? _live;
    private Control? _room;
    private Control? _everywhere;
    private Control? _listen;
    private RoundedPanel? _listenDot;
    private Control? _end;
    private Control? _previous;
    private Control? _playPause;
    private Control? _next;
    private Slider? _volume;
    private Slider? _reach;

    private float _lastPanelWidth = -1f;
    private float _poll;
    private float _gauge;
    private float _shownGauge = -1f;
    private float _peak;
    private long _lastSamples = -1;
    private float _sinceSignal = float.PositiveInfinity;

    private bool _hearMyself;
    private bool _listenDecided;
    private bool _listenTouched;
    private bool _mutedHere;
    private float _listenVolume = 1f;

    private MediaSessionWatch? _watch;
    private bool _watchTried;
    private NowPlaying? _shown;
    private string? _coverHash;
    private int _coverSave;

    private readonly List<AudioListener> _listeners = new();

    private sealed class Control
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Button Button = null!;
        public ColorDriver Driver = null!;
        public Text? Text;
        public Image? Icon;
    }

    private static class Words
    {
        public static readonly LocaleText Title = "AudioStream.Title".AsLocale("{0}'s stream");
        public static readonly LocaleText Untitled = "AudioStream.Untitled".AsLocale("Audio stream");
        public static readonly LocaleText Yours = "AudioStream.Yours".AsLocale("Yours");
        public static readonly LocaleText ViewOnly = "AudioStream.ViewOnly".AsLocale("View only");
        public static readonly LocaleText Paused = "AudioStream.Paused".AsLocale("PAUSED");
        public static readonly LocaleText OnAir = "AudioStream.OnAir".AsLocale("ON AIR");
        public static readonly LocaleText NoSignal = "AudioStream.NoSignal".AsLocale("NO SIGNAL");
        public static readonly LocaleText HearMyself = "AudioStream.HearMyself".AsLocale("Hear it myself");
        public static readonly LocaleText MutedForMe = "AudioStream.MutedForMe".AsLocale("Muted for me");
        public static readonly LocaleText MuteForMe = "AudioStream.MuteForMe".AsLocale("Mute for me");
        public static readonly LocaleText Volume = "AudioStream.Volume".AsLocale("Volume");
        public static readonly LocaleText Heard = "AudioStream.Heard".AsLocale("Heard");
        public static readonly LocaleText Reach = "AudioStream.Reach".AsLocale("Reach");
        public static readonly LocaleText InTheRoom = "AudioStream.InTheRoom".AsLocale("In the room");
        public static readonly LocaleText Everywhere = "AudioStream.Everywhere".AsLocale("Everywhere");
        public static readonly LocaleText End = "AudioStream.End".AsLocale("End stream");
        public static readonly LocaleText Stereo = "AudioStream.Stereo".AsLocale("{0} kbps stereo");
        public static readonly LocaleText Mono = "AudioStream.Mono".AsLocale("{0} kbps mono");
        public static readonly LocaleText HintMuted = "AudioStream.Hint.Muted".AsLocale("You muted this stream for yourself. Nobody else is affected.");
        public static readonly LocaleText HintListener = "AudioStream.Hint.Listener".AsLocale("{0} runs this stream. Volume and Mute for me only change what you hear.");
        public static readonly LocaleText HintListenerNoOwner = "AudioStream.Hint.ListenerNoOwner".AsLocale("Its owner runs this stream. Volume and Mute for me only change what you hear.");
        public static readonly LocaleText HintPaused = "AudioStream.Hint.Paused".AsLocale("Paused: nothing is being sent. Press the button to go back on air.");
        public static readonly LocaleText HintNowPlaying = "AudioStream.Hint.NowPlaying".AsLocale("Everyone here sees the song. The buttons under it work your player; press the cover to pause the stream.");
        public static readonly LocaleText HintLoopback = "AudioStream.Hint.Loopback".AsLocale("Hear it myself plays the stream back here. Use a separate output to keep it out of the capture.");
        public static readonly LocaleText HintEverywhere = "AudioStream.Hint.Everywhere".AsLocale("Everyone in the world hears this at the same level. Volume only sets yours.");
        public static readonly LocaleText HintRoom = "AudioStream.Hint.Room".AsLocale("Heard from this panel, fading out by {0} m. Volume only sets yours.");
    }

    public AudioStreamController()
    {
        Stream = new SyncRef<AudioStream>(this);
        AudioOutput = new SyncRef<WorldAudioOutput>(this);
        Source = new SyncRef<UserAudioStream>(this);
        PanelWidth = new Sync<float>(this, 0.44f);
        DeviceKind = new Sync<AudioInputType>(this, AudioInputType.Unknown);
        NowPlayingTitle = new Sync<string>(this, string.Empty);
        NowPlayingArtist = new Sync<string>(this, string.Empty);
        NowPlayingArt = new Sync<Uri>(this, null!);
    }

    public User? Owner => Stream.Target?.Owner;

    public bool IsOwnedByLocalUser => Owner != null && ReferenceEquals(Owner, World?.LocalUser);

    public bool IsLive => Source.Target is not { IsDestroyed: false } source || !source.Paused.Value;

    public bool IsEverywhere => AudioOutput.Target is { IsDestroyed: false } output && (output.Global.Value || !output.Spatialize.Value);

    public float Reach => AudioOutput.Target is { IsDestroyed: false } output ? output.MaxDistance.Value : DefaultReach;

    // this machine's own level for the stream, 0 to 1, kept per streamer and stream like a user's volume. the
    // output's replicated Volume is never touched, so nobody else hears a change -xlinka
    public float ListenVolume => Owner is { } owner && StreamKey is { } key ? owner.GetLocalStreamVolume(key) : 1f;

    public float VolumeTravel => MathF.Sqrt(Clamp01(ListenVolume));

    private string? StreamKey => Stream.Target?.Name;

    public AudioInputType CapturedKind
        => IsOwnedByLocalUser && Source.Target?.PreferredInput is { } input ? input.InputType : DeviceKind.Value;

    // system or app audio, the one kind of stream allowed to carry what the machine is playing
    public bool SharesMachineAudio => AudioInputTypes.IsLoopback(CapturedKind);

    public bool HasNowPlaying => !string.IsNullOrEmpty(NowPlayingTitle.Value);

    // the transport works the media app on the streamer's machine, so it is on the streamer's own panel alone
    public bool HasMediaControls => IsOwnedByLocalUser && HasNowPlaying && _watch != null;

    public bool CanHearMyself => IsOwnedByLocalUser;

    public bool HearsHere => IsOwnedByLocalUser ? _hearMyself && CanHearMyself : !_mutedHere;

    // SETUP

    public void Configure()
    {
        var root = Slot;
        if (root == null || root.IsDestroyed || World == null)
            return;

        var source = Source.Target;
        if (source == null || source.IsDestroyed)
        {
            source = root.GetComponent<UserAudioStream>() ?? root.AttachComponent<UserAudioStream>();
            Source.Target = source;
        }
        if (Stream.Target != null && source.Stream.Target != Stream.Target)
            source.Stream.Target = Stream.Target;

        var output = AudioOutput.Target;
        if (output == null || output.IsDestroyed)
        {
            output = root.GetComponent<WorldAudioOutput>() ?? root.AttachComponent<WorldAudioOutput>();
            AudioOutput.Target = output;
        }

        output.Source.Target = source;
        output.AudioTypeGroup.Value = GroupKind.Multimedia;
        ApplyHeard(output, everywhere: false);
        output.MinDistance.Value = 1f;
        output.MaxDistance.Value = DefaultReach;
        output.DopplerLevel.Value = 0f;
    }

    private static void ApplyHeard(WorldAudioOutput output, bool everywhere)
    {
        output.Spatialize.Value = !everywhere;
        output.SpatialBlend.Value = everywhere ? 0f : 1f;
        output.Global.Value = everywhere;
    }

    // OWNER ACTIONS
    // owner's machine only, elsewhere these return silently, no write for the world to refuse

    public bool SetLive(bool live)
    {
        if (!IsOwnedByLocalUser || Source.Target is not { IsDestroyed: false } source)
            return false;
        if (source.Paused.Value == !live)
            return true;
        source.Paused.Value = !live;
        Repaint();
        return true;
    }

    public bool SetEverywhere(bool everywhere)
    {
        if (!IsOwnedByLocalUser || AudioOutput.Target is not { IsDestroyed: false } output)
            return false;
        ApplyHeard(output, everywhere);
        Repaint();
        return true;
    }

    public bool SetReach(float metres)
    {
        if (!IsOwnedByLocalUser || AudioOutput.Target is not { IsDestroyed: false } output)
            return false;
        if (!float.IsFinite(metres))
            return false;
        output.MaxDistance.Value = System.Math.Clamp(metres, MinReach, MaxReach);
        Repaint();
        return true;
    }

    public bool SendMediaCommand(MediaCommand command)
    {
        if (!HasMediaControls)
            return false;
        _watch!.Send(command);
        return true;
    }

    public bool EndStream()
    {
        if (!IsOwnedByLocalUser || Slot is not { IsDestroyed: false } slot || slot.IsRootSlot)
            return false;
        try
        {
            slot.Destroy();
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        return true;
    }

    // LOCAL ACTIONS
    // nothing here leaves the machine

    public bool SetVolumeTravel(float travel)
    {
        if (Owner is not { } owner || StreamKey is not { } key)
            return false;
        float t = Clamp01(travel);
        owner.SetLocalStreamVolume(key, t * t);
        _listenVolume = owner.GetLocalStreamVolume(key);
        PushListenVolume();
        Repaint();
        return true;
    }

    public bool SetHearMyself(bool on)
    {
        if (!CanHearMyself)
            return false;
        _hearMyself = on;
        _listenTouched = true;
        Repaint();
        return true;
    }

    public bool SetMutedHere(bool muted)
    {
        if (IsOwnedByLocalUser)
            return false;
        _mutedHere = muted;
        Repaint();
        return true;
    }

    private void ToggleListen()
    {
        if (IsOwnedByLocalUser)
            SetHearMyself(!_hearMyself);
        else
            SetMutedHere(!_mutedHere);
    }

    // reach is exponential along the slider, first half is the room, second half the building
    private static float ReachToTravel(float metres)
        => Clamp01(MathF.Log(System.Math.Clamp(metres, MinReach, MaxReach) / MinReach) / MathF.Log(MaxReach / MinReach));

    private static float TravelToReach(float travel)
        => MinReach * MathF.Pow(MaxReach / MinReach, Clamp01(travel));

    // LIFECYCLE

    public override void OnStart()
    {
        base.OnStart();
        BuildPanel();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        if (!_built)
            BuildPanel();

        UpdateSurfaces();
        DecideListening();

        // every frame cos an ear can turn up late, head is built after root, or be replaced and a one-shot would miss it
        var output = AudioOutput.Target;
        if (output != null && !output.IsDestroyed)
            ExcludeLocalListeners(output, !HearsHere);
        PushListenVolume();
        UpdateNowPlaying();

        float delta = World?.Time?.Delta ?? 0f;
        UpdateGauge(delta);

        _poll -= delta;
        if (_poll > 0f)
            return;
        _poll = 0.1f;
        Repaint();
    }

    public override void OnDestroy()
    {
        StopWatch();
        var output = AudioOutput.Target;
        if (output != null && !output.IsDestroyed)
        {
            ExcludeLocalListeners(output, false);
            output.LocalGain = 1f;
        }
        DestroyLocal(_panel);
        DestroyLocal(_backing);
        DestroyLocal(_font?.Slot);
        _panel = null;
        _backing = null;
        base.OnDestroy();
    }

    private static void DestroyLocal(Slot? slot)
    {
        if (slot != null && !slot.IsDestroyed)
            slot.Destroy();
    }

    private void ExcludeLocalListeners(WorldAudioOutput output, bool excluded)
    {
        var manager = World?.Audio;
        if (manager == null)
            return;

        _listeners.Clear();
        manager.CollectLocalUserListeners(_listeners);
        for (int i = 0; i < _listeners.Count; i++)
            output.SetLocallyExcluded(_listeners[i], excluded);
        _listeners.Clear();
    }

    private void PushListenVolume()
    {
        var output = AudioOutput.Target;
        if (output != null && !output.IsDestroyed && output.LocalGain != _listenVolume)
            output.LocalGain = _listenVolume;
    }

    // HEARING IT HERE
    // on for a new stream unless the capture reads back the very output this machine plays out of, then the stream
    // gets fed its own playback and rings for good
    // quiet till decided, the output list is a device walk off this thread -xlinka

    private void DecideListening()
    {
        if (_listenDecided || !IsOwnedByLocalUser || World is not { } world)
            return;
        _listenDecided = true;
        var input = Source.Target?.PreferredInput;
        if (input == null)
        {
            _hearMyself = true;
            return;
        }
        var kind = input.EndpointKind;
        string name = input.Name ?? string.Empty;
        string id = input.DeviceId ?? string.Empty;
        string? readsBack = input.ReadsBackOutput;
        string playing = EngineSettings.AudioOutputDevice ?? string.Empty;
        _ = Task.Run(() =>
        {
            bool loops;
            try
            {
                loops = ReadsOwnPlayback(kind, name, id, playing, readsBack);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"AudioStreamController: could not tell where this machine plays: {ex.Message}");
                loops = false;
            }
            world.RunSynchronously(() =>
            {
                if (IsDestroyed || _listenTouched)
                    return;
                _hearMyself = !loops;
                Repaint();
            });
        });
    }

    private static bool ReadsOwnPlayback(EndpointKind? kind, string name, string id, string playing, string? readsBack)
    {
        bool onDefault = playing.Length == 0 || string.Equals(playing, "Default", StringComparison.OrdinalIgnoreCase);
        if (kind == EndpointKind.OutputLoopback && readsBack != null)
            return ReadsBack(readsBack, onDefault ? DefaultOutput() : playing);
        if (kind == EndpointKind.OutputLoopback)
        {
            if (!onDefault)
                return string.Equals(playing, name, StringComparison.OrdinalIgnoreCase);
            if (!OperatingSystem.IsWindows())
                return false;
            foreach (var output in Lumora.Audio.Wasapi.WasapiEndpoints.EnumerateOutputs())
            {
                if (output.IsDefault)
                    return string.Equals("wasapi:" + output.Id, id, StringComparison.Ordinal);
            }
            return false;
        }
        // a monitor reads back a sink, and with the game on the default sink it is that one near enough every time
        const string Monitor = "Monitor of ";
        if (kind == null && name.StartsWith(Monitor, StringComparison.OrdinalIgnoreCase))
            return onDefault || string.Equals(name.Substring(Monitor.Length), playing, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    // the platform's device name for the output read back vs the one the game plays out of. not knowing counts as the
    // same, a feedback ring is worse than a monitor the owner turns on by hand -xlinka
    internal static bool ReadsBack(string readsBack, string? playingOn)
        => string.IsNullOrEmpty(playingOn) || string.Equals(readsBack, playingOn, StringComparison.Ordinal);

    private static string? DefaultOutput()
        => OperatingSystem.IsLinux() ? Lumora.Audio.Pulse.PulseEndpoints.DefaultSinkName() : null;

    // NOW PLAYING
    // the streamers machine alone reads its media app and only while its live and sending what the machine plays
    // paused, a microphone, or the app gone and the watch stops and the synced fields are cleared -xlinka

    private void UpdateNowPlaying()
    {
        if (!IsOwnedByLocalUser)
            return;
        if (!IsLive || !SharesMachineAudio)
        {
            StopWatch();
            ClearNowPlaying();
            return;
        }
        if (_watch == null)
        {
            if (_watchTried)
                return;
            _watchTried = true;
            _watch = MediaSessionWatch.Start();
            if (_watch == null)
                return;
        }

        var latest = _watch.Latest;
        if (ReferenceEquals(latest, _shown))
            return;
        _shown = latest;
        if (latest == null)
        {
            ClearNowPlaying();
            return;
        }
        SetField(NowPlayingTitle, Cap(latest.Title));
        SetField(NowPlayingArtist, Cap(latest.Artist));
        ApplyCover(latest);
    }

    private void StopWatch()
    {
        _watchTried = false;
        var watch = _watch;
        _watch = null;
        watch?.Dispose();
    }

    private void ClearNowPlaying()
    {
        _shown = null;
        _coverHash = null;
        _coverSave++;
        SetField(NowPlayingTitle, string.Empty);
        SetField(NowPlayingArtist, string.Empty);
        if (NowPlayingArt.Value != null)
            NowPlayingArt.Value = null!;
    }

    // the old cover comes down at once, a new song under the last ones art is worse than a moment with none
    private void ApplyCover(NowPlaying latest)
    {
        if (latest.Cover == null || latest.CoverHash == null)
        {
            _coverHash = null;
            _coverSave++;
            if (NowPlayingArt.Value != null)
                NowPlayingArt.Value = null!;
            return;
        }
        if (string.Equals(latest.CoverHash, _coverHash, StringComparison.Ordinal))
            return;
        _coverHash = latest.CoverHash;
        int save = ++_coverSave;
        if (NowPlayingArt.Value != null)
            NowPlayingArt.Value = null!;
        var db = Engine.Current?.LocalDB;
        var world = World;
        if (db == null || world == null)
            return;
        _ = SaveCover(db, world, latest.Cover, latest.CoverEncoding.Extension(), save);
    }

    private async Task SaveCover(LocalDB db, World world, byte[] cover, string extension, int save)
    {
        string? address;
        try
        {
            address = await db.SaveAssetAsync(cover, extension).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"AudioStreamController: could not keep the cover: {ex.Message}");
            return;
        }
        if (string.IsNullOrEmpty(address) || !Uri.TryCreate(address, UriKind.Absolute, out var uri))
            return;
        world.RunSynchronously(() =>
        {
            if (IsDestroyed || save != _coverSave || !IsOwnedByLocalUser || !IsLive)
                return;
            NowPlayingArt.Value = uri;
        });
    }

    private static string Cap(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        text = text.Trim();
        if (text.Length <= MaxNowPlayingLength)
            return text;
        int cut = char.IsHighSurrogate(text[MaxNowPlayingLength - 1]) ? MaxNowPlayingLength - 1 : MaxNowPlayingLength;
        return text.Substring(0, cut);
    }

    private static void SetField(Sync<string> field, string value)
    {
        if (!string.Equals(field.Value, value, StringComparison.Ordinal))
            field.Value = value;
    }

    // LEVEL

    // ring with no new samples is silent whatever its last peak, quiet stretches and paused streams write nothing
    private void UpdateGauge(float delta)
    {
        var stream = Stream.Target;
        float peak = 0f;
        if (stream != null && !stream.IsDestroyed && IsLive)
        {
            long samples = stream.Samples;
            if (samples != _lastSamples)
            {
                peak = Clamp01(stream.LastPeak);
                _lastSamples = samples;
            }
        }

        if (peak > 0.0001f)
            _sinceSignal = 0f;
        else
            _sinceSignal += delta;
        if (peak > 0f || _sinceSignal > SignalHold)
            _peak = peak;

        float target = _peak > 0.0001f ? Clamp01((20f * MathF.Log10(_peak) + GaugeRangeDb) / GaugeRangeDb) : 0f;
        _gauge = target >= _gauge ? target : MathF.Max(target, _gauge - GaugeRelease * delta);

        var level = _gaugeLevel;
        if (level == null || level.IsDestroyed || MathF.Abs(_gauge - _shownGauge) < 0.004f)
            return;
        _shownGauge = _gauge;
        bool lit = _gauge > 0.004f;
        if (level.Enabled.Value != lit)
            level.Enabled.Value = lit;
        if (lit)
        {
            level.ArcLength.Value = MathF.Max(1f, GaugeSweep * _gauge);
            var tint = _gauge > 0.94f ? DashTheme.Negative : _gauge > 0.8f ? DashTheme.Warning : DashTheme.Positive;
            if (!level.Tint.Value.Equals(tint))
                level.Tint.Value = tint;
        }
    }

    // SURFACES

    private void UpdateSurfaces()
    {
        float width = PanelWidth.Value;
        if (!float.IsFinite(width) || width < 0.05f)
            width = 0.05f;
        if (width == _lastPanelWidth || _panel == null)
            return;
        _lastPanelWidth = width;

        float scale = width / CanvasWidth;
        float height = CanvasHeight * scale;
        var size = new float2(width + BackingMargin * 2f, height + BackingMargin * 2f);

        if (!_panel.IsDestroyed)
            _panel.LocalScale.Value = new float3(scale, scale, scale);
        if (_backingMesh is { IsDestroyed: false })
            _backingMesh.Size.Value = size;
        if (_backingCollider is { IsDestroyed: false })
        {
            _backingCollider.Size.Value = new float3(size.x, size.y, ColliderThickness);
            _backingCollider.Offset.Value = new float3(0f, 0f, -ColliderThickness * 0.5f);
        }
    }

    // BUILD
    // local slots on every peer, owner included. not saved or sent, a late joiner builds its own

    private void BuildPanel()
    {
        if (_built || Slot == null || Slot.IsDestroyed || World == null)
            return;
        _built = true;

        var fonts = Slot.AddLocalSlot("Stream Fonts");
        _font = Font(fonts, ImportDialog.ResolveFontUrl(World) ?? DashTheme.FontRegular);
        _strong = Font(fonts, DashTheme.FontSemibold);
        _glyphs = Font(fonts, DashTheme.FontMono);

        _backing = Slot.AddLocalSlot("Stream Backing");
        _backing.LocalPosition.Value = new float3(0f, 0f, -BackingDepth);
        _backingMesh = _backing.AttachComponent<RoundedQuadMesh>();
        _backingMesh.CornerRadius.Value = 0.02f;
        _backingMesh.CornerSegments.Value = 4;
        _backingMesh.DualSided.Value = false;
        var glass = DashGlass.Attach(_backing);
        var renderer = _backing.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _backingMesh;
        renderer.Material.Target = glass;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _backingCollider = _backing.AttachComponent<BoxCollider>();

        _panel = Slot.AddLocalSlot("Stream Panel");
        var rect = _panel.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        var canvas = _panel.AttachComponent<Canvas>();
        canvas.MaxViewDistance.Value = 30f;
        SettingsUI.Panel(_panel, DashTheme.GlassBackdrop, DashTheme.OutlineStrong, DashTheme.RadiusPanel);

        // own chunk, or the content batches into the root's and draws under the backdrop
        var content = SettingsUI.Fill(_panel, "Content");
        content.AttachComponent<GraphicChunkRoot>();

        BuildDeck(content);
        BuildHeader(content);
        BuildRows(content);
        BuildFooter(content);

        _lastPanelWidth = -1f;
        UpdateSurfaces();
        Repaint();
    }

    private static FontProvider Font(Slot slot, Uri url)
    {
        var font = slot.AttachComponent<FontProvider>();
        font.URL.Value = url;
        font.FallbackURLs.Add(DashTheme.FontRegular);
        return font;
    }

    // THE DECK on the left
    // on-air button in its level ring, stream state, level, whether this machine plays it
    // with a song on the cover takes the ring and the song the status lines, media buttons under it on the streamers panel
    private void BuildDeck(Slot content)
    {
        var deck = Box(content, "Deck", 14f, 14f, DeckWidth, 272f);
        SettingsUI.Panel(deck, DashTheme.Field.WithAlpha(0.6f), DashTheme.Outline, DashTheme.RadiusCard);

        var dial = Box(deck, "Dial", 10f, 12f, 140f, 140f);
        var track = SettingsUI.Fill(dial, "Track").AttachComponent<ArcSegment>();
        Gauge(track, DashTheme.TextMuted.WithAlpha(0.22f));
        track.ArcLength.Value = GaugeSweep;
        // own chunk cos it moves every frame with the music, that should cost one ring not the whole panel
        var levelSlot = SettingsUI.Fill(dial, "Gauge");
        levelSlot.AttachComponent<GraphicChunkRoot>();
        _gaugeLevel = levelSlot.AttachComponent<ArcSegment>();
        Gauge(_gaugeLevel, DashTheme.Positive);
        _gaugeLevel.ArcLength.Value = 1f;
        _gaugeLevel.Enabled.Value = false;

        var liveSlot = SettingsUI.Child(dial, "Live", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-50f, -50f), new float2(50f, 50f));
        _live = NewControl(liveSlot, 50f, () => SetLive(!IsLive));
        _playGlyph = SettingsUI.FillLabel(liveSlot, "Play", _glyphs, 34f, DashTheme.Accent);
        _playGlyph.Content.Value = "▶";
        _pauseGlyph = SettingsUI.Fill(liveSlot, "Pause");
        PauseBar(_pauseGlyph, -10f);
        PauseBar(_pauseGlyph, 4f);
        BuildCover(liveSlot, _live);

        _status = Label(deck, "Status", _strong, DashTheme.FontLabel, DashTheme.Positive, TextHorizontalAlignment.Center, 0f, StatusTop, DeckWidth, StatusHeight);
        _levelText = Label(deck, "Level", _glyphs, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Center, 0f, 176f, DeckWidth, 18f);

        _track = Label(deck, "Song", _strong, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Center, 8f, 152f, 144f, 18f);
        _artist = Label(deck, "Artist", _font, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Center, 8f, 170f, 144f, 16f);
        _track.Slot.ActiveSelf.Value = false;
        _artist.Slot.ActiveSelf.Value = false;

        _transport = Box(deck, "Transport", 0f, 190f, DeckWidth, 30f);
        _previous = TransportButton(_transport, "Previous", 22f, 34f, "media-previous", MediaCommand.Previous);
        _playPause = TransportButton(_transport, "PlayPause", 61f, 38f, null, MediaCommand.PlayPause);
        _playIcon = Icon(_playPause.Slot, "media-play", 14f, DashTheme.Text);
        _pauseIcon = Icon(_playPause.Slot, "media-pause", 14f, DashTheme.Text);
        _next = TransportButton(_transport, "Next", 104f, 34f, "media-next", MediaCommand.Next);
        _transport.ActiveSelf.Value = false;

        var listenSlot = Box(deck, "Listen", 10f, 226f, 140f, 36f);
        _listen = NewControl(listenSlot, 18f, ToggleListen);
        var dot = Box(listenSlot, "Dot", 12f, 12f, 12f, 12f);
        _listenDot = SettingsUI.Panel(dot, DashTheme.TextMuted, color.Transparent, 6f);
        _listen.Text = Label(listenSlot, "Text", _font, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left, 30f, 0f, 104f, 36f, shrink: true);
    }

    // the cover sits where the on-air glyph was and a press on it still pauses the stream, a shade and the pause bars
    // light under the pointer
    // the drivers are the live buttons so a listeners locked button lights neither -xlinka
    private void BuildCover(Slot live, Control control)
    {
        float half = CoverSide * 0.5f;
        _cover = SettingsUI.Child(live, "Cover", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-half, -half), new float2(half, half));
        SettingsUI.Panel(_cover, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusChip);
        Icon(_cover, "stream-audio", 30f, DashTheme.TextMuted);

        _coverPicture = SettingsUI.Fill(_cover, "Picture");
        _coverArt = _coverPicture.AttachComponent<ImageProvider>();
        _coverArt.GenerateMipmaps.Value = false;
        _coverArt.AllowCompression.Value = false;
        _coverArt.MaxSizeOverride.Value = -1;
        var picture = _coverPicture.AttachComponent<Image>();
        picture.Texture.Target = _coverArt;
        picture.PreserveAspect.Value = true;
        _coverPicture.ActiveSelf.Value = false;

        var shade = SettingsUI.Fill(_cover, "Shade");
        var shadePanel = SettingsUI.Panel(shade, color.Transparent, color.Transparent, DashTheme.RadiusChip);
        _shadeDriver = control.Button.AddColorDriver(shadePanel.Color, color.Transparent, InteractionColorMode.Direct);
        HoldBar(shade, control, -10f);
        HoldBar(shade, control, 4f);
        _cover.ActiveSelf.Value = false;
    }

    private void HoldBar(Slot parent, Control control, float x)
    {
        var bar = SettingsUI.Child(parent, "Bar", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(x, -14f), new float2(x + 6f, 14f));
        var panel = SettingsUI.Panel(bar, color.Transparent, color.Transparent, 3f);
        _holdDrivers.Add(control.Button.AddColorDriver(panel.Color, color.Transparent, InteractionColorMode.Direct));
    }

    private Control TransportButton(Slot parent, string name, float x, float width, string? icon, MediaCommand command)
    {
        var slot = Box(parent, name, x, 0f, width, 30f);
        var control = NewControl(slot, DashTheme.RadiusControl, () => SendMediaCommand(command));
        if (icon != null)
            control.Icon = Icon(slot, icon, 14f, DashTheme.Text);
        return control;
    }

    private static void Gauge(ArcSegment arc, in color tint)
    {
        arc.AngleStart.Value = GaugeStart;
        arc.InnerRadius.Value = 60f;
        arc.OuterRadius.Value = 67f;
        arc.CornerRadius.Value = 3.5f;
        arc.OutlineThickness.Value = 0f;
        arc.Tint.Value = tint;
    }

    private static void PauseBar(Slot parent, float x)
    {
        var bar = SettingsUI.Child(parent, "Bar", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(x, -16f), new float2(x + 6f, 16f));
        SettingsUI.Panel(bar, DashTheme.OnAccent, color.Transparent, 3f);
    }

    private void BuildHeader(Slot content)
    {
        var badge = Box(content, "Badge", 190f, 18f, 40f, 40f);
        SettingsUI.Panel(badge, DashTheme.IconPink.WithAlpha(0.2f), color.Transparent, 12f);
        Icon(badge, "stream-audio", 24f, DashTheme.IconPink);

        _title = Label(content, "Title", _strong, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left, 240f, 16f, 290f, 26f);
        _device = Label(content, "Device", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left, 240f, 42f, 400f, 18f);

        var pill = Box(content, "Role", 540f, 20f, 106f, 22f);
        _rolePlate = SettingsUI.Panel(pill, DashTheme.AccentSoft, color.Transparent, 11f);
        _rolePill = SettingsUI.FillLabel(pill, "Text", _strong, DashTheme.FontLabel, DashTheme.Accent, shrinkToFit: true);

        var rule = Box(content, "Rule", 190f, 72f, 456f, 1f);
        rule.AttachComponent<Image>().Tint.Value = DashTheme.Divider;
    }

    private void BuildRows(Slot content)
    {
        _volumeLabel = RowLabel(content, "VolumeLabel", 88f);
        _volume = RowSlider(content, "Volume", 88f, VolumeTravel, (_, value) => SetVolumeTravel(value));
        _volumeValue = Label(content, "VolumeValue", _glyphs, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right, 590f, 88f, 56f, 34f);

        _heardLabel = RowLabel(content, "HeardLabel", 134f);
        var strip = Box(content, "Heard", 272f, 134f, 374f, 34f);
        SettingsUI.Panel(strip, DashTheme.Field.WithAlpha(0.7f), DashTheme.Outline, DashTheme.RadiusControl + 1f);
        _room = Segment(strip, "Room", 0, () => SetEverywhere(false));
        _everywhere = Segment(strip, "Everywhere", 1, () => SetEverywhere(true));

        _reachLabel = RowLabel(content, "ReachLabel", 180f);
        _reach = RowSlider(content, "Reach", 180f, ReachToTravel(Reach), (_, value) => SetReach(TravelToReach(value)));
        _reachValue = Label(content, "ReachValue", _glyphs, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right, 590f, 180f, 56f, 34f);
    }

    private void BuildFooter(Slot content)
    {
        _hint = Label(content, "Hint", _font, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left, 190f, 228f, 300f, 54f);
        _hint.WordWrap.Value = true;
        _hint.Ellipsis.Value = false;

        var endSlot = Box(content, "End", 506f, 238f, 140f, 36f);
        _end = NewControl(endSlot, DashTheme.RadiusControl, () => EndStream());
        _end.Text = SettingsUI.FillLabel(endSlot, "Text", _strong, DashTheme.FontSmall, DashTheme.Negative);
        // ending deletes the item, so it acts on release, a press that slides off doesn't count
        _end.Button.ActOnRelease.Value = true;
    }

    private Text RowLabel(Slot content, string name, float top)
        => Label(content, name, _font, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left, 190f, top, 76f, 34f);

    private Slider RowSlider(Slot content, string name, float top, float initial, Action<Slider, float> changed)
    {
        var host = Box(content, name, 272f, top, 312f, 34f);
        var ui = new UIBuilder(host);
        ui.ForegroundColor(DashTheme.Accent);
        var slider = ui.Slider(Clamp01(initial), 0f, 1f, null, DashTheme.Field);
        slider.ValueChanged += changed;
        var rect = SettingsUI.Rect(slider.Slot);
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        return slider;
    }

    private Control Segment(Slot strip, string name, int index, Action onClick)
    {
        var slot = SettingsUI.Child(strip, name, new float2(index * 0.5f, 0f), new float2(index * 0.5f + 0.5f, 1f),
            new float2(index == 0 ? 3f : 1.5f, 3f), new float2(index == 0 ? -1.5f : -3f, -3f));
        var control = NewControl(slot, DashTheme.RadiusControl - 1f, onClick);
        control.Text = SettingsUI.FillLabel(slot, "Text", _font, DashTheme.FontSmall, DashTheme.TextDim, shrinkToFit: true);
        return control;
    }

    // plate goes on before the button so the button doesn't adopt it as its Image, colours come from the driver set in Paint
    private Control NewControl(Slot slot, float radius, Action onClick)
    {
        var plate = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, radius);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, context) =>
        {
            if (context.Actor == null || ReferenceEquals(context.Actor, World?.LocalUser))
                onClick();
        };
        var driver = button.AddColorDriver(plate.Color, DashTheme.Surface, InteractionColorMode.Direct);
        return new Control { Slot = slot, Plate = plate, Button = button, Driver = driver };
    }

    private static Image Icon(Slot host, string icon, float size, in color tint)
    {
        var slot = SettingsUI.Child(host, "Icon", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var picture = slot.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.AllowCompression.Value = false;
        picture.MaxSizeOverride.Value = -1;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = tint;
        return image;
    }

    // PAINT

    private void Repaint()
    {
        if (_panel == null || _panel.IsDestroyed)
            return;

        var owner = Owner;
        bool mine = IsOwnedByLocalUser;
        bool live = IsLive;
        bool everywhere = IsEverywhere;
        float reach = Reach;
        string ownerName = owner?.UserName.Value ?? string.Empty;
        _listenVolume = ListenVolume;
        float travel = MathF.Sqrt(Clamp01(_listenVolume));
        bool playing = HasNowPlaying;
        bool controls = HasMediaControls;

        SetText(_title, ownerName.Length > 0 ? Words.Title.WithArgs(ownerName).Resolve() : Words.Untitled.Resolve());
        SetText(_device, SourceLine());

        SetText(_rolePill, (mine ? Words.Yours : Words.ViewOnly).Resolve());
        SetColor(_rolePill, mine ? DashTheme.Accent : DashTheme.TextDim);
        if (_rolePlate is { IsDestroyed: false })
            SettingsUI.SetFill(_rolePlate, mine ? DashTheme.AccentSoft : DashTheme.Surface.WithAlpha(0.8f));

        bool signal = live && _sinceSignal <= SignalHold;
        SetText(_status, (!live ? Words.Paused : signal ? Words.OnAir : Words.NoSignal).Resolve());
        SetColor(_status, !live ? DashTheme.Warning : signal ? DashTheme.Positive : DashTheme.TextMuted);
        SetActive(_status?.Slot, !controls);
        if (_status is { IsDestroyed: false })
        {
            float top = playing ? StatusTopPlaying : StatusTop;
            SettingsUI.SetOffsets(SettingsUI.Rect(_status.Slot), new float2(0f, -(top + StatusHeight)), new float2(DeckWidth, -top));
        }
        SetActive(_levelText?.Slot, !playing);
        SetText(_levelText, signal && _peak > 0.0001f ? $"{20f * MathF.Log10(_peak):0} dB" : "-");

        PaintLive(live, mine, playing);
        SetActive(_playGlyph?.Slot, !playing && !live);
        SetActive(_pauseGlyph, !playing && live);
        SetColor(_playGlyph, mine ? DashTheme.Accent : DashTheme.TextMuted);
        PaintNowPlaying(playing, controls);

        SetText(_volumeLabel, Words.Volume.Resolve());
        SetText(_heardLabel, Words.Heard.Resolve());
        SetText(_reachLabel, Words.Reach.Resolve());
        SetText(_room?.Text, Words.InTheRoom.Resolve());
        SetText(_everywhere?.Text, Words.Everywhere.Resolve());
        Paint(_room, !everywhere, mine);
        Paint(_everywhere, everywhere, mine);

        PaintSlider(_volume, travel, true);
        PaintSlider(_reach, ReachToTravel(reach), mine && !everywhere);
        SetText(_volumeValue, $"{MathF.Round(travel * 100f)}%");
        SetText(_reachValue, $"{MathF.Round(reach)} m");
        SetColor(_volumeLabel, DashTheme.TextDim);
        SetColor(_heardLabel, mine ? DashTheme.TextDim : DashTheme.TextMuted);
        SetColor(_reachLabel, mine && !everywhere ? DashTheme.TextDim : DashTheme.TextMuted);
        SetColor(_volumeValue, DashTheme.TextDim);
        SetColor(_reachValue, !everywhere ? DashTheme.TextDim : DashTheme.TextMuted);

        bool hears = HearsHere;
        bool canListen = mine ? CanHearMyself : true;
        Paint(_listen, mine ? hears : _mutedHere, canListen);
        SetText(_listen?.Text, (mine ? Words.HearMyself : _mutedHere ? Words.MutedForMe : Words.MuteForMe).Resolve());
        if (_listenDot is { IsDestroyed: false })
        {
            bool lit = mine ? hears : _mutedHere;
            SettingsUI.SetFill(_listenDot, !canListen ? DashTheme.TextMuted.WithAlpha(0.5f) : lit ? (mine ? DashTheme.Positive : DashTheme.Negative) : DashTheme.TextMuted);
        }

        SetActive(_end?.Slot, mine);
        if (_end != null)
        {
            SetText(_end.Text, Words.End.Resolve());
            PaintEnd(_end);
        }
        if (_hint is { IsDestroyed: false })
        {
            var rect = SettingsUI.Rect(_hint.Slot);
            SettingsUI.SetOffsets(rect, new float2(190f, -282f), new float2(mine ? 490f : 646f, -228f));
        }
        SetText(_hint, Hint(mine, everywhere, reach, ownerName));
    }

    private void PaintNowPlaying(bool playing, bool controls)
    {
        SetActive(_cover, playing);
        SetActive(_track?.Slot, playing);
        SetActive(_artist?.Slot, playing);
        SetActive(_transport, controls);

        var art = playing ? CoverAddress() : null;
        if (_coverArt is { IsDestroyed: false })
        {
            if (!Equals(_coverArt.URL.Value, art))
                _coverArt.URL.Value = art!;
            SetActive(_coverPicture, art != null && _coverArt.Asset != null);
        }
        if (!playing)
            return;

        SetText(_track, NowPlayingTitle.Value ?? string.Empty);
        SetText(_artist, NowPlayingArtist.Value ?? string.Empty);
        if (!controls)
            return;

        var shown = _shown;
        PaintTransport(_previous, shown?.CanPrevious == true);
        PaintTransport(_playPause, shown?.CanPlayPause == true);
        PaintTransport(_next, shown?.CanNext == true);
        bool going = shown?.Playing == true;
        SetActive(_playIcon?.Slot, !going);
        SetActive(_pauseIcon?.Slot, going);
        var tint = shown?.CanPlayPause == true ? DashTheme.Text : DashTheme.TextMuted;
        if (_playIcon is { IsDestroyed: false })
            SettingsUI.SetTint(_playIcon, tint);
        if (_pauseIcon is { IsDestroyed: false })
            SettingsUI.SetTint(_pauseIcon, tint);
    }

    // a session asset or nothing, a link to some server in the field is never fetched or a modified client could make
    // every listeners machine call out to it. no chance -xlinka
    private Uri? CoverAddress()
    {
        var art = NowPlayingArt.Value;
        return art != null && art.IsAbsoluteUri && art.Scheme == "local" ? art : null;
    }

    private string SourceLine()
    {
        string kind = DeviceKind.Value != AudioInputType.Unknown ? AudioInputTypes.Describe(DeviceKind.Value) : string.Empty;
        string detail = Stream.Target is OpusStream opus
            ? (opus.Channels.Value == 2 ? Words.Stereo : Words.Mono).WithArgs(opus.BitRate.Value / 1000).Resolve()
            : string.Empty;
        if (kind.Length == 0)
            return detail;
        return detail.Length == 0 ? kind : kind + "  ·  " + detail;
    }

    private string Hint(bool mine, bool everywhere, float reach, string ownerName)
    {
        if (!mine)
        {
            if (_mutedHere)
                return Words.HintMuted.Resolve();
            return ownerName.Length > 0 ? Words.HintListener.WithArgs(ownerName).Resolve() : Words.HintListenerNoOwner.Resolve();
        }
        if (!IsLive)
            return Words.HintPaused.Resolve();
        if (HasMediaControls)
            return Words.HintNowPlaying.Resolve();
        if (CapturedKind == AudioInputType.Loopback && Source.Target?.PreferredInput?.EndpointKind != EndpointKind.SystemLoopback)
            return Words.HintLoopback.Resolve();
        return everywhere ? Words.HintEverywhere.Resolve() : Words.HintRoom.WithArgs(MathF.Round(reach)).Resolve();
    }

    private static void Paint(Control? control, bool on, bool enabled)
    {
        if (control == null || control.Button.IsDestroyed)
            return;
        color normal = on ? DashTheme.AccentSoft : DashTheme.Surface.WithAlpha(0.55f);
        color hover = on ? DashTheme.Accent.WithAlpha(0.28f) : DashTheme.SurfaceHover;
        color disabled = on ? DashTheme.Accent.WithAlpha(0.12f) : DashTheme.Field.WithAlpha(0.5f);
        Drive(control.Driver, normal, hover, DashTheme.Accent.WithAlpha(0.34f), disabled);
        Interactable(control.Button, enabled);
        SettingsUI.SetPaint(control.Plate, control.Plate.Color.Value, on ? (enabled ? DashTheme.Accent : DashTheme.Accent.WithAlpha(0.45f)) : DashTheme.Outline, on ? 2f : DashTheme.OutlineWidth);
        SetColor(control.Text, !enabled ? (on ? DashTheme.TextDim : DashTheme.TextMuted) : on ? DashTheme.Text : DashTheme.TextDim);
    }

    private void PaintLive(bool live, bool enabled, bool covered)
    {
        var control = _live;
        if (control == null || control.Button.IsDestroyed)
            return;
        if (covered)
        {
            Drive(control.Driver, color.Transparent, color.Transparent, color.Transparent, color.Transparent);
            Drive(_shadeDriver, color.Transparent, color.Black.WithAlpha(0.45f), color.Black.WithAlpha(0.6f), color.Transparent);
            for (int i = 0; i < _holdDrivers.Count; i++)
                Drive(_holdDrivers[i], color.Transparent, DashTheme.OnAccent, DashTheme.OnAccent, color.Transparent);
            Interactable(control.Button, enabled);
            SettingsUI.SetPaint(control.Plate, control.Plate.Color.Value, color.Transparent, DashTheme.OutlineWidth);
            return;
        }
        Drive(_shadeDriver, color.Transparent, color.Transparent, color.Transparent, color.Transparent);
        for (int i = 0; i < _holdDrivers.Count; i++)
            Drive(_holdDrivers[i], color.Transparent, color.Transparent, color.Transparent, color.Transparent);
        if (live)
            Drive(control.Driver, DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.Accent.WithAlpha(0.5f));
        else
            Drive(control.Driver, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Surface.WithAlpha(0.6f));
        Interactable(control.Button, enabled);
        SettingsUI.SetPaint(control.Plate, control.Plate.Color.Value, live ? color.Transparent : DashTheme.OutlineStrong, DashTheme.OutlineWidth);
    }

    private static void PaintTransport(Control? control, bool enabled)
    {
        if (control == null || control.Button.IsDestroyed)
            return;
        Drive(control.Driver, DashTheme.Surface.WithAlpha(0.55f), DashTheme.SurfaceHover, DashTheme.Accent.WithAlpha(0.34f), DashTheme.Field.WithAlpha(0.5f));
        Interactable(control.Button, enabled);
        if (control.Icon is { IsDestroyed: false } icon)
            SettingsUI.SetTint(icon, enabled ? DashTheme.Text : DashTheme.TextMuted);
    }

    private static void PaintEnd(Control control)
    {
        if (control.Button.IsDestroyed)
            return;
        Drive(control.Driver, DashTheme.Negative.WithAlpha(0.1f), DashTheme.Negative.WithAlpha(0.22f), DashTheme.Negative.WithAlpha(0.32f), DashTheme.Field);
        SettingsUI.SetPaint(control.Plate, control.Plate.Color.Value, DashTheme.Negative.WithAlpha(0.45f), DashTheme.OutlineWidth);
    }

    private static void PaintSlider(Slider? slider, float travel, bool enabled)
    {
        if (slider == null || slider.IsDestroyed)
            return;
        Interactable(slider, enabled);
        if (!slider.IsPressed.Value && MathF.Abs(slider.Value.Value - travel) > 0.005f)
        {
            slider.Value.Value = travel;
            slider.UpdateHandleDrives();
        }
        var fill = slider.Slot.FindChild("Track", recursive: false)?.FindChild("Fill", recursive: false)?.GetComponent<Image>();
        if (fill != null)
            SettingsUI.SetTint(fill, enabled ? DashTheme.Accent : DashTheme.TextMuted.WithAlpha(0.7f));
    }

    private static void Drive(ColorDriver? driver, in color normal, in color hover, in color pressed, in color disabled)
    {
        if (driver == null || driver.IsDestroyed)
            return;
        if (driver.NormalColor.Value.Equals(normal) && driver.HighlightColor.Value.Equals(hover)
            && driver.PressedColor.Value.Equals(pressed) && driver.DisabledColor.Value.Equals(disabled))
            return;
        driver.NormalColor.Value = normal;
        driver.HighlightColor.Value = hover;
        driver.PressedColor.Value = pressed;
        driver.DisabledColor.Value = disabled;
        driver.Apply();
    }

    private static void Interactable(InteractionElement element, bool value)
    {
        if (element.Interactable.Value != value)
            element.Interactable.Value = value;
    }

    // HELPERS

    private static Slot Box(Slot parent, string name, float x, float top, float width, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top));

    private static Text Label(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint,
        TextHorizontalAlignment align, float x, float top, float width, float height, bool shrink = false)
        => SettingsUI.Label(parent, name, font, size, tint, align, new float2(0f, 1f), new float2(0f, 1f),
            new float2(x, -(top + height)), new float2(x + width, -top), shrink);

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    private static void SetText(Text? text, string content)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!string.Equals(text.Content.Value, content, StringComparison.Ordinal))
            text.Content.Value = content;
    }

    private static void SetColor(Text? text, in color tint)
    {
        if (text != null && !text.IsDestroyed && !text.Color.Value.Equals(tint))
            text.Color.Value = tint;
    }

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : (value < 0f ? 0f : (value > 1f ? 1f : value));
}
