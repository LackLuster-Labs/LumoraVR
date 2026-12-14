// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Magnets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.Twitch;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Localization;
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
public sealed class VideoPlayer : Component, IPlayable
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
    private const int CurrentControlsVersion = 4;

    // controls canvas is in pixels, scaled to the screen width like the import dialogs, keeps layout numbers readable
    private const float CanvasWidth = 1280f;
    private const float CanvasHeight = 220f;

    // metres between screen bottom and controls top, and bar pitch about that top edge, bottom forward face up
    private const float ControlsGap = 0.04f;
    private const float ControlsTiltDegrees = 14f;

    // bar backing margin, in bar pixels (bar is scaled to screen width)
    private const float ControlsFrameMargin = 26f;

    // frame overhang past the screen, and how far behind it sits
    private const float FrameMargin = 0.02f;
    private const float FrameDepth = 0.004f;

    // 360/180 view is an orb beside the screen, not a dome
    // diameter follows screen height, sits one gap past the frame's right edge
    private const float OrbHeightRatio = 0.9f;
    private const float OrbGap = 0.06f;

    private const float ChatGap = 0.05f;
    private const float ChatYawDegrees = 22f;
    // air between the chat columns bezel and the options column bezel when both are out
    private const float OptionsGap = 0.03f;


    // live badge, in the controls' pixel space
    private const float LiveBadgeWidth = 132f;
    private const float LiveBadgeHeight = 46f;
    private const float LiveBadgeMargin = 18f;

    private const float DefaultAspect = 9f / 16f;

    // failure text on the screen, as a share of the screen width, wrapped since a text mesh never wraps itself
    private const float NoticeTextScale = 0.035f;
    private const int NoticeLineLength = 38;
    private const int NoticeMaxLines = 4;

    private const float SeekStep = 10f;

    private Slot? _displaySlot;
    private Slot? _frameSlot;
    private Slot? _controlsSlot;
    private Slot? _controlsFrameSlot;
    private Slot? _audioOnlySlot;
    private Slot? _noticeSlot;
    private TextRenderer? _noticeText;

    private QuadMesh? _displayMesh;
    private MeshRenderer? _displayRenderer;
    private RoundedQuadMesh? _frameMesh;
    private BoxCollider? _displayCollider;
    private UnlitMaterial? _displayMaterial;
    private FontProvider? _font;

    private Text? _titleLabel;
    private Text? _engineLabel;
    private Text? _liveBadge;
    private Text? _statusLabel;
    private Text? _timeLabel;
    private Text? _playLabel;
    private Button? _playButton;
    private Button? _loopButton;
    private Button? _optionsButton;
    private Button? _statsButton;
    private Button? _chatButton;
    private Slot? _liveBadgeSlot;
    private FontProvider? _titleFont;
    private Slider? _timeline;
    private Slider? _volumeSlider;
    private Text? _volumeValue;
    private TextInput? _sourceInput;

    private bool _built;
    private bool _wired;
    private bool _subscribed;
    private float _labelPoll;
    private float2 _lastDisplaySize = new float2(-1f, -1f);
    private (VideoPlayerPart? Chat, VideoPlayerPart? Stats, VideoPlayerPart? Orb) _lastDocked;
    private bool _toggleStateKnown;
    private bool _lastLoop;
    private bool _lastOptions;
    private Slot? _optionsSlot;
    private float2 _optionsPlacedFor = new float2(-1f, -1f);
    private VideoPlayerPart? _optionsBesideChat;
    private bool _lastStats;
    private bool _lastChat;
    private LocalDriveSet? _shown;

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
        if (_subscribed && _sourceInput != null && !_sourceInput.IsDestroyed)
            _sourceInput.EditingFinished -= OnSourceEditingFinished;
        _subscribed = false;
        // carried-off companions go with the player. a hidden part can't catch this itself, inactive slots get no
        // updates
        // docked ones are children and already went. raw targets, the plain ones read null during removal
        if (_optionsSlot is { IsDestroyed: false } options)
            options.Destroy();
        _optionsSlot = null;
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

        BuildFont();
        BuildDisplay(video);
        BuildLiveBadge();
        BuildFrame();
        BuildControls(video, audio);
        ControlsVersion.Value = CurrentControlsVersion;
        if (World is { IsAuthority: true })
            SyncParts(video);

        _wired = true;
        ApplyProjection();
        ApplyStereo();
        UpdateSurfaces(video);
    }

    private void BuildFont()
    {
        var fontSlot = Slot.FindChildOrAdd("Font");
        _font = fontSlot.GetOrAttachComponent<FontProvider>();
        // text with no font draws fuck all so set a face here, dont trust whatever the world registered
        var url = ImportPanel.ResolveFontUrl(World) ?? DashTheme.FontRegular;
        _font.URL.Value = url;
        if (_font.FallbackURLs.Count == 0)
            _font.FallbackURLs.Add(DashTheme.FontRegular);

        var boldSlot = fontSlot.FindChildOrAdd("FontBold");
        _titleFont = boldSlot.GetOrAttachComponent<FontProvider>();
        _titleFont.URL.Value = DashTheme.FontSemibold;
        if (_titleFont.FallbackURLs.Count == 0)
            _titleFont.FallbackURLs.Add(DashTheme.FontRegular);
    }

    private void BuildDisplay(VideoProvider video)
    {
        _displaySlot = Slot.FindChildOrAdd("Display");
        _displayMesh = _displaySlot.GetOrAttachComponent<QuadMesh>();
        _displayMesh.DoubleSided.Value = false;

        _displayMaterial = _displaySlot.GetOrAttachComponent<UnlitMaterial>();
        _displayMaterial.BaseTexture.Target = video;
        _displayMaterial.BlendMode.Value = BlendMode.Opaque;
        _displayMaterial.Culling.Value = Culling.None;
        _displayMaterial.BaseColor.Value = colorHDR.White;

        var renderer = _displaySlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _displayMesh;
        renderer.Material.Target = _displayMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _displayRenderer = renderer;

        _displayCollider = _displaySlot.GetOrAttachComponent<BoxCollider>();

        // readable side of a quad is +Z, this sits just in front of it
        _audioOnlySlot = _displaySlot.FindChildOrAdd("AudioOnly");
        _audioOnlySlot.LocalPosition.Value = new float3(0f, 0f, 0.002f);
        var audioOnlyText = _audioOnlySlot.GetOrAttachComponent<TextRenderer>();
        LocaleTextRegistry.Bind(audioOnlyText.Text, MediaLocale.AudioOnly);
        audioOnlyText.Size.Value = 0.08f;
        audioOnlyText.Color.Value = DashTheme.TextMuted;
        if (_font != null)
            audioOnlyText.Font.Target = _font;
        audioOnlyText.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        audioOnlyText.VerticalAlign.Value = TextVerticalAlignment.Middle;
        _audioOnlySlot.ActiveSelf.Value = false;

        BuildNotice();
    }

    // why a source wont play, in front of the screen where its picture would be
    private void BuildNotice()
    {
        if (_displaySlot == null || _displaySlot.IsDestroyed)
            return;
        _noticeSlot = _displaySlot.FindChildOrAdd("Notice");
        _noticeSlot.LocalPosition.Value = new float3(0f, 0f, 0.002f);
        _noticeText = _noticeSlot.GetOrAttachComponent<TextRenderer>();
        _noticeText.Size.Value = NoticeTextScale;
        _noticeText.Color.Value = DashTheme.Negative;
        if (_font != null)
            _noticeText.Font.Target = _font;
        _noticeText.HorizontalAlign.Value = TextHorizontalAlignment.Center;
        _noticeText.VerticalAlign.Value = TextVerticalAlignment.Middle;
        _noticeSlot.ActiveSelf.Value = false;
    }

    private void BuildLiveBadge()
    {
        if (_displaySlot == null)
            return;

        // beside the screen slot not under it, a canvas under the picture slot never draws ffs
        _liveBadgeSlot = Slot.FindChildOrAdd("LiveBadge");
        var rect = _liveBadgeSlot.GetOrAttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(LiveBadgeWidth * -0.5f, LiveBadgeHeight * -0.5f);
        rect.OffsetMax.Value = new float2(LiveBadgeWidth * 0.5f, LiveBadgeHeight * 0.5f);
        _liveBadgeSlot.GetOrAttachComponent<Canvas>();
        var panel = _liveBadgeSlot.GetComponent<RoundedPanel>() ?? _liveBadgeSlot.AttachComponent<RoundedPanel>();
        panel.Color.Value = DashTheme.Negative;
        panel.CornerRadius.Value = DashTheme.RadiusControl;
        panel.OutlineThickness.Value = 0f;

        var label = _liveBadgeSlot.FindChildOrAdd("Label");
        FillRect(label);
        if (label.GetComponent<Text>() == null)
        {
            var ui = new UIBuilder(label);
            ui.Font(_titleFont);
            var text = ui.Text("VideoPlayer.Live".AsLocale("LIVE"), 24f, DashTheme.Text);
            FillRect(text.Slot);
            text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            text.WordWrap.Value = false;
        }
        _liveBadgeSlot.ActiveSelf.Value = false;
    }

    private void BuildFrame()
    {
        _frameSlot = Slot.FindChildOrAdd("Frame");
        _frameSlot.LocalPosition.Value = new float3(0f, 0f, -FrameDepth);
        _frameMesh = _frameSlot.GetOrAttachComponent<RoundedQuadMesh>();
        _frameMesh.CornerRadius.Value = 0.02f;
        _frameMesh.CornerSegments.Value = 4;
        _frameMesh.DoubleSided.Value = false;

        var frameMaterial = DashGlass.Attach(_frameSlot);

        var renderer = _frameSlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _frameMesh;
        renderer.Material.Target = frameMaterial;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    // CONTROLS

    private void BuildControls(VideoProvider video, WorldAudioOutput audio)
    {
        _controlsSlot = Slot.FindChildOrAdd("Controls");
        var rect = _controlsSlot.GetOrAttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        _controlsSlot.GetOrAttachComponent<Canvas>();

        var background = _controlsSlot.GetComponent<RoundedPanel>() ?? _controlsSlot.AttachComponent<RoundedPanel>();
        background.Color.Value = DashTheme.GlassBackdrop;
        background.CornerRadius.Value = DashTheme.RadiusPanel;
        background.OutlineColor.Value = DashTheme.OutlineStrong;
        background.OutlineThickness.Value = DashTheme.OutlineWidth;

        // sibling of the canvas not a child, a mesh under a canvas slot counts as canvas content and hides what it backs
        _controlsFrameSlot = Slot.FindChildOrAdd("ControlsFrame");
        var frameMesh = _controlsFrameSlot.GetOrAttachComponent<RoundedQuadMesh>();
        frameMesh.Size.Value = new float2(CanvasWidth + ControlsFrameMargin * 2f, CanvasHeight + ControlsFrameMargin * 2f);
        frameMesh.CornerRadius.Value = ControlsFrameMargin;
        frameMesh.CornerSegments.Value = 4;
        frameMesh.DoubleSided.Value = false;
        var frameMaterial = DashGlass.Attach(_controlsFrameSlot);
        var frameRenderer = _controlsFrameSlot.GetOrAttachComponent<MeshRenderer>();
        frameRenderer.Mesh.Target = frameMesh;
        frameRenderer.Material.Target = frameMaterial;
        frameRenderer.ShadowCastMode.Value = ShadowCastMode.Off;

        var content = _controlsSlot.FindChildOrAdd("Content");
        FillRect(content);
        // own chunk so buttons draw above the backdrop on the canvas root
        content.GetOrAttachComponent<DrawBatchRoot>();
        if (content.ChildCount == 0)
            BuildControlRows(content, video, audio);
    }

    private void BuildControlRows(Slot content, VideoProvider video, WorldAudioOutput audio)
    {
        var ui = new UIBuilder(content);
        ui.Font(_font);
        ui.FontSize(16f);
        ui.TextColor(DashTheme.Text);
        ui.ForegroundColor(DashTheme.Accent);
        ui.BackgroundColor(DashTheme.Surface);

        var column = ui.VerticalLayout(6f, 10f);
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.Center;
        FillRect(ui.Current);

        BuildTitleRow(ui);
        BuildTimelineRow(ui, video);
        BuildTransportRow(ui, audio);
        BuildSourceRow(ui);

        ui.Ascend();
    }

    private void BuildTitleRow(UIBuilder ui)
    {
        ui.PushStyle();
        RowHeight(ui, 32f);
        ui.HorizontalLayout(8f);

        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        ui.Font(_titleFont);
        _titleLabel = Label(ui, "TitleLabel", LocaleManager.ResolveEnglish(MediaLocale.NoVideo), 22f, DashTheme.Text, TextHorizontalAlignment.Left);
        ui.Font(_font);
        ui.PopStyle();

        ui.PushStyle().MinWidth(150f).PreferredWidth(150f).FlexibleWidth(0f);
        _engineLabel = Label(ui, "EngineLabel", string.Empty, 14f, DashTheme.TextMuted, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.PushStyle().MinWidth(60f).PreferredWidth(60f).FlexibleWidth(0f);
        _liveBadge = Label(ui, "LiveBadge", string.Empty, 15f, DashTheme.Negative, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.PushStyle().MinWidth(280f).PreferredWidth(280f).FlexibleWidth(0f);
        _statusLabel = Label(ui, "StatusLabel", string.Empty, 14f, DashTheme.TextDim, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.Ascend();
        ui.PopStyle();
    }

    private void BuildTimelineRow(UIBuilder ui, VideoProvider video)
    {
        ui.PushStyle();
        RowHeight(ui, 30f);
        ui.HorizontalLayout(10f);

        _timeline = ui.Slider(0f, 0f, 1f, null, DashTheme.Field);
        _timeline.Slot.Name.Value = "Timeline";
        Metrics(_timeline.Slot, 0f, 0f, 1f, 24f, 24f, 0f);

        // playhead drives the slider and the slider seeks back through the same link
        // only a hand write moves the value off last frame's drive, that diff is the scrub. a drive reading its own
        // output would seek every frame
        var driver = _timeline.Slot.GetOrAttachComponent<PlaybackTimeDriver>();
        driver.Player.Target = video;
        driver.ByFraction.Value = true;
        driver.WriteBack.Value = true;
        driver.Target.DriveTarget(_timeline.Value);

        ui.PushStyle().MinWidth(190f).PreferredWidth(190f).FlexibleWidth(0f);
        _timeLabel = Label(ui, "TimeLabel", "0:00 / 0:00", 15f, DashTheme.TextDim, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.Ascend();
        ui.PopStyle();
    }

    private void BuildTransportRow(UIBuilder ui, WorldAudioOutput audio)
    {
        ui.PushStyle();
        RowHeight(ui, 40f);
        ui.HorizontalLayout(6f);

        ui.PushStyle().MinWidth(110f).PreferredWidth(110f).FlexibleWidth(0f);
        // the play label is each machine's own through Show, the English here is only what a save keeps
        _playButton = ui.Button(LocaleManager.ResolveEnglish(MediaLocale.Play), OnPlayPausePressed, DashTheme.Surface);
        _playButton.Slot.Name.Value = "PlayPause";
        _playLabel = ChildText(_playButton);
        ui.PopStyle();

        ui.PushStyle().MinWidth(90f).PreferredWidth(90f).FlexibleWidth(0f);
        ui.Button(MediaLocale.Stop, OnStopPressed, DashTheme.Surface);
        _loopButton = ui.Button(MediaLocale.Loop, OnLoopPressed, DashTheme.Surface);
        _loopButton.Slot.Name.Value = "Loop";
        ui.PopStyle();

        ui.PushStyle().MinWidth(80f).PreferredWidth(80f).FlexibleWidth(0f);
        ui.Button("-10s", OnSeekBackPressed, DashTheme.Surface);
        ui.Button("+10s", OnSeekForwardPressed, DashTheme.Surface);
        ui.PopStyle();

        // audio track, subtitles and local or global sound, each persons own, in a column that pops out the side
        ui.PushStyle().MinWidth(120f).PreferredWidth(120f).FlexibleWidth(0f);
        _optionsButton = ui.Button("VideoPlayer.Options".AsLocale("Options"), OnOptionsPressed, DashTheme.Surface);
        _optionsButton.Slot.Name.Value = "Options";
        ui.PopStyle();

        // labelled with its level, a bare bar under the timeline looks like a second timeline
        ui.PushStyle().MinWidth(84f).PreferredWidth(84f).FlexibleWidth(0f);
        LocaleTextRegistry.Bind(Label(ui, "VolumeLabel", string.Empty, 15f, DashTheme.TextMuted, TextHorizontalAlignment.Right), MediaLocale.Volume);
        ui.PopStyle();

        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        float initial = MathF.Sqrt(Clamp01(audio.Volume.Value));
        _volumeSlider = ui.Slider(initial, 0f, 1f, OnVolumeChanged, DashTheme.Field);
        _volumeSlider.Slot.Name.Value = "Volume";
        Metrics(_volumeSlider.Slot, 160f, 160f, 1f, 24f, 24f, 0f);
        ui.PopStyle();

        ui.PushStyle().MinWidth(60f).PreferredWidth(60f).FlexibleWidth(0f);
        _volumeValue = Label(ui, "VolumeValue", VolumeText(initial), 15f, DashTheme.TextDim, TextHorizontalAlignment.Left);
        ui.PopStyle();

        ui.Ascend();
        ui.PopStyle();
    }

    private static string VolumeText(float sliderValue) => $"{MathF.Round(Clamp01(sliderValue) * 100f):0}%";

    private void BuildSourceRow(UIBuilder ui)
    {
        ui.PushStyle();
        RowHeight(ui, 34f);
        ui.HorizontalLayout(6f);

        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        _sourceInput = ui.TextInput(string.Empty, string.Empty, null, false, DashTheme.Field);
        LocaleTextRegistry.Bind(_sourceInput.Placeholder, MediaLocale.SourceHint);
        // renaming the field is safe, TextInput finds its text by the child named "Text"
        _sourceInput.Slot.Name.Value = "Source";
        _sourceInput.SetSubmitAction(OnSourceSubmitted);
        ui.PopStyle();

        ui.PushStyle().MinWidth(90f).PreferredWidth(90f).FlexibleWidth(0f);
        ui.Button(MediaLocale.Load, OnLoadPressed, DashTheme.Accent);
        ui.PopStyle();

        ui.PushStyle().MinWidth(80f).PreferredWidth(80f).FlexibleWidth(0f);
        ui.Button(MediaLocale.Flat, OnFlatPressed, DashTheme.Surface);
        ui.Button("360", OnSphere360Pressed, DashTheme.Surface);
        ui.Button("180", OnSphere180Pressed, DashTheme.Surface);
        ui.PushStyle().MinWidth(100f).PreferredWidth(100f);
        ui.Button(MediaLocale.Stereo, OnStereoPressed, DashTheme.Surface);
        ui.PopStyle();
        _statsButton = ui.Button("VideoPlayer.Stats".AsLocale("Stats"), OnStatsPressed, DashTheme.Surface);
        _statsButton.Slot.Name.Value = "Stats";
        // shown only when the URL has a chat, reopens a closed chat
        _chatButton = ui.Button("VideoPlayer.Chat".AsLocale("Chat"), OnChatPressed, DashTheme.Surface);
        _chatButton.Slot.Name.Value = "ChatToggle";
        ui.PopStyle();

        ui.Ascend();
        ui.PopStyle();
    }

    // ACTIONS
    // method groups not closures, Button stores target + method name and a closure only lives in this process so a
    // duplicated player comes up fucking dead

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

    [SyncMethod]
    public void OnLoadPressed(Button button, UIInteractionContext context)
    {
        if (_sourceInput != null && !_sourceInput.IsDestroyed)
            SetSource(_sourceInput.Text.Value);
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
        Show(_volumeValue, VolumeText(t));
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

    private void OnSourceEditingFinished(TextInput input, string text) => SetSource(text);

    // OPTIONS COLUMN
    // a local slot on the machine that opened it, so it opens, closes and picks for that one person. never sent,
    // never saved, gone with the player -xlinka

    public bool OptionsOpen => _optionsSlot is { IsDestroyed: false } slot && slot.ActiveSelf.Value;

    public VideoOptionsPanel? Options => _optionsSlot is { IsDestroyed: false } slot ? slot.GetComponent<VideoOptionsPanel>() : null;

    public void ToggleOptions()
    {
        if (OptionsOpen)
            CloseOptions();
        else
            OpenOptions();
    }

    public void OpenOptions()
    {
        if (Slot == null || Slot.IsDestroyed || World == null)
            return;
        if (_optionsSlot == null || _optionsSlot.IsDestroyed)
        {
            _optionsSlot = Slot.AddLocalSlot("OptionsColumn");
            var panel = _optionsSlot.AttachComponent<VideoOptionsPanel>();
            panel.Player.Target = this;
        }
        _optionsSlot.ActiveSelf.Value = true;
        _optionsPlacedFor = new float2(-1f, -1f);
        _toggleStateKnown = false;
        var video = Provider;
        if (video != null && !video.IsDestroyed)
            PlaceOptions(video);
    }

    public void CloseOptions()
    {
        if (_optionsSlot is { IsDestroyed: false } slot)
            slot.ActiveSelf.Value = false;
        _toggleStateKnown = false;
    }

    // left of the screen in the plane the chat column sits in, and past the chat when thats docked so the two never
    // overlap. stats and the orb only ever go right
    private void PlaceOptions(VideoProvider video)
    {
        var slot = _optionsSlot;
        if (slot == null || slot.IsDestroyed || !slot.ActiveSelf.Value)
            return;
        var size = DisplaySize(video);
        var chat = Chat;
        var beside = chat != null && chat.Docked ? chat : null;
        if (size == _optionsPlacedFor && ReferenceEquals(beside, _optionsBesideChat))
            return;
        _optionsPlacedFor = size;
        _optionsBesideChat = beside;

        float scale = size.y / VideoOptionsPanel.PanelHeight;
        float yaw = ChatYawDegrees * (MathF.PI / 180f);
        float along = VideoOptionsPanel.PanelWidth * scale * 0.5f;
        if (beside != null)
        {
            float chatScale = size.y / TwitchChatPanel.PanelHeight;
            along += TwitchChatPanel.PanelWidth * chatScale + TwitchChatPanel.FrameMargin * chatScale
                + OptionsGap + VideoOptionsPanel.FrameMargin * scale;
        }
        var outward = new float3(-MathF.Cos(yaw), 0f, MathF.Sin(yaw));
        slot.LocalScale.Value = new float3(scale, scale, scale);
        slot.LocalRotation.Value = floatQ.AxisAngle(float3.Up, yaw);
        slot.LocalPosition.Value = new float3(-(size.x * 0.5f + FrameMargin + ChatGap), 0f, 0f) + outward * along;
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

        // rows the authority rebuilt for an old save upgrade show up as destroyed refs, look the controls up again
        // once the new rows arrive
        if (_wired && _playButton is { IsDestroyed: true })
        {
            _wired = false;
            _subscribed = false;
        }
        if (!_wired)
            Wire();

        var video = Provider;
        if (video == null || video.IsDestroyed)
            return;

        if (World is { IsAuthority: true } && _wired && ControlsVersion.Value < CurrentControlsVersion)
            Upgrade(video);

        UpdateSurfaces(video);
        ShowParts();
        PlaceOptions(video);

        float delta = World?.Time?.Delta ?? 0f;
        _labelPoll -= delta;
        if (_labelPoll > 0f)
            return;
        _labelPoll = 0.1f;
        UpdateLabels(video);
        if (World is { IsAuthority: true })
            SyncParts(video);
    }

    // older saves keep companions inside under fixed names and the rows have no volume readout, chat toggle or options
    // companions rebuild from the players state so settings survive, rows rebuild in place, every peer looks its
    // controls up again
    // version 3 rows are current and only lack the failure notice on the screen, so they stay - xlinka
    private void Upgrade(VideoProvider video)
    {
        if (Slot == null || Slot.IsDestroyed)
            return;
        var audio = AudioOutput.Target;
        var content = _controlsSlot?.FindChild("Content", recursive: false);
        bool rebuildRows = ControlsVersion.Value < 3;
        if (rebuildRows && _subscribed && _sourceInput != null && !_sourceInput.IsDestroyed)
            _sourceInput.EditingFinished -= OnSourceEditingFinished;
        if (rebuildRows)
            _subscribed = false;
        try
        {
            if (rebuildRows)
            {
                foreach (var name in LegacyPartNames)
                {
                    var old = Slot.FindChild(name, recursive: false);
                    if (old != null && !old.IsDestroyed && old.GetComponent<VideoPlayerPart>() == null)
                        old.Destroy();
                }
                if (content != null && audio != null && !audio.IsDestroyed)
                {
                    var rows = new System.Collections.Generic.List<Slot>(content.Children);
                    foreach (var row in rows)
                        row.Destroy();
                    BuildControlRows(content, video, audio);
                }
            }
            BuildNotice();
            ControlsVersion.Value = CurrentControlsVersion;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        LumoraLogger.Debug("VideoPlayer: brought a saved player's controls and companions up to date");
        _wired = false;
        _toggleStateKnown = false;
        _lastDisplaySize = new float2(-1f, -1f);
        Wire();
        SyncParts(video);
    }

    private static readonly string[] LegacyPartNames = { "Chat", "Stats", "Sphere" };

    // screen, frame, badge and controls get sized per machine for whatever picture its own decoder has, through local
    // drives
    // a replicated size means every machine posting the same bloody value and a silent write gets refused for a
    // viewer who cant edit the player
    // docked companions are placed by the authority -xlinka
    private void UpdateSurfaces(VideoProvider video)
    {
        if (_displayMesh == null || _displayMesh.IsDestroyed)
            return;

        var asset = video.Asset;
        bool ready = asset != null && asset.IsReady;
        bool hasPicture = ready && asset!.VideoWidth > 0 && asset.VideoHeight > 0;
        var size = DisplaySize(video);
        ShowActive(_audioOnlySlot, ready && !hasPicture);

        // docked companion set can change without the picture resizing, one arrives from the authority or one gets
        // carried off, and each shifts the rest
        var chat = Chat;
        var stats = Stats;
        var orb = Orb;
        var docked = (chat != null && chat.Docked ? chat : null, stats != null && stats.Docked ? stats : null, orb != null && orb.Docked ? orb : null);
        if (size == _lastDisplaySize && docked == _lastDocked)
            return;
        var shown = Shown;
        bool held = shown.Set(_displayMesh.Size, size);

        if (_displayCollider != null && !_displayCollider.IsDestroyed)
            held &= shown.Set(_displayCollider.Size, new float3(size.x, size.y, 0.02f));

        if (_frameMesh != null && !_frameMesh.IsDestroyed)
            held &= shown.Set(_frameMesh.Size, new float2(size.x + FrameMargin * 2f, size.y + FrameMargin * 2f));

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
                new float3(-(size.x * 0.5f + FrameMargin + ChatGap + half * MathF.Cos(yaw)), 0f, half * MathF.Sin(yaw)));
        }

        float rightEdge = size.x * 0.5f + FrameMargin;
        if (docked.Item2 is { } dockedStats)
        {
            var statsSlot = dockedStats.Slot;
            float scale = size.x / CanvasWidth;
            float yaw = ChatYawDegrees * (MathF.PI / 180f);
            float half = VideoStatsPanel.PanelWidth * scale * 0.5f;
            Place(statsSlot.LocalScale, new float3(scale, scale, scale));
            Place(statsSlot.LocalRotation, floatQ.AxisAngle(float3.Up, -yaw));
            Place(statsSlot.LocalPosition,
                new float3(rightEdge + ChatGap + half * MathF.Cos(yaw), size.y * 0.5f - VideoStatsPanel.PanelHeight * scale * 0.5f - FrameMargin, half * MathF.Sin(yaw)));
            rightEdge += ChatGap + VideoStatsPanel.PanelWidth * scale * MathF.Cos(yaw) + ControlsFrameMargin * scale;
        }

        if (_liveBadgeSlot != null && !_liveBadgeSlot.IsDestroyed)
        {
            float scale = size.x / CanvasWidth;
            float badgeWidth = LiveBadgeWidth * scale;
            float badgeHeight = LiveBadgeHeight * scale;
            float margin = LiveBadgeMargin * scale;
            held &= shown.Set(_liveBadgeSlot.LocalScale, new float3(scale, scale, scale));
            held &= shown.Set(_liveBadgeSlot.LocalPosition,
                new float3(size.x * 0.5f - badgeWidth * 0.5f - margin, size.y * 0.5f - badgeHeight * 0.5f - margin, 0.003f));
        }

        if (docked.Item3 is { } dockedOrb)
        {
            // mesh keeps the normal orb radius, scale sizes it to the screen
            float radius = size.y * OrbHeightRatio * 0.5f;
            float orbScale = radius / MaterialOrb.Radius;
            Place(dockedOrb.Slot.LocalScale, new float3(orbScale, orbScale, orbScale));
            Place(dockedOrb.Slot.LocalPosition, new float3(rightEdge + OrbGap + radius, 0f, 0f));
        }

        if (_controlsSlot != null && !_controlsSlot.IsDestroyed)
        {
            float scale = size.x / CanvasWidth;
            held &= shown.Set(_controlsSlot.LocalScale, new float3(scale, scale, scale));
            float controlsHeight = CanvasHeight * scale;
            float tilt = ControlsTiltDegrees * (MathF.PI / 180f);
            float sin = MathF.Sin(tilt);
            float cos = MathF.Cos(tilt);
            float half = controlsHeight * 0.5f;
            // pitched about the top edge, which stays on the screen plane one gap below
            var controlsPosition = new float3(0f, -(size.y * 0.5f + ControlsGap + half * cos), half * sin);
            var controlsRotation = floatQ.AxisAngle(new float3(1f, 0f, 0f), -tilt);
            held &= shown.Set(_controlsSlot.LocalPosition, controlsPosition);
            held &= shown.Set(_controlsSlot.LocalRotation, controlsRotation);
            if (_controlsFrameSlot != null && !_controlsFrameSlot.IsDestroyed)
            {
                var normal = new float3(0f, sin, cos);
                held &= shown.Set(_controlsFrameSlot.LocalScale, new float3(scale, scale, scale));
                held &= shown.Set(_controlsFrameSlot.LocalRotation, controlsRotation);
                held &= shown.Set(_controlsFrameSlot.LocalPosition, controlsPosition - normal * FrameDepth);
            }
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

    private void UpdateLabels(VideoProvider video)
    {
        bool streaming = video.IsStreaming;
        double length = video.ClipLength;

        Show(_titleLabel, TitleFor(video));
        Show(_engineLabel, video.ActiveBackend.Value);
        Show(_liveBadge, string.Empty);
        ShowActive(_liveBadgeSlot, streaming);

        string error = video.LoadError.Value;
        ShowScreenState(video, error);
        if (!string.IsNullOrEmpty(error))
        {
            Show(_statusLabel, error);
            ShowColor(_statusLabel, DashTheme.Negative);
        }
        else if (video.IsLoadPending)
        {
            Show(_statusLabel, MediaLocale.Loading.Resolve());
            ShowColor(_statusLabel, DashTheme.TextDim);
        }
        else
        {
            Show(_statusLabel, string.Empty);
        }

        ShowActive(_timeline?.Slot, !streaming);
        Show(_timeLabel, streaming
            ? MediaLocale.Live.Resolve()
            : $"{FormatTime(video.Position)} / {FormatTime(length > 0.0 ? length : 0.0)}");

        Show(_playLabel, (video.IsPlaying ? MediaLocale.Pause : MediaLocale.Play).Resolve());

        var audio = AudioOutput.Target;
        bool loop = video.Loop;
        bool options = OptionsOpen;
        bool stats = ShowStats.Value;
        bool chat = ShowChat.Value;
        if (!_toggleStateKnown || loop != _lastLoop || options != _lastOptions || stats != _lastStats || chat != _lastChat)
        {
            _lastLoop = loop;
            _lastOptions = options;
            _lastStats = stats;
            _lastChat = chat;
            _toggleStateKnown = Highlight(_loopButton, loop) & Highlight(_optionsButton, options)
                & Highlight(_statsButton, stats) & Highlight(_chatButton, chat);
        }
        ShowActive(_chatButton?.Slot, TwitchChat.ChannelFromUrl(video.URL.Value).Length > 0);

        // held from the first poll so a drag only sends the volume, never the sliders own value
        if (_volumeSlider != null && !_volumeSlider.IsDestroyed && audio != null && !audio.IsDestroyed)
        {
            float wanted = MathF.Sqrt(Clamp01(audio.Volume.Value));
            float current = _volumeSlider.Value.Value;
            Shown.Set(_volumeSlider.Value, MathF.Abs(wanted - current) > 0.01f ? wanted : current);
            Show(_volumeValue, VolumeText(wanted));
        }
    }

    private static string TitleFor(VideoProvider video)
    {
        string title = video.Title.Value;
        if (!string.IsNullOrEmpty(title))
            return title;

        var url = video.URL.Value;
        if (url == null)
            return MediaLocale.NoVideo.Resolve();
        if (url.IsAbsoluteUri && !url.IsFile && !string.IsNullOrEmpty(url.Host))
            return url.Host;

        string name = System.IO.Path.GetFileName(url.IsAbsoluteUri && url.IsFile ? url.LocalPath : url.OriginalString);
        return string.IsNullOrEmpty(name) ? url.OriginalString : name;
    }

    // the picture quad only draws once there is a picture. before that, or after a failure, its material has no
    // texture and drew plain white. the frames glass shows instead, with the reason on it when the video failed - xlinka
    private void ShowScreenState(VideoProvider video, string error)
    {
        var asset = video.Asset;
        bool failed = !string.IsNullOrEmpty(error);
        bool hasPicture = asset != null && asset.IsReady && asset.VideoWidth > 0 && asset.VideoHeight > 0;
        if (_displayRenderer != null && !_displayRenderer.IsDestroyed)
            Shown.Set(_displayRenderer.Enabled, hasPicture && !failed);

        // a peer that wired before the authority added it to an older save picks it up here
        if (_noticeSlot == null || _noticeSlot.IsDestroyed)
        {
            _noticeSlot = _displaySlot?.FindChild("Notice", recursive: false);
            _noticeText = _noticeSlot?.GetComponent<TextRenderer>();
        }
        if (_noticeSlot == null || _noticeText == null || _noticeText.IsDestroyed)
            return;
        ShowActive(_noticeSlot, failed);
        if (!failed)
            return;
        Shown.Set(_noticeText.Text, WrapLines(MediaLocale.CantPlay(error).Resolve(), NoticeLineLength, NoticeMaxLines));
        Shown.Set(_noticeText.Size, DisplaySize(video).x * NoticeTextScale);
    }

    private static string WrapLines(string text, int width, int maxLines)
    {
        var lines = new System.Collections.Generic.List<string>();
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string rest = word;
            while (rest.Length > 0)
            {
                if (line.Length > 0 && line.Length + 1 + rest.Length > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }
                // a link is one long word, cut it at the width
                int take = System.Math.Min(rest.Length, width - (line.Length > 0 ? line.Length + 1 : 0));
                if (take <= 0)
                    take = System.Math.Min(rest.Length, width);
                if (line.Length > 0)
                    line.Append(' ');
                line.Append(rest, 0, take);
                rest = rest.Substring(take);
            }
        }
        if (line.Length > 0)
            lines.Add(line.ToString());
        if (lines.Count > maxLines)
        {
            lines.RemoveRange(maxLines, lines.Count - maxLines);
            lines[maxLines - 1] = lines[maxLines - 1].TrimEnd() + "...";
        }
        return string.Join("\n", lines);
    }

    // RECONNECT

    // lookups only never create, this runs on a peer that received the item and building here gives the world two of
    // every fucking part
    private void Wire()
    {
        if (_wired || Slot == null || Slot.IsDestroyed)
            return;

        _displaySlot = Slot.FindChild("Display", recursive: false);
        _frameSlot = Slot.FindChild("Frame", recursive: false);
        _controlsSlot = Slot.FindChild("Controls", recursive: false);
        _controlsFrameSlot = Slot.FindChild("ControlsFrame", recursive: false);
        // panel arrives a slot at a time so latching on the canvas alone caches nulls and freezes that peers labels
        // for good, wait for the rows
        var content = _controlsSlot?.FindChild("Content", recursive: false);
        if (_displaySlot == null || _controlsSlot == null || content == null || content.ChildCount == 0)
            return;

        _wired = true;
        _built = true;
        _shown?.Prune();

        _displayMesh = _displaySlot.GetComponent<QuadMesh>();
        _displayCollider = _displaySlot.GetComponent<BoxCollider>();
        _displayMaterial = _displaySlot.GetComponent<UnlitMaterial>();
        _displayRenderer = _displaySlot.GetComponent<MeshRenderer>();
        _audioOnlySlot = _displaySlot.FindChild("AudioOnly", recursive: false);
        _noticeSlot = _displaySlot.FindChild("Notice", recursive: false);
        _noticeText = _noticeSlot?.GetComponent<TextRenderer>();
        _liveBadgeSlot = Slot.FindChild("LiveBadge", recursive: false);
        _titleFont = Slot.FindChild("Font", recursive: false)?.FindChild("FontBold", recursive: false)?.GetComponent<FontProvider>();
        _frameMesh = _frameSlot?.GetComponent<RoundedQuadMesh>();
        _font = Slot.FindChild("Font", recursive: false)?.GetComponent<FontProvider>();

        _titleLabel = FindText("TitleLabel");
        _engineLabel = FindText("EngineLabel");
        _liveBadge = FindText("LiveBadge");
        _statusLabel = FindText("StatusLabel");
        _timeLabel = FindText("TimeLabel");
        _volumeValue = FindText("VolumeValue");

        _timeline = _controlsSlot.FindChild("Timeline", recursive: true)?.GetComponent<Slider>();
        _volumeSlider = _controlsSlot.FindChild("Volume", recursive: true)?.GetComponent<Slider>();
        _sourceInput = _controlsSlot.FindChild("Source", recursive: true)?.GetComponent<TextInput>();
        _playButton = FindButton("PlayPause");
        _loopButton = FindButton("Loop");
        _optionsButton = FindButton("Options");
        _statsButton = FindButton("Stats");
        _chatButton = FindButton("ChatToggle");
        _playLabel = ChildText(_playButton);
        _toggleStateKnown = false;

        // local event bound per peer, only the typing peer has an edit to finish
        if (!_subscribed && _sourceInput != null && !_sourceInput.IsDestroyed)
        {
            _sourceInput.EditingFinished += OnSourceEditingFinished;
            _subscribed = true;
        }
    }

    private Text? FindText(string name)
        => _controlsSlot?.FindChild(name, recursive: true)?.GetComponent<Text>();

    private Button? FindButton(string name)
        => _controlsSlot?.FindChild(name, recursive: true)?.GetComponent<Button>();

    // HELPERS

    // slot name is load-bearing, a receiving peer finds labels by these names and the builder default is "Text" for
    // all of them
    private Text Label(UIBuilder ui, string name, string content, float size, in color tint, TextHorizontalAlignment alignment)
    {
        var text = ui.Text(content, size, tint);
        text.Slot.Name.Value = name;
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        return text;
    }

    private static Text? ChildText(Button? button)
        => button == null || button.IsDestroyed
            ? null
            : button.Slot?.FindChild("Text", recursive: false)?.GetComponent<Text>();

    private static void RowHeight(UIBuilder ui, float height)
        => ui.MinHeight(height).PreferredHeight(height).FlexibleHeight(0f);

    private static void Metrics(Slot slot, float minWidth, float preferredWidth, float flexibleWidth,
        float minHeight, float preferredHeight, float flexibleHeight)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinWidth.Value = minWidth;
        element.PreferredWidth.Value = preferredWidth;
        element.FlexibleWidth.Value = flexibleWidth;
        element.MinHeight.Value = minHeight;
        element.PreferredHeight.Value = preferredHeight;
        element.FlexibleHeight.Value = flexibleHeight;
    }

    private static void FillRect(Slot slot)
    {
        var rect = slot.GetComponent<RectTransform>() ?? slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
    }

    // per-machine display state, derived locally from the shared state
    private LocalDriveSet Shown => _shown ??= new LocalDriveSet(this);

    private void ShowActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed)
            Shown.Set(slot.ActiveSelf, active);
    }

    private void Show(Text? text, string content)
    {
        if (text != null && !text.IsDestroyed)
            Shown.Set(text.Content, content);
    }

    private void ShowColor(Text? text, in color tint)
    {
        if (text != null && !text.IsDestroyed)
            Shown.Set(text.Color, tint);
    }

    private bool Highlight(Button? button, bool on)
    {
        if (button == null || button.IsDestroyed)
            return true;
        color normal = on ? DashTheme.Accent : DashTheme.Surface;
        color hover = on ? DashTheme.AccentHover : DashTheme.SurfaceHover;
        color pressed = on ? DashTheme.AccentPressed : DashTheme.SurfacePressed;
        bool held = true;
        foreach (var driver in button.StateTints)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            held &= Shown.Set(driver.RestColor, normal);
            held &= Shown.Set(driver.HoverColor, hover);
            held &= Shown.Set(driver.PushedColor, pressed);
            held &= Shown.Set(driver.DisabledColor, DashTheme.Field);
            driver.Apply();
        }
        return held;
    }

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0.0)
            return "0:00";
        int total = (int)seconds;
        int minutes = total / 60;
        int secs = total % 60;
        if (minutes < 60)
            return $"{minutes}:{secs:00}";
        int hours = minutes / 60;
        return $"{hours}:{minutes % 60:00}:{secs:00}";
    }

    private static colorHDR ToHDR(in color value) => new colorHDR(value.r, value.g, value.b, value.a);

    private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
}
