// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Twitch;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Persistence;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;
using StereoLayoutMode = Lumora.Core.Components.Import.StereoLayout;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;
using VideoProjectionMode = Lumora.Core.Components.Import.VideoProjection;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Media")]
public sealed class VideoPlayer : Component, IPlayable, IWornPressTaker
{
    public readonly SyncRef<VideoProvider> Video;

    public readonly Sync<StereoLayoutMode> StereoLayout;

    public readonly Sync<VideoProjectionMode> Projection;

    // scale after the aspect. some 360 footage is packed at an aspect its shite header lies about, this fixes it
    public readonly Sync<float2> SizeCompensation;

    // metres across, height follows the video aspect
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DisplayWidth;

    // type is aliased, the field has the same name as the type
    public readonly SyncRef<WorldAudioOutput> AudioOutput;

    // corner readout, decoder clock audio path and mixer numbers
    public readonly Sync<bool> ShowStats;

    // twitch.tv channels show their chat parked off the screen's left edge
    public readonly Sync<bool> ShowChat;

    // companions, only the authority makes and removes them
    // a ref to a part another player owns (duplicate, or a save kept the link but not the part) is ignored and replaced
    public readonly SyncRef<VideoPlayerPart> ChatPart;
    public readonly SyncRef<VideoPlayerPart> StatsPart;
    public readonly SyncRef<VideoPlayerPart> OrbPart;

    public readonly Sync<int> ControlsVersion;
    private const int CurrentControlsVersion = 6;

    private const float FrameDepth = 0.004f;

    // 360/180 view is an orb beside the screen, not a dome
    // diameter follows screen height, sits one gap past the frame's right edge
    private const float OrbHeightRatio = 0.9f;
    private const float OrbGap = 0.06f;

    private const float ChatGap = 0.05f;
    private const float ChatYawDegrees = 22f;

    // stats panel pixels across the width of the screen
    private const float StatsCanvasWidth = 1280f;

    private const float DefaultAspect = 9f / 16f;

    private const float SeekStep = 10f;

    private Slot? _displaySlot;
    private Slot? _frameSlot;

    // saves below version 5 have this quad too, it stays and keeps its size because a user may have linked to it
    private QuadMesh? _displayQuad;
    private RoundedQuadMesh? _displayMesh;
    private object? _wiredMesh;
    private MeshRenderer? _displayRenderer;
    private RoundedQuadMesh? _frameMesh;
    private BoxCollider? _displayCollider;
    private UnlitMaterial? _displayMaterial;

    private bool _built;
    private bool _wired;
    private float _poll;
    private double _nextUpgrade;
    private float2 _lastDisplaySize = new float2(-1f, -1f);
    private (VideoPlayerPart? Chat, VideoPlayerPart? Stats, VideoPlayerPart? Orb) _lastDocked;
    private LocalDriveSet? _shown;

    private VideoFace? _face;
    private VideoTouchSense? _sense;

    public VideoPlayer()
    {
        Video = new SyncRef<VideoProvider>(this);
        StereoLayout = new Sync<StereoLayoutMode>(this, StereoLayoutMode.None);
        Projection = new Sync<VideoProjectionMode>(this, VideoProjectionMode.Flat);
        SizeCompensation = new Sync<float2>(this, float2.One);
        DisplayWidth = new Sync<float>(this, 1f);
        AudioOutput = new SyncRef<WorldAudioOutput>(this);
        ShowStats = new Sync<bool>(this, false);
        ShowChat = new Sync<bool>(this, true);
        ChatPart = new SyncRef<VideoPlayerPart>(this);
        StatsPart = new SyncRef<VideoPlayerPart>(this);
        OrbPart = new SyncRef<VideoPlayerPart>(this);
        ControlsVersion = new Sync<int>(this, 0);
    }

    public VideoProvider? Provider => Video.Target;

    // SOURCE

    public void SetSource(Uri url, bool stream)
    {
        var video = EnsureProvider();
        if (video == null)
            return;
        video.Stream.Value = stream;
        video.URL.Value = url;
        if (World is { IsAuthority: true })
            SyncParts(video);
    }

    // PARTS

    // null unless the part is really this player's. a duplicated player keeps refs to the original's carried-off companions
    private VideoPlayerPart? PartOf(SyncRef<VideoPlayerPart> reference)
    {
        var part = reference.Target;
        if (part == null || part.IsDestroyed || part.Slot is not { IsDestroyed: false })
            return null;
        return ReferenceEquals(part.Owner.Target, this) ? part : null;
    }

    private VideoPlayerPart? Chat => PartOf(ChatPart);
    private VideoPlayerPart? Stats => PartOf(StatsPart);
    private VideoPlayerPart? Orb => PartOf(OrbPart);

    private UnlitMaterial? OrbMaterial => Orb?.Slot.GetComponent<UnlitMaterial>();

