// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Math;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class AvatarVoiceOutput : Component
{
    public readonly SyncRef<Lumora.Core.Components.Audio.AudioOutput> AudioOutput;

    [OldName("IsViewVoice")]
    public readonly Sync<bool> MuteWhispers;

    public readonly VoiceModeAudio Whisper = new();
    public readonly VoiceModeAudio Normal = new();
    public readonly VoiceModeAudio Shout = new();
    public readonly VoiceModeAudio Broadcast = new();

    public readonly FieldDrive<bool> EnabledDrive;
    public readonly FieldDrive<float> VolumeDrive;
    public readonly FieldDrive<float> DopplerDrive;
    [OldName("IgnoreAudioEffectsDrive")]
    public readonly FieldDrive<bool> BypassEffectsDrive;
    public readonly FieldDrive<bool> SpatializeDrive;
    public readonly FieldDrive<float> SpatialBlendDrive;
    public readonly FieldDrive<float> MinDistanceDrive;
    public readonly FieldDrive<float> MaxDistanceDrive;
    public readonly FieldDrive<AudioRolloffCurve> RolloffDrive;
    [OldName("DistanceSpaceDrive")]
    public readonly FieldDrive<AudioRangeSpace> RangeSpaceDrive;
    [OldName("MinScaleDrive")]
    public readonly FieldDrive<float> MinRangeScaleDrive;
    [OldName("MaxScaleDrive")]
    public readonly FieldDrive<float> MaxRangeScaleDrive;

    // voice limiter keeps the highest and must never drop the local emitter, it feeds local monitoring and exclusions
    private const int LocalVoicePriority = int.MaxValue;

    private static readonly List<AudioListener> _listenerScratch = new();

    private bool _seeded;
    private bool _boundDrives;

    public AvatarVoiceOutput()
    {
        AudioOutput = new SyncRef<Lumora.Core.Components.Audio.AudioOutput>(this);
        MuteWhispers = new Sync<bool>(this, false);

        EnabledDrive = new FieldDrive<bool>(this) { LocalValueOnly = true };
        VolumeDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        DopplerDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        BypassEffectsDrive = new FieldDrive<bool>(this) { LocalValueOnly = true };
        SpatializeDrive = new FieldDrive<bool>(this) { LocalValueOnly = true };
        SpatialBlendDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        MinDistanceDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        MaxDistanceDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        RolloffDrive = new FieldDrive<AudioRolloffCurve>(this) { LocalValueOnly = true };
        RangeSpaceDrive = new FieldDrive<AudioRangeSpace>(this) { LocalValueOnly = true };
        MinRangeScaleDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
        MaxRangeScaleDrive = new FieldDrive<float>(this) { LocalValueOnly = true };
    }

    // seed presets only on the machine that MADE the component, peers get the values with it
    // OnAwake runs on every decode so each joiner would stomp all over the owners voice settings -xlinka
    public override void OnInit()
    {
        base.OnInit();
        if (IsMintedHere)
            SeedPresets();
    }

    // a save from before a mode existed leaves it at the plain field defaults, that mode gets its preset
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!Whisper.ValueCameFromData)
            Whisper.ApplyPreset(VoiceMode.Whisper);
        if (!Normal.ValueCameFromData)
            Normal.ApplyPreset(VoiceMode.Normal);
        if (!Shout.ValueCameFromData)
            Shout.ApplyPreset(VoiceMode.Shout);
        if (!Broadcast.ValueCameFromData)
            Broadcast.ApplyPreset(VoiceMode.Broadcast);
    }

    private void SeedPresets()
    {
        if (_seeded)
            return;
        _seeded = true;
        Whisper.ApplyPreset(VoiceMode.Whisper);
        Normal.ApplyPreset(VoiceMode.Normal);
        Shout.ApplyPreset(VoiceMode.Shout);
        Broadcast.ApplyPreset(VoiceMode.Broadcast);
    }

    public VoiceModeAudio GetOwnConfig(VoiceMode mode) => mode switch
    {
        VoiceMode.Whisper => Whisper,
        VoiceMode.Shout => Shout,
        VoiceMode.Broadcast => Broadcast,
        _ => Normal,
    };

    // refs replicate, each peer grants its own links
    public void BindTo(Lumora.Core.Components.Audio.AudioOutput output)
    {
        if (output == null || output.IsDestroyed)
            return;

        AudioOutput.Target = output;
        BindDrives(output);
    }

    private void BindDrives(Lumora.Core.Components.Audio.AudioOutput output)
    {
        EnabledDrive.DriveTarget(output.Enabled);
        VolumeDrive.DriveTarget(output.Volume);
        DopplerDrive.DriveTarget(output.DopplerLevel);
        BypassEffectsDrive.DriveTarget(output.BypassEffects);
        SpatializeDrive.DriveTarget(output.Spatialize);
        SpatialBlendDrive.DriveTarget(output.SpatialBlend);
        MinDistanceDrive.DriveTarget(output.MinDistance);
        MaxDistanceDrive.DriveTarget(output.MaxDistance);
        RolloffDrive.DriveTarget(output.RolloffMode);
        RangeSpaceDrive.DriveTarget(output.RangeSpace);
        MinRangeScaleDrive.DriveTarget(output.MinRangeScale);
        MaxRangeScaleDrive.DriveTarget(output.MaxRangeScale);
        _boundDrives = true;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        var output = AudioOutput.Target;
        if (output == null || output.IsDestroyed)
            return;

        // a peer that RECEIVED this gets the target ref but not the drive targets, a drives target is its own member
        // and pairing is deterministic
        // rebind once, dont trust the arrival order of twelve bloody refs
        if (!_boundDrives)
            BindDrives(output);

        var user = Slot?.ActiveUserRoot?.ActiveUser;
        if (user == null)
        {
            Silence();
            return;
        }

        var localUser = World?.LocalUser;
        bool isLocal = localUser != null && ReferenceEquals(user, localUser);

        if (isLocal)
            ApplyLocalOutputRules(output, localUser!);

        var mode = user.ActiveVoiceMode;
        if (MuteWhispers.Value && mode == VoiceMode.Whisper)
            mode = VoiceMode.Mute;

        // free camera far off the body, the voice comes from there for everyone
        var presence = user.Root?.VoicePresence;
        output.HeardFrom = presence is { AtCamera: true } ? presence.CameraPoint : null;

        if (mode == VoiceMode.Mute)
        {
            Silence();
            return;
        }

        float distance = user.DistanceToLocalUserHead;

        // judged between where the two voices are, same as the host cut. past it drop the emitter so it leaves the mixer
        float whisperStretch = 1f;
        if (mode == VoiceMode.Whisper && !isLocal && !WhisperHeardHere(output, user, localUser, out whisperStretch))
        {
            Silence();
            return;
        }

        var config = user.Root?.GetRegisteredComponent<AvatarVoiceSettings>()?.TryGetConfig(mode)
                     ?? GetOwnConfig(mode);

        float attenuation = isLocal ? 1f : WhisperAttenuationFor(localUser, distance);
        float compensation = isLocal ? ScaleCompensation(output, user) : 1f;

        float minDistance = config.MinDistance.Value;
        float maxDistance = config.MaxDistance.Value;
        if (mode == VoiceMode.Whisper && !isLocal)
        {
            minDistance = WhisperReach.FadeFrom * whisperStretch;
            maxDistance = WhisperReach.Radius * whisperStretch;
        }

        EnabledDrive.SetValue(true);
        VolumeDrive.SetValue(Sanitize(config.Volume.Value) * attenuation);
        RangeSpaceDrive.SetValue(mode == VoiceMode.Whisper && !isLocal ? AudioRangeSpace.Global : config.RangeSpace.Value);
        MinDistanceDrive.SetValue(Scaled(minDistance, compensation));
        MaxDistanceDrive.SetValue(Scaled(maxDistance, compensation));
        RolloffDrive.SetValue(config.RolloffMode.Value);
        MinRangeScaleDrive.SetValue(Unscaled(config.MinRangeScale.Value, compensation));
        MaxRangeScaleDrive.SetValue(Unscaled(config.MaxRangeScale.Value, compensation));
        SpatializeDrive.SetValue(config.Spatialize.Value);
        SpatialBlendDrive.SetValue(Clamp01(config.SpatialBlend.Value));
        DopplerDrive.SetValue(Sanitize(config.DopplerLevel.Value));
        BypassEffectsDrive.SetValue(config.BypassEffects.Value);
    }

    // the mixer measures from the ear, a whisper from where each voice is. third person puts the ear metres off that so
    // the fade gets stretched till the mixer lands on what the whisper distance says -xlinka
    private bool WhisperHeardHere(Lumora.Core.Components.Audio.AudioOutput output, User speaker, User? localUser, out float stretch)
    {
        stretch = 1f;
        var speakerRoot = speaker.Root;
        var listenerRoot = localUser?.Root;
        var audio = World?.Audio;
        if (speakerRoot == null || speakerRoot.IsDestroyed || listenerRoot == null || listenerRoot.IsDestroyed
            || audio == null || !audio.HasPrimaryEar)
            return false;

        float judged = WhisperReach.Distance(speakerRoot.VoicePresence.Point(speakerRoot),
            listenerRoot.VoicePresence.Point(listenerRoot));
        if (!(judged <= WhisperReach.Radius))
            return false;

        var from = output.HeardFrom ?? output.Slot.GlobalPosition;
        float heard = (from - audio.LastPrimaryEarPosition).Length;
        float ratio = heard / System.MathF.Max(judged, 0.001f);
        stretch = float.IsFinite(ratio) ? System.Math.Clamp(ratio, 0.001f, 10000f) : 1f;
        return true;
    }

    private void Silence()
    {
        EnabledDrive.SetValue(false);
        VolumeDrive.SetValue(0f);
    }

    // computed only on this machine, which is why the drives are local-value-only
    private float WhisperAttenuationFor(User? localUser, float distance)
    {
        if (localUser == null || localUser.ActiveVoiceMode != VoiceMode.Whisper)
            return 1f;

        var system = Engine.Current?.AudioSystem;
        float attenuation = system?.WhisperAttenuationVolume ?? 1f;

        float min = Whisper.MinDistance.Value;
        float max = Whisper.MaxDistance.Value;

        if (float.IsNaN(distance) || distance >= max)
            return attenuation;
        if (distance <= min || max <= min)
            return 1f;

        float t = (distance - min) / (max - min);
        return 1f + (attenuation - 1f) * t;
    }

    // voice limiter must never drop the emitter carrying self-exclusion
    // local writes cos the emitter is host-allocated and posting would be a foreign write of a this-machine-only value
    private void ApplyLocalOutputRules(Lumora.Core.Components.Audio.AudioOutput output, User localUser)
    {
        if (output.Priority.Value != LocalVoicePriority)
            output.Priority.SetValueSilently(LocalVoicePriority, change: true);

        var manager = World?.Audio;
        if (manager == null)
            return;

        _listenerScratch.Clear();
        manager.CollectLocalUserListeners(_listenerScratch);
        for (int i = 0; i < _listenerScratch.Count; i++)
            output.SetLocallyExcluded(_listenerScratch[i], true);
        _listenerScratch.Clear();
    }

    // head may be scaled relative to user root, config distances are room distances, so divide that scale out
    // scale clamps invert for the same reason
    private static float ScaleCompensation(Lumora.Core.Components.Audio.AudioOutput output, User user)
    {
        var outputSlot = output.Slot;
        var rootSlot = user.Root?.Slot;
        if (outputSlot == null || rootSlot == null || ReferenceEquals(outputSlot, rootSlot))
            return 1f;

        var scale = outputSlot.LocalScaleToSpace(float3.One, rootSlot);
        float average = (scale.x + scale.y + scale.z) / 3f;
        if (float.IsNaN(average) || float.IsInfinity(average) || average <= 0.0001f)
            return 1f;
        return 1f / average;
    }

    private static float Scaled(float value, float compensation)
    {
        if (float.IsPositiveInfinity(value))
            return float.PositiveInfinity;
        return Sanitize(value) * compensation;
    }

    private static float Unscaled(float value, float compensation)
    {
        if (float.IsPositiveInfinity(value))
            return float.PositiveInfinity;
        if (compensation <= 0.0001f)
            return Sanitize(value);
        return Sanitize(value) / compensation;
    }

    private static float Sanitize(float value) => float.IsNaN(value) || value < 0f ? 0f : value;

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : (value < 0f ? 0f : (value > 1f ? 1f : value));
}
