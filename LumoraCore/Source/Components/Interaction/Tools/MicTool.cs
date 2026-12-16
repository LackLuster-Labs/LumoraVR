// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Audio;
using Lumora.Core.Components.Media;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

// RecordingUser syncs so every peer shows the recording indicator
[ComponentCategory("Interaction/Tools")]
public sealed class MicTool : EquippableTool
{
    private const float HeadAt = 0.088f;
    private const float HeadRadius = 0.026f;
    private const float RingAt = 0.063f;

    private static readonly colorHDR Graphite = new(0.07f, 0.07f, 0.085f, 1f);
    private static readonly colorHDR Grille = new(0.70f, 0.72f, 0.76f, 1f);
    private static readonly colorHDR RingIdle = new(0.16f, 0.17f, 0.21f, 1f);
    private static readonly colorHDR TallyIdle = new(0.10f, 0.035f, 0.045f, 1f);
    // on-air red, brighter than 1 so it glows. the dash's own red leans pink, which reads as a warning, not a tally -xlinka
    private static readonly colorHDR OnAir = new(1f, 0.09f, 0.07f, 1f);

    public readonly Sync<RecordingFormat> Format = new();
    public readonly Sync<MicPress> Press = new();
    public readonly Sync<MicSignal> Signal = new();
    public readonly SyncRef<User> RecordingUser = new();
    // keeps the model it came with, nothing gets built over it. set on tools that brought their own look in
    public readonly Sync<bool> OwnLook = new();

    private VoiceRecorder? _recorder;
    private RecordingFormat _format;
    // a headset hand holds it, thats a choice to record so it does even while muted -xlinka
    private bool _realHand;
    private bool _heldBack;
    private UnlitMaterial? _ring;
    private UnlitMaterial? _tally;

    private static double MaxSeconds => Engine.UseConstrainedResources ? 300.0 : 600.0;

    public override bool UsesLaser => false;

    public override bool UsesSecondary => false;

    protected override colorHDR VisualTint => RingIdle;

    protected override float3 DefaultLocalTip => float3.Backward * HeadAt;

    // a user is recording with it, on any machine -xlinka
    public bool IsLive => RecordingUser.Target is { IsDestroyed: false };

    public override void OnInit()
    {
        base.OnInit();
        EquipName.Value = "Microphone Tool";
        Format.Value = RecordingFormat.Opus;
        Press.Value = MicPress.Hold;
        Signal.Value = MicSignal.Voice;
    }

    // VISUAL
    // a handle that runs through the fist, a glowing ring where it meets the head, a grille ball on top and a
    // tally light on the handle. parts stand along +Y, the visual is turned so +Y runs down the tip -xlinka

    protected override bool KeepsOwnLook => OwnLook.Value;

