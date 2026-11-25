// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Persistence;
using Lumora.Script;
using ClipPlayer = Lumora.Core.Components.Audio.AudioClipPlayer;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Audio")]
public sealed class AudioPlayer : Component, IPlayable
{
    public readonly SyncRef<StaticAudioClip> Clip;

    public readonly SyncRef<ClipPlayer> Player;

    // the emitter, aliased cos the field has the same name as its own type
    public readonly SyncRef<WorldAudioOutput> AudioOutput;

    // metres across, everything else is canvas pixels scaled to match
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PanelWidth;

    public readonly Sync<Lumora.Core.Audio.AudioTypeGroup> TypeGroup;

    // false until the clip is seen once. replicated so a late joiner won't re-classify a corrected group
    public readonly Sync<bool> TypeClassified;

    // pixels, scaled so the panel width matches PanelWidth like the import dialogs. layout numbers stay readable and
    // one field resizes it
    private const float CanvasWidth = 900f;
    private const float CanvasHeight = 160f;

    // backing plate overhang past the panel and depth behind it
    private const float PlateMargin = 0.012f;
    private const float PlateDepth = 0.005f;

    private const float SeekStep = 5f;
    private const string DefaultTitle = "Audio Player";
    private const int ShortestHash = 32;

    private Slot? _plateSlot;
    private Slot? _waveformSlot;
    private Meshes.AudioWaveformMesh? _waveformMesh;
    private Slot? _controlsSlot;

    private RoundedQuadMesh? _plateMesh;
    private BoxCollider? _plateCollider;
    private FontProvider? _font;

    private Text? _titleLabel;
    private Text? _statusLabel;
    private Text? _errorLabel;
    private Text? _timeLabel;
    private Text? _playLabel;
    private Button? _playButton;
    private Button? _loopButton;
    private Button? _spatialButton;
    private Slider? _timeline;
    private Slider? _volumeSlider;

    private bool _built;
    private bool _wired;
    private float _labelPoll;
    private float _lastPanelWidth = -1f;
    private bool _toggleStateKnown;
    private bool _nameSettled;
    private double _nextNameTry;
    private bool _lastLoop;
    private bool _lastSpatialize;
    private LocalDriveSet? _shown;

    public AudioPlayer()
    {
        Clip = new SyncRef<StaticAudioClip>(this);
        Player = new SyncRef<ClipPlayer>(this);
        AudioOutput = new SyncRef<WorldAudioOutput>(this);
        PanelWidth = new Sync<float>(this, 0.6f);
        TypeGroup = new Sync<Lumora.Core.Audio.AudioTypeGroup>(this, Lumora.Core.Audio.AudioTypeGroup.SoundEffect);
        TypeClassified = new Sync<bool>(this, false);
    }

    public StaticAudioClip? Provider => Clip.Target;

    public ClipPlayer? Transport => Player.Target;

    // SOURCE

    public void SetSource(Uri url)
    {
        var provider = EnsureProvider();
        if (provider == null || url == null)
            return;
        provider.URL.Value = url;
    }

    // panel title for the clip. a stored clip's address is only its hash, so the name gets passed in
    // first line only, an import label can carry the length under the name
    public void SetTitle(string title)
    {
        string line = FirstLine(title);
        if (!string.IsNullOrWhiteSpace(line) && !LooksLikeHash(line))
            Slot.GetOrAttachComponent<ObjectRoot>().ObjectName.Value = line;
    }

    public void SetSource(string source)
    {
        var url = VideoPlayer.ParseSource(source);
        if (url != null)
            SetSource(url);
    }

    // IPlayable
    // forwarded not mirrored, a copy of the playhead is a second playhead and the players is the one the mixer and peers read

    public float Position
    {
        get => Transport?.Position ?? 0f;
        set { var player = Transport; if (player != null) player.Position = value; }
    }

    public float Speed
    {
        get => Transport?.Speed.Value ?? 1f;
        set { var player = Transport; if (player != null) player.Speed.Value = value; }
    }

    public double ClipLength => Transport?.ClipLength ?? -1.0;

    public bool IsStreaming => false;

    public bool IsPlaying => Transport?.IsPlaying ?? false;

    public bool IsFinished => Transport?.IsFinished ?? false;

