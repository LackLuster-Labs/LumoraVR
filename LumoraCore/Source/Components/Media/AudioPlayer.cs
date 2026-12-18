// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Persistence;
using Lumora.Script;
using ClipPlayer = Lumora.Core.Components.Audio.AudioClipPlayer;
using LumoraLogger = Lumora.Core.Logging.Logger;
using WorldAudioOutput = Lumora.Core.Components.Audio.AudioOutput;

namespace Lumora.Core.Components.Media;

[ComponentCategory("Audio")]
public sealed class AudioPlayer : Component, IPlayable, IWornPressTaker
{
    public readonly SyncRef<StaticAudioClip> Clip;

    public readonly SyncRef<ClipPlayer> Player;

    // the emitter, aliased cos the field has the same name as its own type
    public readonly SyncRef<WorldAudioOutput> AudioOutput;

    // metres across, everything else is canvas pixels scaled to match
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PanelWidth;

    public readonly Sync<Lumora.Core.Audio.AudioMixGroup> TypeGroup;

    // false until the clip is seen once. replicated so a late joiner won't re-classify a corrected group
    public readonly Sync<bool> TypeClassified;

    // metres the card sits behind its controls
    private const float PlateDepth = 0.005f;

    private const float SeekStep = 5f;
    private const string DefaultTitle = "Audio Player";
    private const int ShortestHash = 32;

    private Slot? _plateSlot;
    private Slot? _waveformSlot;
    private Meshes.AudioWaveformMesh? _waveformMesh;
    private RoundedQuadMesh? _plateMesh;
    private BoxCollider? _plateCollider;
    private AudioFace? _face;

    private bool _built;
    private bool _wired;
    private float _poll;
    private float _lastPanelWidth = -1f;
    private double _nextUpgrade;
    private bool _nameSettled;
    private double _nextNameTry;
    private LocalDriveSet? _shown;

    public AudioPlayer()
    {
        Clip = new SyncRef<StaticAudioClip>(this);
        Player = new SyncRef<ClipPlayer>(this);
        AudioOutput = new SyncRef<WorldAudioOutput>(this);
        PanelWidth = new Sync<float>(this, 0.6f);
        TypeGroup = new Sync<Lumora.Core.Audio.AudioMixGroup>(this, Lumora.Core.Audio.AudioMixGroup.Effects);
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
        if (_face is { IsDestroyed: false } face)
            face.Slot.Destroy();
        _face = null;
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
        audio.MixGroup.Value = TypeGroup.Value;
        audio.Spatialize.Value = true;
        audio.SpatialBlend.Value = 1f;
        audio.MinDistance.Value = 1f;
        audio.MaxDistance.Value = DistanceFor(TypeGroup.Value);
        audio.RolloffMode.Value = Lumora.Audio.AudioRolloffCurve.LogarithmicFadeOff;
        audio.DopplerLevel.Value = 0f;

        BuildPlate();
        BuildWaveform(audio);
        Wire();
        UpdateSurfaces();
    }

    private void BuildPlate()
    {
        _plateSlot = Slot.FindChildOrAdd("Plate");
        _plateSlot.LocalPosition.Value = new float3(0f, 0f, -PlateDepth);
        DressPlate(_plateSlot);
        _plateCollider = _plateSlot.GetOrAttachComponent<BoxCollider>();
    }