    // authority only. slots replicate, each peer reads the chat channel and decoder itself
    // called from the poll so a source from any path (paste, save, guest edit) gets the right parts
    private void SyncParts(VideoProvider video)
    {
        if (Slot == null || Slot.IsDestroyed || World is not { IsAuthority: true })
            return;

        string channel = TwitchChat.ChannelFromUrl(video.URL.Value);
        var chat = Chat;
        if (ShowChat.Value && channel.Length > 0)
        {
            chat ??= MakeChat();
            var reader = chat?.Slot.GetComponent<TwitchChat>();
            if (reader != null && !string.Equals(reader.Channel.Value, channel, StringComparison.Ordinal))
            {
                LumoraLogger.Debug($"VideoPlayer: twitch channel '{channel}' detected, chat goes beside the screen");
                reader.Channel.Value = channel;
            }
        }
        else if (chat != null)
        {
            RemovePart(ChatPart, chat);
        }

        var stats = Stats;
        if (ShowStats.Value && stats == null)
            MakeStats(video);
        else if (!ShowStats.Value && stats != null)
            RemovePart(StatsPart, stats);

        // made the first time a projection needs it then kept, things painted with its material still use it
        // going flat only puts away the docked one
        if (Projection.Value != VideoProjectionMode.Flat && Orb == null)
            MakeOrb(video);
    }

    // companion close button, the authority removes the part on its next poll
    public void ClosePart(VideoPlayerPartKind kind)
    {
        switch (kind)
        {
            case VideoPlayerPartKind.Chat:
                ShowChat.Value = false;
                break;
            case VideoPlayerPartKind.Stats:
                ShowStats.Value = false;
                break;
            case VideoPlayerPartKind.Orb:
                Projection.Value = VideoProjectionMode.Flat;
                break;
        }
    }