    protected override void EnsureVisual()
    {
        if (Slot == null || KeepsOwnLook)
            return;
        var visual = Slot.FindChild("Visual", recursive: false);
        if (!IsMintedHere)
        {
            _ring = visual?.FindChild("Ring", recursive: false)?.GetComponent<UnlitMaterial>();
            _tally = visual?.FindChild("Tally", recursive: false)?.GetComponent<UnlitMaterial>();
            return;
        }

        visual ??= Slot.AddSlot("Visual");
        visual.LocalPosition.Value = float3.Zero;
        // AxisAngleRad takes radians, the -90 degrees about X that turns +Y into the tip direction -xlinka
        visual.LocalRotation.Value = floatQ.AxisAngleRad(float3.Right, -MathF.PI * 0.5f);
        visual.LocalScale.Value = float3.One;

        var body = Part(visual, "Body", new float3(0f, 0.012f, 0f));
        var handle = body.GetComponent<ConeMesh>() ?? body.AttachComponent<ConeMesh>();
        handle.BottomRadius.Value = 0.0105f;
        handle.TopRadius.Value = 0.0135f;
        handle.Height.Value = 0.1f;
        handle.Segments.Value = 24;
        var metal = Metal(body, Graphite, 0.55f, 0.6f);
        Render(body, handle, metal);

        var ringSlot = Part(visual, "Ring", new float3(0f, RingAt, 0f));
        var ring = ringSlot.GetComponent<TorusMesh>() ?? ringSlot.AttachComponent<TorusMesh>();
        ring.MajorRadius.Value = 0.0142f;
        ring.MinorRadius.Value = 0.0024f;
        ring.MajorSegments.Value = 28;
        ring.MinorSegments.Value = 8;
        _ring = Glow(ringSlot, RingIdle);
        Render(ringSlot, ring, _ring);

        var headSlot = Part(visual, "Head", new float3(0f, HeadAt, 0f));
        var head = headSlot.GetComponent<SphereMesh>() ?? headSlot.AttachComponent<SphereMesh>();
        head.Radius.Value = HeadRadius;
        head.Segments.Value = 24;
        head.Rings.Value = 14;
        Render(headSlot, head, Metal(headSlot, Grille, 0.85f, 0.32f));

        var bandSlot = Part(visual, "Band", new float3(0f, HeadAt, 0f));
        var band = bandSlot.GetComponent<CylinderMesh>() ?? bandSlot.AttachComponent<CylinderMesh>();
        band.Radius.Value = HeadRadius * 1.015f;
        band.Height.Value = 0.0055f;
        band.Segments.Value = 28;
        Render(bandSlot, band, metal);

        var tallySlot = Part(visual, "Tally", new float3(0f, 0.04f, 0.0128f));
        var tally = tallySlot.GetComponent<SphereMesh>() ?? tallySlot.AttachComponent<SphereMesh>();
        tally.Radius.Value = 0.0032f;
        tally.Segments.Value = 10;
        tally.Rings.Value = 6;
        _tally = Glow(tallySlot, TallyIdle);
        Render(tallySlot, tally, _tally);

        ApplyLight(IsLive);
    }

    private static Slot Part(Slot visual, string name, float3 at)
    {
        var slot = visual.FindChild(name, recursive: false) ?? visual.AddSlot(name);
        slot.LocalPosition.Value = at;
        return slot;
    }

    private static LitMaterial Metal(Slot slot, colorHDR albedo, float metallic, float smoothness)
    {
        var material = slot.GetComponent<LitMaterial>() ?? slot.AttachComponent<LitMaterial>();
        material.BaseColor.Value = albedo;
        material.Metallic.Value = metallic;
        material.Smoothness.Value = smoothness;
        return material;
    }

    private static UnlitMaterial Glow(Slot slot, colorHDR tint)
    {
        var material = slot.GetComponent<UnlitMaterial>() ?? slot.AttachComponent<UnlitMaterial>();
        material.BaseColor.Value = tint;
        material.UseVertexColor.Value = false;
        return material;
    }

    private static void Render(Slot slot, ProceduralMesh mesh, IAssetProvider<MaterialAsset> material)
    {
        var renderer = slot.GetComponent<MeshRenderer>() ?? slot.AttachComponent<MeshRenderer>();
        renderer.Mesh.Target = mesh;
        renderer.Material.Target = material;
        renderer.ShadowCastMode.Value = ShadowCastMode.Off;
    }

    private static colorHDR Live(float boost) => new(OnAir.r * boost, OnAir.g * boost, OnAir.b * boost, 1f);

    // only a machine that may write it, the maker or the recorder. compared against the tint itself not a local flag
    // the last recorder may have been another machine, gone since -xlinka
    private void ApplyLight(bool live)
    {
        if (KeepsOwnLook)
            return;
        var visual = Slot?.FindChild("Visual", recursive: false);
        if (_ring == null || _ring.IsDestroyed)
            _ring = visual?.FindChild("Ring", recursive: false)?.GetComponent<UnlitMaterial>();
        if (_tally == null || _tally.IsDestroyed)
            _tally = visual?.FindChild("Tally", recursive: false)?.GetComponent<UnlitMaterial>();
        var ring = live ? Live(1.8f) : RingIdle;
        var tally = live ? Live(2.6f) : TallyIdle;
        bool ringOff = _ring is { IsDestroyed: false } r && !r.BaseColor.Value.Equals(ring);
        bool tallyOff = _tally is { IsDestroyed: false } t && !t.BaseColor.Value.Equals(tally);
        if (!ringOff && !tallyOff)
            return;
        Guarded(() =>
        {
            if (ringOff)
                _ring!.BaseColor.Value = ring;
            if (tallyOff)
                _tally!.BaseColor.Value = tally;
        });
    }