    public float NormalizedPosition
    {
        get => Transport?.NormalizedPosition ?? -1f;
        set { var player = Transport; if (player != null) player.NormalizedPosition = value; }
    }

    public bool Loop
    {
        get => Transport?.Loop.Value ?? false;
        set { var player = Transport; if (player != null) player.Loop.Value = value; }
    }

    [SyncMethod]
    public void Play() => Transport?.Play();

    [SyncMethod]
    public void Stop() => Transport?.Stop();

    [SyncMethod]
    public void Pause() => Transport?.Pause();

    [SyncMethod]
    public void Resume() => Transport?.Resume();

    [SyncMethod]
    public void TogglePlayback() => Transport?.TogglePlayback();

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

    public override void OnDestroy()
    {
        _shown?.Dispose();
        _shown = null;
        base.OnDestroy();
    }

    // BUILD

    private StaticAudioClip? EnsureProvider()
    {
        var provider = Clip.Target;
        if (provider != null && !provider.IsDestroyed)
            return provider;
        if (Slot == null || Slot.IsDestroyed)
            return null;
        provider = Slot.GetComponent<StaticAudioClip>() ?? Slot.AttachComponent<StaticAudioClip>();
        Clip.Target = provider;
        return provider;
    }

    private void Build()
    {
        if (_built || Slot == null || Slot.IsDestroyed)
            return;
        _built = true;

        var root = Slot.GetOrAttachComponent<ObjectRoot>();
        if (string.IsNullOrEmpty(root.ObjectName.Value))
            root.ObjectName.Value = DefaultTitle;

        var grab = Slot.GetOrAttachComponent<Grabbable>();
        grab.AllowGrab.Value = true;
        grab.Scalable.Value = true;

        var provider = EnsureProvider();
        if (provider == null)
            return;

        var player = Player.Target;
        if (player == null || player.IsDestroyed)
        {
            player = Slot.GetComponent<ClipPlayer>() ?? Slot.AttachComponent<ClipPlayer>();
            Player.Target = player;
        }
        player.Clip.Target = provider;

        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
        {
            audio = Slot.GetComponent<WorldAudioOutput>() ?? Slot.AttachComponent<WorldAudioOutput>();
            AudioOutput.Target = audio;
        }
        audio.Source.Target = player;
        audio.AudioTypeGroup.Value = TypeGroup.Value;
        audio.Spatialize.Value = true;
        audio.SpatialBlend.Value = 1f;
        audio.MinDistance.Value = 1f;
        audio.MaxDistance.Value = DistanceFor(TypeGroup.Value);
        audio.RolloffMode.Value = Lumora.Audio.AudioRolloffCurve.LogarithmicFadeOff;
        audio.DopplerLevel.Value = 0f;

        BuildFont();
        BuildPlate();
        BuildControls(player, audio);
        BuildWaveform(audio);

        _wired = true;
        UpdateSurfaces();
    }

    private void BuildFont()
    {
        var fontSlot = Slot.FindChildOrAdd("Font");
        _font = fontSlot.GetOrAttachComponent<FontProvider>();
        // text with no font draws fuck all so set a face here, dont trust whatever the world registered
        var url = ImportDialog.ResolveFontUrl(World) ?? DashTheme.FontRegular;
        _font.URL.Value = url;
        if (_font.FallbackURLs.Count == 0)
            _font.FallbackURLs.Add(DashTheme.FontRegular);
    }

    private void BuildPlate()
    {
        _plateSlot = Slot.FindChildOrAdd("Plate");
        _plateSlot.LocalPosition.Value = new float3(0f, 0f, -PlateDepth);
        _plateMesh = _plateSlot.GetOrAttachComponent<RoundedQuadMesh>();
        _plateMesh.CornerRadius.Value = 0.02f;
        _plateMesh.CornerSegments.Value = 4;
        _plateMesh.DualSided.Value = false;

        var material = DashGlass.Attach(_plateSlot);

        var renderer = _plateSlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _plateMesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;

        _plateCollider = _plateSlot.GetOrAttachComponent<BoxCollider>();
    }