    private void DressPlate(Slot plate)
    {
        _plateMesh = MediaLook.Edge(plate);
        plate.GetComponent<UnlitMaterial>()!.BaseColor.Value = DashTheme.MeshTint(MediaLook.Card);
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
        material.BaseColor.Value = ToHDR(DashTheme.Accent);
        material.Culling.Value = Culling.None;
        material.BlendMode.Value = BlendMode.Alpha;

        var renderer = _waveformSlot.GetOrAttachComponent<MeshRenderer>();
        renderer.Mesh.Target = _waveformMesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    // ACTIONS
    // graphs and peoples own buttons call these by name, see Button.PressAction

    [SyncMethod]
    public void OnPlayPausePressed(Button button, UIInteractionContext context) => TogglePlayback();

    [SyncMethod]
    public void OnStopPressed(Button button, UIInteractionContext context) => Stop();

    [SyncMethod]
    public void OnLoopPressed(Button button, UIInteractionContext context) => Loop = !Loop;

    [SyncMethod]
    public void OnSpatialPressed(Button button, UIInteractionContext context) => FlipSpatial();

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

    internal bool MayDrive
        => WornPress.GoesElsewhere(this, World?.LocalUser) || MediaRights.May(this, Transport?.Playback);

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
            LumoraLogger.Warn($"AudioPlayer: a press from '{presser.UserName.Value}' was refused: {ex.Message}");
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
            case MediaPress.AllAround: FlipSpatial(); break;
        }
    }

    internal void SeekTo(float share) => MediaRights.Do(this, () => NormalizedPosition = share);

    private void FlipSpatial()
    {
        var audio = AudioOutput.Target;
        if (audio == null || audio.IsDestroyed)
            return;
        bool on = !audio.Spatialize.Value;
        audio.Spatialize.Value = on;
        audio.SpatialBlend.Value = on ? 1f : 0f;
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

    private static float DistanceFor(Lumora.Core.Audio.AudioMixGroup group)
        => group == Lumora.Core.Audio.AudioMixGroup.Media ? MultimediaDistance : SoundEffectDistance;

    private void ClassifyClip()
    {
        if (TypeClassified.Value || World?.IsAuthority != true)
            return;

        var clip = Clip.Target?.Asset;
        if (clip == null || clip.Duration <= 0.0)
            return;

        bool wav = (Clip.Target?.URL.Value?.AbsolutePath ?? "").EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase);
        var group = !wav && clip.Duration >= MultimediaSeconds
            ? Lumora.Core.Audio.AudioMixGroup.Media
            : Lumora.Core.Audio.AudioMixGroup.Effects;

        TypeClassified.Value = true;
        if (TypeGroup.Value != group)
            TypeGroup.Value = group;
        ApplyTypeGroup();
    }

    public void SetKind(Lumora.Core.Audio.AudioMixGroup group)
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
        audio.MixGroup.Value = group;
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

        _poll -= World?.Time?.Delta ?? 0f;
        if (_poll > 0f)
            return;
        _poll = 0.1f;
        if (_wired)
            PutAwayOldControls();
        AdoptImportedName(Provider);
        // the error text uses the waveforms place
        if (_waveformSlot is { IsDestroyed: false } trace)
            Shown.Set(trace.ActiveSelf, string.IsNullOrEmpty(Transport?.LoadError));
        if (_face is { IsDestroyed: false } face)
            face.Refresh();
    }

    // older saves have synced controls in a Controls slot. every machine hides them at once, the authority removes them
    private void PutAwayOldControls()
    {
        var old = Slot.FindChild("Controls", recursive: false);
        if (old is not { IsDestroyed: false })
            return;
        Shown.Set(old.ActiveSelf, false);
        double now = World.Time.TotalTime;
        if (World is not { IsAuthority: true } || now < _nextUpgrade)
            return;
        _nextUpgrade = now + 30.0;
        try
        {
            MediaUpgrade.TakeAway(old, Slot);
            if (_plateSlot is { IsDestroyed: false } plate && plate.GetComponent<MeshRenderer>() is { Material.Target: CustomShaderMaterial glass }
                && ReferenceEquals(glass.Slot, plate))
            {
                DressPlate(plate);
                glass.Destroy();
            }
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }
        LumoraLogger.Debug("AudioPlayer: brought a saved player up to date");
        _shown?.Prune();
        _lastPanelWidth = -1f;
    }

    // every machine sizes its own panel from PanelWidth through local drives, a replicated size has every machine
    // posting the same value and a silent write is refused for a viewer who cant edit the panel -xlinka
    private void UpdateSurfaces()
    {
        float width = PanelWidth.Value;
        if (width < 0.05f)
            width = 0.05f;
        if (width == _lastPanelWidth || !_wired)
            return;

        float scale = width / AudioFace.Width;
        float height = AudioFace.Height * scale;
        var shown = Shown;
        bool held = true;

        if (_face is { IsDestroyed: false } face)
            face.Slot.LocalScale.Value = new float3(scale, scale, scale);

        if (_plateMesh != null && !_plateMesh.IsDestroyed)
        {
            held &= shown.Set(_plateMesh.Size, new float2(width, height));
            held &= shown.Set(_plateMesh.CornerRadius, AudioFace.Corner * scale);
        }

        // has to sit wholly behind the face. centred on the plate its front is 5 mm ahead of the controls, the beam
        // hits it first and every button goes dead -xlinka
        if (_plateCollider != null && !_plateCollider.IsDestroyed)
        {
            held &= shown.Set(_plateCollider.Size, new float3(width, height, 0.02f));
            held &= shown.Set(_plateCollider.Offset, new float3(0f, 0f, -0.01f));
        }

        if (_waveformMesh != null && !_waveformMesh.IsDestroyed)
        {
            held &= shown.Set(_waveformMesh.Width, AudioFace.Trace.width * scale);
            held &= shown.Set(_waveformMesh.Height, AudioFace.Trace.height * scale);
            held &= shown.Set(_waveformMesh.Thickness, System.Math.Max(height * 0.009f, 0.0012f));
            var middle = AudioFace.Trace.Center * scale;
            held &= shown.Set(_waveformSlot!.LocalPosition, new float3(middle.x, middle.y, -PlateDepth * 0.4f));
        }

        // if another drive holds a field, retry next frame
        _lastPanelWidth = held ? width : -1f;
    }

    internal string ShownTitle() => TitleFor(Provider);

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

        // arrives a slot at a time, so wait till the plate has its mesh
        _plateSlot = Slot.FindChild("Plate", recursive: false);
        _plateMesh = _plateSlot?.GetComponent<RoundedQuadMesh>();
        if (_plateMesh == null)
            return;

        _wired = true;
        _built = true;
        _plateCollider = _plateSlot!.GetComponent<BoxCollider>();
        _waveformSlot = Slot.FindChild("Waveform", recursive: false);
        _waveformMesh = _waveformSlot?.GetComponent<Meshes.AudioWaveformMesh>();
        if (_face is not { IsDestroyed: false })
            _face = AudioFace.Make(this);
        _lastPanelWidth = -1f;
    }

    internal AudioFace? Face => _face is { IsDestroyed: false } face ? face : null;

    // per-machine display state, derived locally from the shared state
    private LocalDriveSet Shown => _shown ??= new LocalDriveSet(this);

    private static colorHDR ToHDR(in color value) => new colorHDR(value.r, value.g, value.b, value.a);

    private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
}