    // RECORDING

    public override bool OnPrimaryPress()
    {
        if (_recorder != null)
            Finish(keep: true);
        else
            Begin();
        return true;
    }

    public override bool OnPrimaryRelease()
    {
        if (_recorder != null && Press.Value == MicPress.Hold)
            Finish(keep: true);
        return true;
    }

    public override void OnUnequipped()
    {
        base.OnUnequipped();
        Finish(keep: true);
    }

    public override void OnDestroy()
    {
        Finish(keep: false);
        base.OnDestroy();
    }

    // taken over by another user, what was recorded here so far still lands -xlinka
    public override void OnChanges()
    {
        base.OnChanges();
        if (_recorder != null && !ReferenceEquals(RecordingUser.Target, World?.LocalUser))
            Finish(keep: true);
        if (IsMintedHere || _recorder != null)
            ApplyLight(IsLive);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var recorder = _recorder;
        if (recorder == null)
            return;
        bool hears = Hears();
        if (!hears)
            _heldBack = true;
        recorder.Paused = !hears;
        if (recorder.LimitReached)
        {
            var world = World;
            Finish(keep: true);
            ToolNotice.Say(world, MicLocale.LimitTitle.Resolve(), MicLocale.LimitText((int)(MaxSeconds / 60.0)).Resolve(), DashTheme.Accent);
        }
    }

    // a background world records nothing. from the desktop it follows the mute, a hand there is the mouse and a click
    // is easy to make without meaning to record anyone -xlinka
    private bool Hears()
    {
        var world = World;
        var user = world?.LocalUser;
        if (world == null || user == null || world.Focus == World.WorldFocus.Background)
            return false;
        if (_realHand)
            return true;
        return user.ActiveVoiceMode >= VoiceMode.Normal && !VoiceRecorder.MessageRecording;
    }

    private void Begin()
    {
        var world = World;
        var user = world?.LocalUser;
        if (world == null || user == null || IsDestroyed || world.Focus == World.WorldFocus.Background)
            return;
        if (!FavouriteSpawn.Allows(world))
        {
            ToolNotice.Say(world, MicLocale.NoSpawnTitle.Resolve(), MicLocale.NoSpawnText.Resolve());
            return;
        }
        var input = Engine.Current?.AudioSystem?.DefaultAudioInput;
        if (input == null)
        {
            ToolNotice.Say(world, MicLocale.NoMicTitle.Resolve(), MicLocale.NoMicText.Resolve());
            return;
        }
        if (!Guarded(() => RecordingUser.Target = user))
            return;

        _realHand = Engine.Current?.InputInterface?.IsVRActive == true;
        _format = Format.Value;
        bool raw = Signal.Value == MicSignal.Raw;
        var recorder = new VoiceRecorder(input, raw, keepStereo: raw, MaxSeconds);
        _recorder = recorder;
        recorder.Paused = !Hears();
        _heldBack = recorder.Paused;
        try
        {
            recorder.Start();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MicTool: the microphone would not open: {ex.Message}");
            _recorder = null;
            recorder.Dispose();
            Guarded(() => RecordingUser.Target = null!);
            return;
        }
        ApplyLight(true);
    }

    private void Finish(bool keep)
    {
        var recorder = _recorder;
        if (recorder == null)
            return;
        _recorder = null;
        recorder.Stop();
        var world = World;
        if (world != null && !IsDestroyed && ReferenceEquals(RecordingUser.Target, world.LocalUser))
            Guarded(() => RecordingUser.Target = null!);
        if (!IsDestroyed)
            ApplyLight(IsLive);

        if (!keep || world == null || world.IsDestroyed || IsDestroyed)
        {
            recorder.Dispose();
            return;
        }
        if (recorder.Frames == 0)
        {
            recorder.Dispose();
            if (_heldBack)
                ToolNotice.Say(world, MicLocale.MutedTitle.Resolve(), MicLocale.MutedText.Resolve());
            return;
        }
        Land(world, recorder, _format);
    }