    // THE PART THAT MOVES. -xlinka
    private void BuildWaveform(WorldAudioOutput audio)
    {
        _waveformSlot = Slot.FindChildOrAdd("Waveform");
        // between plate and controls so the trace sits on the panel, not floating in front of it
        _waveformSlot.LocalPosition.Value = new float3(0f, 0f, -PlateDepth * 0.4f);

        _waveformMesh = _waveformSlot.GetOrAttachComponent<Meshes.AudioWaveformMesh>();
        _waveformMesh.Source.Target = audio;
        _waveformMesh.Style.Value = Meshes.WaveformStyle.Waveform;
        _waveformMesh.Resolution.Value = 128;
        _waveformMesh.Smoothing.Value = 0.35f;

        var material = _waveformSlot.GetOrAttachComponent<UnlitMaterial>();
        material.TintColor.Value = ToHDR(DashTheme.Accent);
        material.Culling.Value = Culling.None;
        material.BlendMode.Value = BlendMode.Alpha;

        var renderer = _waveformSlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _waveformMesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private void BuildControls(ClipPlayer player, WorldAudioOutput audio)
    {
        _controlsSlot = Slot.FindChildOrAdd("Controls");
        var rect = _controlsSlot.GetOrAttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(CanvasWidth * -0.5f, CanvasHeight * -0.5f);
        rect.OffsetMax.Value = new float2(CanvasWidth * 0.5f, CanvasHeight * 0.5f);
        _controlsSlot.GetOrAttachComponent<Canvas>();

        // same rounded glass backdrop with outline as every other panel, not a flat image
        var background = _controlsSlot.GetComponent<RoundedPanel>() ?? _controlsSlot.AttachComponent<RoundedPanel>();
        background.Color.Value = DashTheme.GlassBackdrop;
        background.CornerRadius.Value = DashTheme.RadiusPanel;
        background.OutlineColor.Value = DashTheme.OutlineStrong;
        background.OutlineThickness.Value = DashTheme.OutlineWidth;

        var content = _controlsSlot.FindChildOrAdd("Content");
        FillRect(content);
        // own chunk, the canvas root carries the backdrop and content batched into its chunk draws underneath -xlinka
        content.GetOrAttachComponent<GraphicChunkRoot>();
        if (content.ChildCount > 0)
            return;

        var ui = new UIBuilder(content);
        ui.Font(_font);
        ui.FontSize(16f);
        ui.TextColor(DashTheme.Text);
        ui.ForegroundColor(DashTheme.Accent);
        ui.BackgroundColor(DashTheme.Surface);

        var column = ui.VerticalLayout(6f, 10f);
        column.ForceExpandWidth.Value = true;
        column.ForceExpandHeight.Value = false;
        column.MainAlignment.Value = MainAxisAlignment.Center;
        FillRect(ui.Current);

        BuildTitleRow(ui);
        BuildErrorRow(ui);
        BuildTimelineRow(ui, player);
        BuildTransportRow(ui, audio);

        ui.NestOut();
    }

    private void BuildTitleRow(UIBuilder ui)
    {
        ui.PushStyle();
        RowHeight(ui, 28f);
        ui.HorizontalLayout(8f);

        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        _titleLabel = Label(ui, "TitleLabel", LocaleManager.ResolveEnglish(MediaLocale.NoClip), 20f, DashTheme.Text, TextHorizontalAlignment.Left);
        ui.PopStyle();

        ui.PushStyle().MinWidth(160f).PreferredWidth(160f).FlexibleWidth(0f);
        _statusLabel = Label(ui, "StatusLabel", string.Empty, 14f, DashTheme.TextDim, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.NestOut();
        ui.PopStyle();
        Contain(_titleLabel);
        Contain(_statusLabel);
    }

    // keep load errors below the title to avoid overflowing its corner cell - xlinka
    private void BuildErrorRow(UIBuilder ui)
    {
        ui.PushStyle();
        RowHeight(ui, 20f);
        _errorLabel = Label(ui, "ErrorLabel", string.Empty, 14f, DashTheme.Negative, TextHorizontalAlignment.Left);
        ui.PopStyle();
        Contain(_errorLabel);
        _errorLabel.Slot.ActiveSelf.Value = false;
    }

    // clips long text at its own box so it never draws over the neighbour
    // part of the panel, so the authority upgrades old saves and peers and saves get it from there
    private static void Contain(Text? text)
    {
        if (text == null || text.IsDestroyed)
            return;
        if (!text.Ellipsis.Value && text.Ellipsis.IsWriteAllowedQuietly())
            text.Ellipsis.Value = true;
        if (!text.ClipToRect.Value && text.ClipToRect.IsWriteAllowedQuietly())
            text.ClipToRect.Value = true;
    }

    private void BuildTimelineRow(UIBuilder ui, ClipPlayer player)
    {
        ui.PushStyle();
        RowHeight(ui, 26f);
        ui.HorizontalLayout(10f);

        _timeline = ui.Slider(0f, 0f, 1f, null, DashTheme.Field);
        _timeline.Slot.Name.Value = "Timeline";
        Metrics(_timeline.Slot, 0f, 0f, 1f, 22f, 22f, 0f);

        var driver = _timeline.Slot.GetOrAttachComponent<PlaybackPositionDriver>();
        driver.Source.Target = player;
        driver.UseNormalizedPosition.Value = true;
        driver.WriteBack.Value = true;
        driver.Target.DriveTarget(_timeline.Value);

        ui.PushStyle().MinWidth(170f).PreferredWidth(170f).FlexibleWidth(0f);
        _timeLabel = Label(ui, "TimeLabel", "0:00 / 0:00", 15f, DashTheme.TextDim, TextHorizontalAlignment.Right);
        ui.PopStyle();

        ui.NestOut();
        ui.PopStyle();
    }

    private void BuildTransportRow(UIBuilder ui, WorldAudioOutput audio)
    {
        ui.PushStyle();
        RowHeight(ui, 38f);
        ui.HorizontalLayout(6f);

        ui.PushStyle().MinWidth(100f).PreferredWidth(100f).FlexibleWidth(0f);
        // the play label is each machine's own through Show, the English here is only what a save keeps
        _playButton = ui.Button(LocaleManager.ResolveEnglish(MediaLocale.Play), OnPlayPausePressed, DashTheme.Surface);
        _playButton.Slot.Name.Value = "PlayPause";
        _playLabel = ChildText(_playButton);

        ui.PushStyle().MinWidth(80f).PreferredWidth(80f);
        ui.Button(MediaLocale.Stop, OnStopPressed, DashTheme.Surface);

        _loopButton = ui.Button(MediaLocale.Loop, OnLoopPressed, DashTheme.Surface);
        _loopButton.Slot.Name.Value = "Loop";

        _spatialButton = ui.Button("3D", OnSpatialPressed, DashTheme.Surface);
        _spatialButton.Slot.Name.Value = "Spatialize";
        ui.PopStyle();
        ui.PopStyle();

        ui.PushStyle().MinWidth(0f).PreferredWidth(0f).FlexibleWidth(1f);
        float initial = MathF.Sqrt(Clamp01(audio.Volume.Value));
        _volumeSlider = ui.Slider(initial, 0f, 1f, OnVolumeChanged, DashTheme.Field);
        _volumeSlider.Slot.Name.Value = "Volume";
        Metrics(_volumeSlider.Slot, 80f, 80f, 1f, 22f, 22f, 0f);
        ui.PopStyle();

        ui.PushStyle().MinWidth(70f).PreferredWidth(70f).FlexibleWidth(0f);
        ui.Button("-5s", OnSeekBackPressed, DashTheme.Surface);
        ui.Button("+5s", OnSeekForwardPressed, DashTheme.Surface);
        ui.PopStyle();

        ui.NestOut();
        ui.PopStyle();
    }

    // ACTIONS
    // method groups not closures, Button stores target + method name and a closure only lives in this process so a
    // duplicated player comes up dead

    [SyncMethod]
    public void OnPlayPausePressed(Button button, UIInteractionContext context) => TogglePlayback();

    [SyncMethod]
    public void OnStopPressed(Button button, UIInteractionContext context) => Stop();

    [SyncMethod]
    public void OnLoopPressed(Button button, UIInteractionContext context) => Loop = !Loop;

    [SyncMethod]
    public void OnSpatialPressed(Button button, UIInteractionContext context)
    {
        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
            return;
        bool on = !audio.Spatialize.Value;
        audio.Spatialize.Value = on;
        audio.SpatialBlend.Value = on ? 1f : 0f;
    }

    [SyncMethod]
    public void OnSeekBackPressed(Button button, UIInteractionContext context) => SeekBy(-SeekStep);

    [SyncMethod]
    public void OnSeekForwardPressed(Button button, UIInteractionContext context) => SeekBy(SeekStep);

    [SyncMethod]
    public void OnVolumeChanged(Slider slider, float value)
    {
        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
            return;
        float t = Clamp01(value);
        audio.Volume.Value = t * t;
    }

    private void SeekBy(float seconds)
    {
        var player = Transport;
        if (player == null || player.IsDestroyed)
            return;
        float target = player.Position + seconds;
        if (target < 0f)
            target = 0f;
        double length = player.ClipLength;
        if (length > 0.0 && target > (float)length)
            target = (float)length;
        player.Position = target;
    }

    private const float SoundEffectDistance = 25f;
    private const float MultimediaDistance = 120f;
    private const double MultimediaSeconds = 10.0;

    private static float DistanceFor(Lumora.Core.Audio.AudioTypeGroup group)
        => group == Lumora.Core.Audio.AudioTypeGroup.Multimedia ? MultimediaDistance : SoundEffectDistance;

    private void ClassifyClip()
    {
        if (TypeClassified.Value || World?.IsAuthority != true)
            return;

        var clip = Clip.Target?.Asset;
        if (clip == null || clip.Duration <= 0.0)
            return;

        bool wav = (Clip.Target?.URL.Value?.AbsolutePath ?? "").EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase);
        var group = !wav && clip.Duration >= MultimediaSeconds
            ? Lumora.Core.Audio.AudioTypeGroup.Multimedia
            : Lumora.Core.Audio.AudioTypeGroup.SoundEffect;

        TypeClassified.Value = true;
        if (TypeGroup.Value != group)
            TypeGroup.Value = group;
        ApplyTypeGroup();
    }

    public void SetKind(Lumora.Core.Audio.AudioTypeGroup group)
    {
        TypeClassified.Value = true;
        TypeGroup.Value = group;
        ApplyTypeGroup();
    }

    private void ApplyTypeGroup()
    {
        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
            return;
        var group = TypeGroup.Value;
        audio.AudioTypeGroup.Value = group;
        audio.MaxDistance.Value = DistanceFor(group);
    }

    // PER-FRAME

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        if (!_wired)
            Wire();

        ClassifyClip();
        UpdateSurfaces();

        _labelPoll -= World?.Time?.Delta ?? 0f;
        if (_labelPoll > 0f)
            return;
        _labelPoll = 0.1f;
        UpdateLabels();
    }