    private void RemovePart(SyncRef<VideoPlayerPart> reference, VideoPlayerPart part)
    {
        try
        {
            part.Slot.Destroy();
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        reference.Target = null!;
        _lastDisplaySize = new float2(-1f, -1f);
    }

    private VideoPlayerPart NewPart(string name, VideoPlayerPartKind kind, SyncRef<VideoPlayerPart> reference)
    {
        var slot = Slot.AddSlot(name);
        var grab = slot.AttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;
        // carried off parts stay where dropped, no snapping back to the screen
        grab.ReturnToParent.Value = false;
        var part = slot.AttachComponent<VideoPlayerPart>();
        part.Owner.Target = this;
        part.Kind.Value = kind;
        reference.Target = part;
        _lastDisplaySize = new float2(-1f, -1f);
        return part;
    }

    private VideoPlayerPart? MakeChat()
    {
        try
        {
            var part = NewPart("Chat", VideoPlayerPartKind.Chat, ChatPart);
            var reader = part.Slot.AttachComponent<TwitchChat>();
            var panel = part.Slot.AttachComponent<TwitchChatPanel>();
            panel.Chat.Target = reader;
            return part;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // slot is synced and placed like chat and orb, the panel under it builds a local canvas on every peer
    private VideoPlayerPart? MakeStats(VideoProvider video)
    {
        try
        {
            var part = NewPart("Stats", VideoPlayerPartKind.Stats, StatsPart);
            var panel = part.Slot.AttachComponent<VideoStatsPanel>();
            panel.Video.Target = video;
            return part;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    // material orb showing the 360/180 picture. mesh is normal orb size and the player scales it up
    // seated in a material tool it's a regular small orb that paints the live video
    private VideoPlayerPart? MakeOrb(VideoProvider video)
    {
        try
        {
            var part = NewPart("360 Orb", VideoPlayerPartKind.Orb, OrbPart);
            var slot = part.Slot;
            var mesh = slot.AttachComponent<SphereMesh>();
            mesh.Radius.Value = MaterialOrb.Radius;
            mesh.Segments.Value = 64;
            mesh.Rings.Value = 32;

            var material = slot.AttachComponent<UnlitMaterial>();
            material.BaseTexture.Target = video;
            material.BlendMode.Value = BlendMode.Opaque;
            // unlit shader compiles with culling off anyway, this is intent only
            // from inside a sphere a ray exits through one face, so no doubled picture
            material.Culling.Value = Culling.None;
            material.BaseColor.Value = colorHDR.White;

            var renderer = slot.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = mesh;
            renderer.Material.Target = material;
            renderer.ShadowCastMode.Value = ShadowCastMode.Off;

            var collider = slot.AttachComponent<SphereCollider>();
            collider.Radius.Value = MaterialOrb.Radius;
            collider.Type.Value = ColliderType.Trigger;

            var magnet = slot.AttachComponent<Magnet>();
            magnet.Tags.Add(MaterialOrb.MagnetTag);
            slot.AttachComponent<MaterialOrb>();

            ApplyStereo();
            ApplyProjection();
            return part;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void SetSource(string source)
    {
        var url = ParseSource(source);
        if (url == null)
            return;
        // local files are seekable, network sources stream as they play
        bool stream = url.IsAbsoluteUri
            && !url.IsFile
            && !string.Equals(url.Scheme, "local", StringComparison.OrdinalIgnoreCase);
        SetSource(url, stream);
    }

    public static Uri? ParseSource(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            return null;
        source = source.Trim().Trim('"');
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
            return uri;
        try
        {
            return new Uri(source);
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    // IPlayable
    // forwarded not mirrored, a copy is a second playhead and the providers is the one the decoder and peers read

    public float Position
    {
        get => Provider?.Position ?? 0f;
        set { var v = Provider; if (v != null) v.Position = value; }
    }

    public float Speed
    {
        get => Provider?.Speed ?? 1f;
        set { var v = Provider; if (v != null) v.Speed = value; }
    }

    public double ClipLength => Provider?.ClipLength ?? -1.0;

    public bool IsStreaming => Provider?.IsStreaming ?? false;

    public bool IsPlaying => Provider?.IsPlaying ?? false;

    public bool IsFinished => Provider?.IsFinished ?? false;

    public float NormalizedPosition
    {
        get => Provider?.NormalizedPosition ?? -1f;
        set { var v = Provider; if (v != null) v.NormalizedPosition = value; }
    }

    public bool Loop
    {
        get => Provider?.Loop ?? false;
        set { var v = Provider; if (v != null) v.Loop = value; }
    }

    [SyncMethod]
    public void Play() => Provider?.Play();

    [SyncMethod]
    public void Stop() => Provider?.Stop();

    [SyncMethod]
    public void Pause() => Provider?.Pause();

    [SyncMethod]
    public void Resume() => Provider?.Resume();

    [SyncMethod]
    public void TogglePlayback() => Provider?.TogglePlayback();

    // LIFECYCLE

    public override void OnAttach()
    {
        base.OnAttach();
        Build();
    }

    public override void OnStart()
    {
        base.OnStart();
        // a received or loaded item already has every part so find them, dont build a second set
        Wire();
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        control.OnLoaded(Wire);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        ApplyProjection();
        ApplyStereo();
    }

    public override void OnDestroy()
    {
        if (_face is { IsDestroyed: false } face)
            face.Slot.Destroy();
        _face = null;
        if (_sense is { IsDestroyed: false } sense)
            sense.Slot.Destroy();
        _sense = null;
        // carried-off companions go with the player. a hidden part can't catch this itself, inactive slots get no
        // updates
        // docked ones are children and already went. raw targets, the plain ones read null during removal
        if (World is { IsAuthority: true, IsDisposed: false, IsDestroyed: false })
        {
            foreach (var reference in new[] { ChatPart, StatsPart, OrbPart })
            {
                var part = reference.RawTarget;
                if (part == null || part.IsDestroyed || part.Slot is not { IsDestroyed: false } partSlot)
                    continue;
                if (!ReferenceEquals(part.Owner.RawTarget, this))
                    continue;
                try { partSlot.Destroy(); }
                catch (UnauthorizedAccessException) { }
            }
        }
        _shown?.Dispose();
        _shown = null;
        base.OnDestroy();
    }

    // a copy of a carried-off companion still names this player as owner but isn't tracked
    internal bool Tracks(VideoPlayerPart part)
        => ReferenceEquals(ChatPart.Target, part) || ReferenceEquals(StatsPart.Target, part) || ReferenceEquals(OrbPart.Target, part);

    // BUILD

    private VideoProvider? EnsureProvider()
    {
        var video = Video.Target;
        if (video != null && !video.IsDestroyed)
            return video;
        if (Slot == null || Slot.IsDestroyed)
            return null;
        video = Slot.GetComponent<VideoProvider>() ?? Slot.AttachComponent<VideoProvider>();
        Video.Target = video;
        return video;
    }

    private void Build()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var root = Slot.GetOrAttachComponent<ObjectRoot>();
        if (string.IsNullOrEmpty(root.ObjectName.Value))
            root.ObjectName.Value = "Video Player";

        var grab = Slot.GetOrAttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var video = EnsureProvider();
        if (video == null)
            return;

        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
        {
            audio = Slot.GetComponent<WorldAudioOutput>() ?? Slot.AttachComponent<WorldAudioOutput>();
            AudioOutput.Target = audio;
        }
        audio.Source.Target = video;
        audio.MixGroup.Value = Lumora.Core.Audio.AudioMixGroup.Media;
        audio.Spatialize.Value = true;
        audio.SpatialBlend.Value = 1f;
        // a screen is heard across the room it's watched in, as recorded, no reverb zone or listener effect on it
        audio.MinDistance.Value = 1f;
        audio.MaxDistance.Value = 500f;
        audio.RolloffMode.Value = Lumora.Audio.AudioRolloffCurve.LogarithmicFadeOff;
        audio.DopplerLevel.Value = 0f;
        audio.BypassEffects.Value = true;

        BuildDisplay(video);
        BuildFrame();
        ControlsVersion.Value = CurrentControlsVersion;
        if (World is { IsAuthority: true })
            SyncParts(video);

        Wire();
        ApplyProjection();
        ApplyStereo();
        UpdateSurfaces(video);
    }

    private void BuildDisplay(VideoProvider video)
    {
        _displaySlot = Slot.FindChildOrAdd("Display");
        _displayMesh = _displaySlot.GetOrAttachComponent<RoundedQuadMesh>();
        _displayMesh.DoubleSided.Value = false;
        _displayMesh.CornerSegments.Value = 8;

        _displayMaterial = _displaySlot.GetOrAttachComponent<UnlitMaterial>();
        _displayMaterial.BaseTexture.Target = video;
        _displayMaterial.BlendMode.Value = BlendMode.Opaque;
        _displayMaterial.Culling.Value = Culling.Back;
        _displayMaterial.BaseColor.Value = colorHDR.White;

        var renderer = _displaySlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _displayMesh;
        renderer.Material.Target = _displayMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _displayRenderer = renderer;

        _displayCollider = _displaySlot.GetOrAttachComponent<BoxCollider>();
    }

    private void BuildFrame()
    {
        _frameSlot = Slot.FindChildOrAdd("Frame");
        _frameSlot.LocalPosition.Value = new float3(0f, 0f, -FrameDepth);
        _frameMesh = MediaLook.Edge(_frameSlot);
        SetBacking();
    }

    // the picture shows from the front only and the frame behind it closes the back, so from behind a player is a
    // board in the frame colour, never the video mirrored. a screen mesh a user put on, like a curved one, keeps
    // both sides - xlinka
    private void SetBacking()
    {
        if (_displayRenderer is { IsDestroyed: false } screen && screen.Mesh.Target is RoundedQuadMesh ours
            && ReferenceEquals(ours.Slot, _displaySlot) && _displayMaterial is { IsDestroyed: false } picture)
            picture.Culling.Value = Culling.Back;
        if (_frameSlot?.GetComponent<MeshRenderer>() is { } edge && edge.Material.Target is UnlitMaterial board
            && ReferenceEquals(board.Slot, _frameSlot))
            board.Culling.Value = Culling.None;
    }

    // ACTIONS
    // user buttons and graphs call these by name, see Button.PressAction

    [SyncMethod]
    public void OnPlayPausePressed(Button button, UIInteractionContext context) => TogglePlayback();

    [SyncMethod]
    public void OnStatsPressed(Button button, UIInteractionContext context) => ShowStats.Value = !ShowStats.Value;

    [SyncMethod]
    public void OnChatPressed(Button button, UIInteractionContext context) => ShowChat.Value = !ShowChat.Value;

    [SyncMethod]
    public void OnStopPressed(Button button, UIInteractionContext context) => Stop();

    [SyncMethod]
    public void OnLoopPressed(Button button, UIInteractionContext context) => Loop = !Loop;

    // only ever opens on the pressers own machine
    [SyncMethod]
    public void OnOptionsPressed(Button button, UIInteractionContext context) => ToggleOptions();

    [SyncMethod]
    public void OnSeekBackPressed(Button button, UIInteractionContext context) => SeekBy(-SeekStep);

    [SyncMethod]
    public void OnSeekForwardPressed(Button button, UIInteractionContext context) => SeekBy(SeekStep);

    // plays the link in the text field next to the button
    [SyncMethod]
    public void OnLoadPressed(Button button, UIInteractionContext context)
    {
        if (button?.Slot?.Parent?.GetComponentInChildren<TextInput>() is { } field)
            SetSource(field.Text.Value);
    }

    [SyncMethod]
    public void OnSourceSubmitted(TextInput input, string text) => SetSource(text);

    [SyncMethod]
    public void OnVolumeChanged(Slider slider, float value)
    {
        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
            return;
        float t = Clamp01(value);
        audio.Volume.Value = t * t;
    }

    [SyncMethod]
    public void OnFlatPressed(Button button, UIInteractionContext context)
        => Projection.Value = VideoProjectionMode.Flat;

    [SyncMethod]
    public void OnSphere360Pressed(Button button, UIInteractionContext context)
        => Projection.Value = VideoProjectionMode.Sphere360;

    [SyncMethod]
    public void OnSphere180Pressed(Button button, UIInteractionContext context)
        => Projection.Value = VideoProjectionMode.Sphere180;

    [SyncMethod]
    public void OnStereoPressed(Button button, UIInteractionContext context)
    {
        StereoLayout.Value = StereoLayout.Value switch
        {
            StereoLayoutMode.None => StereoLayoutMode.SideBySideLR,
            StereoLayoutMode.SideBySideLR => StereoLayoutMode.SideBySideRL,
            StereoLayoutMode.SideBySideRL => StereoLayoutMode.TopBottomLR,
            StereoLayoutMode.TopBottomLR => StereoLayoutMode.TopBottomRL,
            _ => StereoLayoutMode.None,
        };
    }

    internal bool MayDrive
    {
        get
        {
            if (WornPress.GoesElsewhere(this, World?.LocalUser))
                return true;
            return Provider is { IsDestroyed: false } video ? MediaRights.May(this, video.Playback) : MediaRights.May(this, StereoLayout);
        }
    }

    // a player someone made and wears or holds only changes on their machine, so the press goes there
    internal void Press(MediaPress press)
    {
        if (WornPress.GoesElsewhere(this, World?.LocalUser))
            WornPress.Send(this, WornPress.Submit, Slot.GlobalPosition, new float3((float)press, 0f, 0f));
        else
            MediaRights.Do(this, () => Run(press));
    }

    void IWornPressTaker.TakeWornPress(User presser, int what)
    {
        if (World is not { } world)
            return;
        using var use = world.DataModelPermissions?.EnterControlUse(this, world.LocalUser, presser) ?? default;
        try
        {
            Run((MediaPress)what);
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"VideoPlayer: a press from '{presser.UserName.Value}' was refused: {ex.Message}");
        }
    }

    private void Run(MediaPress press)
    {
        switch (press)
        {
            case MediaPress.PlayPause: TogglePlayback(); break;
            case MediaPress.Stop: Stop(); break;
            case MediaPress.Loop: Loop = !Loop; break;
            case MediaPress.Back: SeekBy(-SeekStep); break;
            case MediaPress.Forward: SeekBy(SeekStep); break;
            case MediaPress.Flat: Projection.Value = VideoProjectionMode.Flat; break;
            case MediaPress.Sphere180: Projection.Value = VideoProjectionMode.Sphere180; break;
            case MediaPress.Sphere360: Projection.Value = VideoProjectionMode.Sphere360; break;
            case MediaPress.StereoOff: StereoLayout.Value = StereoLayoutMode.None; break;
            case MediaPress.SideBySideLeft: StereoLayout.Value = StereoLayoutMode.SideBySideLR; break;
            case MediaPress.SideBySideRight: StereoLayout.Value = StereoLayoutMode.SideBySideRL; break;
            case MediaPress.TopBottomTop: StereoLayout.Value = StereoLayoutMode.TopBottomLR; break;
            case MediaPress.TopBottomBottom: StereoLayout.Value = StereoLayoutMode.TopBottomRL; break;
            case MediaPress.Stats: ShowStats.Value = !ShowStats.Value; break;
            case MediaPress.Chat: ShowChat.Value = !ShowChat.Value; break;
        }
    }

    internal void SeekTo(float share) => MediaRights.Do(this, () => NormalizedPosition = share);

    internal bool PlayLink(string link) => MediaRights.Do(this, () => SetSource(link));

    public bool OptionsOpen => _face is { IsDestroyed: false, CardOpen: true };

    public VideoOptionsPanel? Options => _face is { IsDestroyed: false } face ? face.Card : null;

    public void ToggleOptions()
    {
        if (OptionsOpen)
            CloseOptions();
        else
            OpenOptions();
    }

    public void OpenOptions()
    {
        if (Slot == null || Slot.IsDestroyed || World == null || Provider is not { IsDestroyed: false } video)
            return;
        RaiseFace(video);
        _face!.OpenCard(VideoOptionsPage.Main);
    }

    public void CloseOptions()
    {
        if (_face is { IsDestroyed: false } face)
            face.CloseCard();
    }

    internal VideoFace? Face => _face is { IsDestroyed: false } face ? face : null;

    private void RaiseFace(VideoProvider video)
    {
        if (_face is not { IsDestroyed: false })
        {
            _face = VideoFace.Make(this);
            _face.SetScreen(DisplaySize(video));
        }
        if (_face.Slot.ActiveSelf.Value)
            return;
        _face.Slot.ActiveSelf.Value = true;
        _face.Canvas.OpenToAll = ScreenIsTaken();
        _face.Wake();
    }

    // the local users beams and fingertips only. chat, stats and orb beside the screen dont count
    private bool Pointed(out float3 at)
    {
        at = default;
        if (World is not { Focus: not Lumora.Core.World.WorldFocus.Background } world)
            return false;
        var beams = LocalBeams.In(world);
        for (int i = 0; i < beams.Count; i++)
        {
            if (beams[i] is { IsDestroyed: false } beam && beam.CurrentHitSlot is { IsDestroyed: false } hit && OnScreen(hit))
            {
                at = beam.CurrentHitPoint;
                return true;
            }
        }
        double now = world.Time.TotalTime;
        double touched = System.Math.Max(_sense?.TouchedAt ?? double.NegativeInfinity, _face?.Canvas.TouchedAt ?? double.NegativeInfinity);
        if (now - touched > 0.1)
            return false;
        at = Slot.GlobalPosition;
        return true;
    }

    private bool OnScreen(Slot hit)
    {
        for (var slot = hit; slot != null; slot = slot.Parent)
        {
            if (ReferenceEquals(slot, _displaySlot) || ReferenceEquals(slot, _frameSlot) || ReferenceEquals(slot, _face?.Slot))
                return true;
            if (ReferenceEquals(slot, Slot))
                return false;
        }
        return false;
    }

    private void StepFace(VideoProvider video, float delta)
    {
        bool pointed = Pointed(out var at);
        bool up = _face is { IsDestroyed: false } face && face.Slot.ActiveSelf.Value;
        if (!up)
        {
            if (!pointed)
                Face?.PointerGone();
            else if (Face?.AsleepUnder(at) == true)
                pointed = false;
            if (!pointed && !Standing(video))
                return;
            RaiseFace(video);
        }
        _face!.Step(delta, pointed, at);
        if (!_face.Needed)
            _face.Slot.ActiveSelf.Value = false;
    }

    private bool _standing;

    // true when the screen shows something without a pointer, like a paused or failed video. checked ten times a second
    private bool Standing(VideoProvider video)
    {
        if (_poll <= 0f)
        {
            _standing = video.URL.Value == null || !string.IsNullOrEmpty(video.LoadError.Value) || video.IsLoadPending
                || video.Looking != VideoLookup.None || !video.IsPlaying || !HasPicture(video);
        }
        return _standing;
    }

    private static bool HasPicture(VideoProvider video)
        => video.Asset is { IsReady: true, VideoWidth: > 0, VideoHeight: > 0 };

    // true when a user graph or component listens to the screen
    private bool ScreenIsTaken()
    {
        if (BeamListener.In(World) is { } heard && (heard.ContainsKey(Slot) || _displaySlot != null && heard.ContainsKey(_displaySlot)))
            return true;
        foreach (var component in _displaySlot?.Components ?? (IReadOnlyList<Component>)Array.Empty<Component>())
        {
            if (component is IInteractionTarget && component.Enabled.Value)
                return true;
        }
        return false;
    }

    private void SeekBy(float seconds)
    {
        var video = Provider;
        if (video == null || video.IsDestroyed || video.IsStreaming)
            return;
        float target = video.Position + seconds;
        if (target < 0f)
            target = 0f;
        double length = video.ClipLength;
        if (length > 0.0 && target > (float)length)
            target = (float)length;
        video.Position = target;
    }

    // STEREO

    // V=0 is texture row 0 the quads top edge, so left eye of TopBottomLR is the top half, offset 0 -xlinka
    public static void ApplyStereoLayout(UnlitMaterial material, StereoLayoutMode layout)
        => ApplyStereoLayout(material, layout, float2.One, float2.Zero);

    // base transform first, thats the 180 doubling, then the eye window on top so stereo 360 is one composed
    // transform not two fighting
    public static void ApplyStereoLayout(UnlitMaterial material, StereoLayoutMode layout, in float2 baseScale, in float2 baseOffset)
    {
        if (material == null || material.IsDestroyed)
            return;

        material.Tiling.Value = baseScale;
        material.TilingOffset.Value = baseOffset;

        if (layout == StereoLayoutMode.Custom)
            return;

        float2 eyeScale = float2.One;
        float2 leftOffset = float2.Zero;
        float2 rightOffset = float2.Zero;
        bool stereo = true;

        switch (layout)
        {
            case StereoLayoutMode.SideBySideLR:
                eyeScale = new float2(0.5f, 1f);
                leftOffset = float2.Zero;
                rightOffset = new float2(0.5f, 0f);
                break;
            case StereoLayoutMode.SideBySideRL:
                eyeScale = new float2(0.5f, 1f);
                leftOffset = new float2(0.5f, 0f);
                rightOffset = float2.Zero;
                break;
            case StereoLayoutMode.TopBottomLR:
                eyeScale = new float2(1f, 0.5f);
                leftOffset = float2.Zero;
                rightOffset = new float2(0f, 0.5f);
                break;
            case StereoLayoutMode.TopBottomRL:
                eyeScale = new float2(1f, 0.5f);
                leftOffset = new float2(0f, 0.5f);
                rightOffset = float2.Zero;
                break;
            default:
                stereo = false;
                break;
        }

        material.SeparateRightEye.Value = stereo;
        material.LeftEyeTiling.Value = baseScale * eyeScale;
        material.LeftEyeTilingOffset.Value = baseOffset * eyeScale + leftOffset;
        material.RightEyeTiling.Value = baseScale * eyeScale;
        material.RightEyeTilingOffset.Value = baseOffset * eyeScale + rightOffset;
    }

    private void ApplyStereo()
    {
        var layout = StereoLayout.Value;
        if (_displayMaterial != null && !_displayMaterial.IsDestroyed)
            ApplyStereoLayout(_displayMaterial, layout);

        var orbMaterial = OrbMaterial;
        if (orbMaterial != null && !orbMaterial.IsDestroyed)
        {
            var (scale, offset) = SphereTransform(Projection.Value);
            ApplyStereoLayout(orbMaterial, layout, scale, offset);
        }
    }

    private static (float2 scale, float2 offset) SphereTransform(VideoProjectionMode projection)
        => projection == VideoProjectionMode.Sphere180
            ? (new float2(2f, 1f), new float2(-1f, 0f))
            : (float2.One, float2.Zero);

    private void ApplyProjection()
    {
        var orb = Orb;
        if (orb == null)
            return;
        if (orb.Docked)
            Place(orb.Slot.ActiveSelf, Projection.Value != VideoProjectionMode.Flat);
        else
            orb.ShowForOwner();
    }

    private void ShowParts()
    {
        var chat = Chat;
        if (chat != null && !chat.Docked)
            chat.ShowForOwner();
        var stats = Stats;
        if (stats != null && !stats.Docked)
            stats.ShowForOwner();
        ApplyProjection();
    }

    // PER-FRAME

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        if (!_wired)
            Wire();

        var video = Provider;
        if (video == null || video.IsDestroyed)
            return;

        if (_wired && ControlsVersion.Value < CurrentControlsVersion)
        {
            HideOldControls();
            if (World is { IsAuthority: true })
                Upgrade();
        }

        float delta = World?.Time?.Delta ?? 0f;
        _poll -= delta;
        UpdateSurfaces(video);
        ShowParts();
        if (_wired)
            StepFace(video, delta);

        if (_poll > 0f)
            return;
        _poll = 0.1f;
        // the authority can swap the mesh of an old save after this machine already looked the parts up
        if (_wired && (_displayRenderer is not { IsDestroyed: false } || !ReferenceEquals(_displayRenderer.Mesh.Target, _wiredMesh)))
        {
            _wired = false;
            _lastDisplaySize = new float2(-1f, -1f);
            return;
        }
        if (_displayRenderer != null && !_displayRenderer.IsDestroyed)
            Shown.Set(_displayRenderer.Enabled, HasPicture(video) && string.IsNullOrEmpty(video.LoadError.Value));
        if (_face is { IsDestroyed: false } face && face.Slot.ActiveSelf.Value)
            face.Canvas.OpenToAll = ScreenIsTaken();
        if (World is { IsAuthority: true })
            SyncParts(video);
    }

    private static readonly string[] OldControls = { "Controls", "ControlsFrame", "LiveBadge" };
    private static readonly string[] OldNotes = { "AudioOnly", "Notice" };
    private static readonly string[] OldParts = { "Chat", "Stats", "Sphere" };

    // saves below version 5 have a bar under the screen. every machine hides it at once, the authority removes it
    private void HideOldControls()
    {
        foreach (var name in OldControls)
        {
            if (Slot.FindChild(name, recursive: false) is { IsDestroyed: false } old)
                Shown.Set(old.ActiveSelf, false);
        }
        foreach (var name in OldNotes)
        {
            if (_displaySlot?.FindChild(name, recursive: false) is { IsDestroyed: false } old)
                Shown.Set(old.ActiveSelf, false);
        }
    }

    // runs once per player. source, volume, parts and everything users attached stay - xlinka
    private void Upgrade()
    {
        double now = World.Time.TotalTime;
        if (Slot == null || Slot.IsDestroyed || now < _nextUpgrade)
            return;
        // a sealed player can refuse, then it keeps the old parts hidden
        _nextUpgrade = now + 30.0;
        try
        {
            if (ControlsVersion.Value < 3)
            {
                foreach (var name in OldParts)
                {
                    if (Slot.FindChild(name, recursive: false) is { IsDestroyed: false } old && old.GetComponent<VideoPlayerPart>() == null)
                        old.Destroy();
                }
            }
            foreach (var name in OldControls)
                MediaUpgrade.TakeAway(Slot.FindChild(name, recursive: false), Slot);
            foreach (var name in OldNotes)
                MediaUpgrade.TakeAway(_displaySlot?.FindChild(name, recursive: false), Slot);

            // a user can have put their own mesh on the screen, like a curved one, that stays
            if (_displaySlot is { IsDestroyed: false } display && _displayRenderer is { IsDestroyed: false } renderer
                && renderer.Mesh.Target is QuadMesh plain && ReferenceEquals(plain.Slot, display))
            {
                _displayMesh = display.GetOrAttachComponent<RoundedQuadMesh>();
                _displayMesh.DoubleSided.Value = false;
                _displayMesh.CornerSegments.Value = 8;
                renderer.Mesh.Target = _displayMesh;
            }
            if (_frameSlot is { IsDestroyed: false } frame && frame.GetComponent<MeshRenderer>() is { } edge
                && edge.Material.Target is CustomShaderMaterial glass && ReferenceEquals(glass.Slot, frame))
            {
                _frameMesh = MediaLook.Edge(frame);
                glass.Destroy();
            }
            if (ControlsVersion.Value < 6)
                SetBacking();
            ControlsVersion.Value = CurrentControlsVersion;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        LumoraLogger.Debug("VideoPlayer: brought a saved player up to date");
        _shown?.Prune();
        _wired = false;
        _lastDisplaySize = new float2(-1f, -1f);
        Wire();
    }

    // screen and frame get sized per machine for whatever picture its own decoder has, through local drives
    // a replicated size means every machine posting the same bloody value and a silent write gets refused for a
    // viewer who cant edit the player
    // docked companions are placed by the authority -xlinka
    private void UpdateSurfaces(VideoProvider video)
    {
        if (!_wired)
            return;

        var size = DisplaySize(video);

        // docked companion set can change without the picture resizing, one arrives from the authority or one gets
        // carried off, and each shifts the rest
        var chat = Chat;
        var stats = Stats;
        var orb = Orb;
        var docked = (chat != null && chat.Docked ? chat : null, stats != null && stats.Docked ? stats : null, orb != null && orb.Docked ? orb : null);
        if (size == _lastDisplaySize && docked == _lastDocked)
            return;
        var shown = Shown;
        bool held = true;
        float frame = size.x * MediaLook.FrameShare, corner = size.x * MediaLook.CornerShare;
        if (_displayMesh != null && !_displayMesh.IsDestroyed)
        {
            held &= shown.Set(_displayMesh.Size, size);
            held &= shown.Set(_displayMesh.CornerRadius, corner);
        }
        if (_displayQuad != null && !_displayQuad.IsDestroyed)
            held &= shown.Set(_displayQuad.Size, size);

        // must stay behind the picture, level with it or in front it eats every press on the controls
        if (_displayCollider != null && !_displayCollider.IsDestroyed)
        {
            held &= shown.Set(_displayCollider.Size, new float3(size.x + frame * 2f, size.y + frame * 2f, 0.02f));
            held &= shown.Set(_displayCollider.Offset, new float3(0f, 0f, -0.01f));
        }

        if (_frameMesh != null && !_frameMesh.IsDestroyed)
        {
            held &= shown.Set(_frameMesh.Size, new float2(size.x + frame * 2f, size.y + frame * 2f));
            held &= shown.Set(_frameMesh.CornerRadius, corner + frame);
        }
        Face?.SetScreen(size);

        if (docked.Item1 is { } dockedChat)
        {
            var chatSlot = dockedChat.Slot;
            float scale = size.y / TwitchChatPanel.PanelHeight;
            float chatWidth = TwitchChatPanel.PanelWidth * scale;
            float yaw = ChatYawDegrees * (MathF.PI / 180f);
            float half = chatWidth * 0.5f;
            Place(chatSlot.LocalScale, new float3(scale, scale, scale));
            Place(chatSlot.LocalRotation, floatQ.AxisAngle(float3.Up, yaw));
            // rotated about its middle, inner edge pulled back to the screen plane, outer edge forward by the same amount
            Place(chatSlot.LocalPosition,
                new float3(-(size.x * 0.5f + frame + ChatGap + half * MathF.Cos(yaw)), 0f, half * MathF.Sin(yaw)));
        }

        float rightEdge = size.x * 0.5f + frame;
        if (docked.Item2 is { } dockedStats)
        {
            var statsSlot = dockedStats.Slot;
            float scale = size.x / StatsCanvasWidth;
            float yaw = ChatYawDegrees * (MathF.PI / 180f);
            float half = VideoStatsPanel.PanelWidth * scale * 0.5f;
            Place(statsSlot.LocalScale, new float3(scale, scale, scale));
            Place(statsSlot.LocalRotation, floatQ.AxisAngle(float3.Up, -yaw));
            Place(statsSlot.LocalPosition,
                new float3(rightEdge + ChatGap + half * MathF.Cos(yaw), (size.y - VideoStatsPanel.PanelHeight * scale) * 0.5f, half * MathF.Sin(yaw)));
            rightEdge += ChatGap + (VideoStatsPanel.PanelWidth + VideoStatsPanel.FrameMargin) * scale * MathF.Cos(yaw);
        }

        if (docked.Item3 is { } dockedOrb)
        {
            // mesh keeps the normal orb radius, scale sizes it to the screen
            float radius = size.y * OrbHeightRatio * 0.5f;
            float orbScale = radius / MaterialOrb.Radius;
            Place(dockedOrb.Slot.LocalScale, new float3(orbScale, orbScale, orbScale));
            Place(dockedOrb.Slot.LocalPosition, new float3(rightEdge + OrbGap + radius, 0f, 0f));
        }

        // if another drive holds a field, retry next frame
        _lastDisplaySize = held ? size : new float2(-1f, -1f);
        _lastDocked = docked;
    }

    private float2 DisplaySize(VideoProvider video)
    {
        var asset = video.Asset;
        bool ready = asset != null && asset.IsReady;
        int videoWidth = ready ? asset!.VideoWidth : 0;
        int videoHeight = ready ? asset!.VideoHeight : 0;
        float aspect = videoWidth > 0 && videoHeight > 0 ? (float)videoHeight / videoWidth : DefaultAspect;
        float width = DisplayWidth.Value;
        if (width < 0.05f)
            width = 0.05f;
        var compensation = SizeCompensation.Value;
        return new float2(width * compensation.x, width * aspect * compensation.y);
    }

    // docked companions are grabbable so placement and visibility are shared
    // authority writes them through upkeep so a held players parts still follow, a local drive would give the grab a
    // field nobody sends -xlinka
    private void Place<T>(Sync<T> field, T value)
    {
        if (World is not { IsAuthority: true } world || field.IsDestroyed || System.Collections.Generic.EqualityComparer<T>.Default.Equals(field.Value, value))
            return;
        using var keep = world.DataModelPermissions?.EnterUiUpkeep(this);
        if (field.IsWriteAllowedQuietly())
            field.Value = value;
    }

    internal string ShownTitle(out string site)
    {
        var video = Provider;
        site = SiteOf(video?.URL.Value);
        string title = video == null ? string.Empty : TitleFor(video);
        if (title == site)
            site = string.Empty;
        return title;
    }

    private static readonly (string Host, string Name)[] Sites =
    {
        ("youtube.com", "YouTube"), ("youtu.be", "YouTube"), ("twitch.tv", "Twitch"), ("vimeo.com", "Vimeo"), ("soundcloud.com", "SoundCloud"),
        ("dailymotion.com", "Dailymotion"), ("reddit.com", "Reddit"), ("dropbox.com", "Dropbox"), ("twitter.com", "X"), ("x.com", "X"), ("bsky.app", "Bluesky"),
    };

    private static string SiteOf(Uri? url)
    {
        if (url is not { IsAbsoluteUri: true, IsFile: false } || string.IsNullOrEmpty(url.Host) || url.Scheme is "local" or "lumora")
            return string.Empty;
        string host = url.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? url.Host[4..] : url.Host;
        foreach (var (known, name) in Sites)
        {
            if (host.Equals(known, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + known, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        return host;
    }

    private static string TitleFor(VideoProvider video)
    {
        string title = video.Title.Value;
        if (!string.IsNullOrEmpty(title))
            return title;

        var url = video.URL.Value;
        if (url == null)
            return string.Empty;
        if (url.IsAbsoluteUri && !url.IsFile && !string.IsNullOrEmpty(url.Host))
            return SiteOf(url) is { Length: > 0 } site ? site : url.Host;

        string name = System.IO.Path.GetFileName(url.IsAbsoluteUri && url.IsFile ? url.LocalPath : url.OriginalString);
        return string.IsNullOrEmpty(name) ? url.OriginalString : name;
    }

    // RECONNECT

    // lookups only never create, this runs on a peer that received the item and building here gives the world two of
    // every fucking part
    private void Wire()
    {
        if (_wired || Slot == null || Slot.IsDestroyed)
            return;

        // slots arrive one at a time, wait until the renderer has its mesh
        _displaySlot = Slot.FindChild("Display", recursive: false);
        _frameSlot = Slot.FindChild("Frame", recursive: false);
        _displayRenderer = _displaySlot?.GetComponent<MeshRenderer>();
        if (_displayRenderer?.Mesh.Target == null)
            return;

        _wired = true;
        _built = true;
        _shown?.Prune();

        _wiredMesh = _displayRenderer.Mesh.Target;
        _displayMesh = _displaySlot!.GetComponent<RoundedQuadMesh>();
        _displayQuad = _displaySlot.GetComponent<QuadMesh>();
        _displayCollider = _displaySlot.GetComponent<BoxCollider>();
        _displayMaterial = _displaySlot.GetComponent<UnlitMaterial>();
        _frameMesh = _frameSlot?.GetComponent<RoundedQuadMesh>();
        if (_sense is not { IsDestroyed: false })
            _sense = VideoTouchSense.Make(this);
    }

    internal float2 ShownSize => _lastDisplaySize;

    // per-machine display state, derived locally from the shared state
    private LocalDriveSet Shown => _shown ??= new LocalDriveSet(this);

    private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
}