    // player spawns in front of the user right away, unsaved until its clip is in the local store -xlinka
    private static void Land(World world, VoiceRecorder recorder, RecordingFormat format)
    {
        var root = world.RootSlot;
        if (root == null)
        {
            recorder.Dispose();
            return;
        }
        string who = world.LocalUser?.UserName.Value ?? string.Empty;
        string name = MicLocale.RecordingName(who, DateTime.Now.ToString("g")).Resolve();
        Slot slot;
        try
        {
            slot = world.AddSpawnSlot(root, "Voice Recording");
            slot.Persistent.Value = false;
            InspectorSpawnPose.PlaceInFront(slot, world, 1f);
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Warn($"MicTool: refused: {ex.Message}");
            recorder.Dispose();
            return;
        }
        slot.StartTask(() => Fill(world, slot, recorder, format, name));
    }

    private static async Task Fill(World world, Slot slot, VoiceRecorder recorder, RecordingFormat format, string name)
    {
        string? url = null;
        string? problem = null;
        await WorldContext.ToBackground();
        try
        {
            var clip = recorder.Finish();
            if (clip != null)
            {
                var (bytes, extension) = VoiceRecorder.Encode(clip, format, voice: false);
                var db = Engine.Current?.LocalDB;
                url = db == null ? null : await db.SaveAssetAsync(bytes, extension).ConfigureAwait(false);
                if (string.IsNullOrEmpty(url))
                    problem = ToolMenuLocale.StoreRefused.Resolve();
            }
        }
        catch (Exception ex)
        {
            problem = ex.Message;
        }
        finally
        {
            recorder.Dispose();
        }
        await WorldContext.ToWorld();
        if (slot.IsDestroyed || world.IsDestroyed)
            return;
        if (string.IsNullOrEmpty(url))
        {
            slot.Destroy();
            if (problem != null)
            {
                LumoraLogger.Warn($"MicTool: the recording was not saved: {problem}");
                ToolNotice.Say(world, MicLocale.FailedTitle.Resolve(), problem);
            }
            return;
        }

        var player = await FavouriteSpawn.FillAsync<AudioPlayer>(slot, FavouriteKind.AudioPlayer);
        // a favourite lands in a later update, the rest goes on in the world's update and not between frames - xlinka
        await WorldContext.ToWorld();
        if (slot.IsDestroyed)
            return;
        using (world.EnterSpawnAllocation())
        {
            player ??= slot.AttachComponent<AudioPlayer>();
            player.SetSource(new Uri(url));
            player.SetTitle(name);
            slot.Persistent.Value = true;
        }
    }

    // MENU

    public override void PopulateToolActions(ContextMenuPage page, ContextMenuContext context)
    {
        page.AddItem(Cycle("files", RingColour.MicFormat, () => RingWords.Is(MicLocale.Format, MicLocale.FormatName(Format.Value)), () => MicLocale.FormatDetail(Format.Value).Resolve(),
            () => Format.Value = Format.Value == RecordingFormat.Opus ? RecordingFormat.Wav : RecordingFormat.Opus));
        page.AddItem(Cycle("rec", RingColour.MicPress, () => RingWords.Is(MicLocale.Press, MicLocale.PressName(Press.Value)), () => MicLocale.PressDetail(Press.Value).Resolve(),
            () => Press.Value = Press.Value == MicPress.Hold ? MicPress.Toggle : MicPress.Hold));
        page.AddItem(Cycle("mic", RingColour.MicSound, () => RingWords.Is(MicLocale.Signal, MicLocale.SignalName(Signal.Value)), () => MicLocale.SignalDetail(Signal.Value).Resolve(),
            () => Signal.Value = Signal.Value == MicSignal.Voice ? MicSignal.Raw : MicSignal.Voice));
    }

    private ContextMenuItem Cycle(string icon, int colour, Func<string> label, Func<string> detail, Action next)
        => new ContextMenuItem
        {
            Label = label(),
            Detail = detail(),
            IconPath = icon,
            Colour = colour,
            FillColor = ItemFill,
            KeepsOpen = true,
            OnPressed = _ =>
            {
                if (!IsDestroyed)
                    Guarded(next);
            },
            Refresh = item =>
            {
                if (IsDestroyed)
                    return false;
                string now = label();
                string more = detail();
                if (item.Label == now && item.Detail == more)
                    return false;
                item.Label = now;
                item.Detail = more;
                return true;
            },
        };
}