    // every machine sizes its own panel from PanelWidth through local drives, a replicated size has every machine
    // posting the same value and a silent write is refused for a viewer who cant edit the panel -xlinka
    private void UpdateSurfaces()
    {
        float width = PanelWidth.Value;
        if (width < 0.05f)
            width = 0.05f;
        if (width == _lastPanelWidth)
            return;

        float scale = width / CanvasWidth;
        float height = CanvasHeight * scale;
        var shown = Shown;
        bool held = true;

        if (_controlsSlot != null && !_controlsSlot.IsDestroyed)
            held &= shown.Set(_controlsSlot.LocalScale, new float3(scale, scale, scale));

        if (_plateMesh != null && !_plateMesh.IsDestroyed)
            held &= shown.Set(_plateMesh.Size, new float2(width + PlateMargin * 2f, height + PlateMargin * 2f));

        // has to sit wholly behind the face. centred on the plate its front is 5 mm ahead of the controls, the beam
        // hits it first and every button goes dead -xlinka
        if (_plateCollider != null && !_plateCollider.IsDestroyed)
        {
            held &= shown.Set(_plateCollider.Size, new float3(width + PlateMargin * 2f, height + PlateMargin * 2f, 0.02f));
            held &= shown.Set(_plateCollider.Offset, new float3(0f, 0f, -0.01f));
        }

        // trace spans the panel, as tall as the middle band the controls leave empty
        if (_waveformMesh != null && !_waveformMesh.IsDestroyed)
        {
            held &= shown.Set(_waveformMesh.Width, width * 0.94f);
            held &= shown.Set(_waveformMesh.Height, height * 0.42f);
            held &= shown.Set(_waveformMesh.Thickness, System.Math.Max(height * 0.012f, 0.0015f));
        }

        // if another drive holds a field, retry next frame
        _lastPanelWidth = held ? width : -1f;
    }

    private void UpdateLabels()
    {
        var player = Transport;
        var provider = Provider;

        AdoptImportedName(provider);
        Show(_titleLabel, TitleFor(provider));

        string? error = player?.LoadError;
        bool failed = !string.IsNullOrEmpty(error);
        if (_errorLabel != null && !_errorLabel.IsDestroyed)
        {
            Shown.Set(_errorLabel.Slot.ActiveSelf, failed);
            if (failed)
                Show(_errorLabel, MediaLocale.CantPlay(error!).Resolve());
        }
        if (failed && _errorLabel != null)
        {
            Show(_statusLabel, MediaLocale.CantPlayBadge.Resolve());
            ShowColor(_statusLabel, DashTheme.Negative);
        }
        else if (failed)
        {
            Show(_statusLabel, error!);
            ShowColor(_statusLabel, DashTheme.Negative);
        }
        else if (provider != null && provider.IsLoadPending)
        {
            Show(_statusLabel, MediaLocale.Loading.Resolve());
            ShowColor(_statusLabel, DashTheme.TextDim);
        }
        else
        {
            Show(_statusLabel, string.Empty);
        }

        double length = player?.ClipLength ?? -1.0;
        Show(_timeLabel, $"{FormatTime(player?.Position ?? 0f)} / {FormatTime(length > 0.0 ? length : 0.0)}");
        Show(_playLabel, (IsPlaying ? MediaLocale.Pause : MediaLocale.Play).Resolve());

        var audio = AudioOutput.Target;
        bool loop = Loop;
        bool spatial = audio != null && !audio.IsDestroyed && audio.Spatialize.Value;
        if (!_toggleStateKnown || loop != _lastLoop || spatial != _lastSpatialize)
        {
            _lastLoop = loop;
            _lastSpatialize = spatial;
            _toggleStateKnown = Highlight(_loopButton, loop) & Highlight(_spatialButton, spatial);
        }

        // held from the first poll, so a drag sends the volume alone, never the slider's own value
        if (_volumeSlider != null && !_volumeSlider.IsDestroyed && audio != null && !audio.IsDestroyed)
        {
            float wanted = MathF.Sqrt(Clamp01(audio.Volume.Value));
            float current = _volumeSlider.Value.Value;
            Shown.Set(_volumeSlider.Value, MathF.Abs(wanted - current) > 0.01f ? wanted : current);
        }
    }

    private string TitleFor(StaticAudioClip? provider)
    {
        var url = provider?.URL.Value;
        if (url == null)
            return MediaLocale.NoClip.Resolve();

        string given = FirstLine(Slot?.GetComponent<ObjectRoot>()?.ObjectName.Value);
        if (!string.IsNullOrWhiteSpace(given) && given != DefaultTitle && !LooksLikeHash(given))
            return given;

        // unnamed panel, on the importers machine LocalDB still has the original file name
        if (url.IsAbsoluteUri && url.Scheme == "local"
            && Engine.Current?.LocalDB?.GetImportedName(url.OriginalString) is { Length: > 0 } imported
            && !LooksLikeHash(imported))
            return System.IO.Path.GetFileNameWithoutExtension(imported);

        string name = System.IO.Path.GetFileName(url.IsAbsoluteUri && url.IsFile ? url.LocalPath : url.OriginalString);
        // old saves have no clip name, only the hash, use the default title
        if (LooksLikeHash(name))
            return MediaLocale.AudioTitle.Resolve();
        if (!string.IsNullOrEmpty(name))
            return name;
        return url.IsAbsoluteUri && !string.IsNullOrEmpty(url.Host) ? url.Host : url.OriginalString;
    }

    // unnamed panel on the importer's machine takes the source file name, written into the object so every peer and
    // save gets it
    // only if the local user may edit the object. refused, it retries now and then and the label shows the name
    // locally meanwhile
    private void AdoptImportedName(StaticAudioClip? provider)
    {
        if (_nameSettled || World == null)
            return;
        var root = Slot?.GetComponent<ObjectRoot>();
        var url = provider?.URL.Value;
        if (root == null || url == null)
            return;
        string given = FirstLine(root.ObjectName.Value);
        if (!string.IsNullOrWhiteSpace(given) && given != DefaultTitle && !LooksLikeHash(given))
        {
            _nameSettled = true;
            return;
        }
        if (!url.IsAbsoluteUri || url.Scheme != "local"
            || Engine.Current?.LocalDB?.GetImportedName(url.OriginalString) is not { Length: > 0 } imported || LooksLikeHash(imported))
            return;
        double now = World.Time.TotalTime;
        if (now < _nextNameTry)
            return;
        _nextNameTry = now + 5.0;
        if (!root.ObjectName.IsWriteAllowedQuietly())
            return;
        root.ObjectName.Value = System.IO.Path.GetFileNameWithoutExtension(imported);
        _nameSettled = true;
    }

    // content hash, extension optional
    private static bool LooksLikeHash(string name)
    {
        int dot = name.IndexOf('.');
        var stem = dot >= 0 ? name.AsSpan(0, dot) : name.AsSpan();
        if (stem.Length < ShortestHash)
            return false;
        foreach (char c in stem)
        {
            if (!System.Uri.IsHexDigit(c))
                return false;
        }
        return true;
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        int end = text.IndexOfAny(new[] { '\r', '\n' });
        return (end >= 0 ? text.Substring(0, end) : text).Trim();
    }

    // RECONNECT

    // lookups only never create, this runs on a peer that got the item, building here gives the world two of every bloody part
    private void Wire()
    {
        if (_wired || Slot == null || Slot.IsDestroyed)
            return;

        _plateSlot = Slot.FindChild("Plate", recursive: false);
        _controlsSlot = Slot.FindChild("Controls", recursive: false);
        // the panel arrives a slot at a time, latching on the canvas alone caches nulls and freezes that peer's
        // labels for good. wait for the rows
        var content = _controlsSlot?.FindChild("Content", recursive: false);
        if (_controlsSlot == null || content == null || content.ChildCount == 0)
            return;

        _wired = true;
        _built = true;

        _plateMesh = _plateSlot?.GetComponent<RoundedQuadMesh>();
        _plateCollider = _plateSlot?.GetComponent<BoxCollider>();
        _waveformSlot = Slot.FindChild("Waveform", recursive: false);
        _waveformMesh = _waveformSlot?.GetComponent<Meshes.AudioWaveformMesh>();
        _font = Slot.FindChild("Font", recursive: false)?.GetComponent<FontProvider>();

        _titleLabel = FindText("TitleLabel");
        _statusLabel = FindText("StatusLabel");
        _errorLabel = FindText("ErrorLabel");
        _timeLabel = FindText("TimeLabel");
        // upgrade old saves, text not clipped at its edge yet and no separate error row
        if (World?.IsAuthority == true)
        {
            Contain(_titleLabel);
            Contain(_statusLabel);
            Contain(_errorLabel);
        }

        _timeline = _controlsSlot.FindChild("Timeline", recursive: true)?.GetComponent<Slider>();
        _volumeSlider = _controlsSlot.FindChild("Volume", recursive: true)?.GetComponent<Slider>();
        _playButton = FindButton("PlayPause");
        _loopButton = FindButton("Loop");
        _spatialButton = FindButton("Spatialize");
        _playLabel = ChildText(_playButton);
    }

    private Text? FindText(string name)
        => _controlsSlot?.FindChild(name, recursive: true)?.GetComponent<Text>();

    private Button? FindButton(string name)
        => _controlsSlot?.FindChild(name, recursive: true)?.GetComponent<Button>();

    // HELPERS

    // slot name is load-bearing, a receiving peer finds labels by these names and the builder default is "Text" for all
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
        foreach (var driver in button.ColorDrivers)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            held &= Shown.Set(driver.NormalColor, normal);
            held &= Shown.Set(driver.HighlightColor, hover);
            held &= Shown.Set(driver.PressedColor, pressed);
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
