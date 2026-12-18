// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Math;
using Lumora.Script;
using GroupKind = Lumora.Core.Audio.AudioMixGroup;
using SpaceKind = Lumora.Core.Audio.AudioRangeSpace;

namespace Lumora.Core.Components.Audio;

[ComponentCategory("Audio")]
public class AudioOutput : Component
{
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Volume;

    // must resolve to an IWorldAudioFeed, anything else is ignored not refused, a ref that lost its target
    // should go quiet not throw
    // the inspector only drops audio sources in, see AudioSourceDrop
    public readonly SyncRef<Component> Source;

    // 0 = same stereo mix everywhere, 1 = fully positioned
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> SpatialBlend;
    public readonly Sync<bool> Spatialize;

    // inside this distance of an ear there's no positioning, it fades in over the transition range
    // without it a source on the ear pans hard left/right on a millimetre of head movement
    [Quantity(typeof(DistanceKind))]
    [OldName("SpatializationStartDistance")]
    public readonly Sync<float> SpatialFadeStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("SpatializationTransitionRange")]
    public readonly Sync<float> SpatialFadeRange;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> DopplerLevel;
    [Range(0.5f, 2f, "0.00")]
    public readonly Sync<float> Pitch;

    // on = same volume everywhere, no panning. off defers to SpatialBlend, a blend of 0 is global anyway
    public readonly Sync<bool> Global;

    public readonly Sync<AudioRolloffCurve> RolloffMode;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance;

    // higher wins at the voice limit
    public readonly Sync<int> Priority;

    [OldName("AudioTypeGroup")]
    public readonly Sync<GroupKind> MixGroup;

    [OldName("DistanceSpace")]
    public readonly Sync<SpaceKind> RangeSpace;
    [OldName("MinScale")]
    public readonly Sync<float> MinRangeScale;
    [OldName("MaxScale")]
    public readonly Sync<float> MaxRangeScale;

    [OldName("IgnoreAudioEffects")]
    public readonly Sync<bool> BypassEffects;

    // which of Source's channels this output plays, 0 the first, ChannelCount of them and 0 runs to the last so the
    // defaults carry everything
    // one channel plays as mono and two as a pair, six of these on one 5.1 clip with one channel each are six
    // speakers in the room
    public readonly Sync<int> FirstChannel;
    public readonly Sync<int> ChannelCount;

    // where the unpositioned share goes on the listener's speakers, Auto keeps each channel on its own
    // a missing speaker's share goes to the nearest ones the machine has
    public readonly Sync<AudioSpeakerTarget> Speakers;

    public readonly SyncRefList<AudioEffect> Effects;

    [OldName("ExcludedListeners")]
    public readonly SyncRefList<AudioListener> MutedListeners;

    internal AudioOutputVoice? Voice;
    internal float3 LastPosition;
    internal float3 Velocity;
    internal float StillFor;
    internal bool HasLastPosition;
    internal bool InManager;
    internal bool QueuedForUpdate;
    internal bool QueuedForAddRemove;
    internal bool ExclusionsDirty = true;

    // last chain pushed to the voice, local only
    internal readonly List<IAudioDspFilter> PushedEffects = new();

    // the chains of the channel pairs past the first, while this output carries more than two channels
    internal List<IAudioDspFilter>?[]? PushedPairs;

    private IAudioDataSource? _pushedSource;

    public AudioOutput()
    {
        Volume = new Sync<float>(this, 1f);
        Source = new SyncRef<Component>(this);
        SpatialBlend = new Sync<float>(this, 1f);
        Spatialize = new Sync<bool>(this, true);
        SpatialFadeStart = new Sync<float>(this, 0.01f);
        SpatialFadeRange = new Sync<float>(this, 0.01f);
        DopplerLevel = new Sync<float>(this, 1f);
        Pitch = new Sync<float>(this, 1f);
        Global = new Sync<bool>(this, false);
        RolloffMode = new Sync<AudioRolloffCurve>(this, AudioRolloffCurve.LogarithmicFadeOff);
        MinDistance = new Sync<float>(this, 1f);
        MaxDistance = new Sync<float>(this, 500f);
        Priority = new Sync<int>(this, 128);
        MixGroup = new Sync<GroupKind>(this, GroupKind.Effects);
        RangeSpace = new Sync<SpaceKind>(this, SpaceKind.Local);
        MinRangeScale = new Sync<float>(this, 0f);
        MaxRangeScale = new Sync<float>(this, float.PositiveInfinity);
        BypassEffects = new Sync<bool>(this, false);
        FirstChannel = new Sync<int>(this, 0);
        ChannelCount = new Sync<int>(this, 0);
        Speakers = new Sync<AudioSpeakerTarget>(this, AudioSpeakerTarget.Auto);
        Effects = new SyncRefList<AudioEffect>(this);
        MutedListeners = new SyncRefList<AudioListener>(this);
    }

    public IWorldAudioFeed? ResolvedSource => Source.Target as IWorldAudioFeed;

    public User? ActiveUser => Slot?.ActiveUser;

    // blocked users whole avatar goes silent locally. test here not on the voice output, carried noise counts too
    public bool ShouldBeEnabled
        => !IsDestroyed && Enabled.Value && Slot != null && Slot.IsActive && ResolvedSource != null
           && ActiveUser is not { IsAudioLocallyBlocked: true } and not { IsBlockedByMe: true };

    public bool IsRegistered => Voice != null;

    // filters the local mixer runs on this output, 0 while it has no voice here
    public int ActiveEffectCount => PushedEffects.Count;

    // copy of the last block this output produced, not consumed. visualisers read this cos reading the SOURCE
    // advances a streams cursor and steals audio from the mixer
    // returns samples written -xlinka
    public int CopyMonitor(System.Span<Lumora.Audio.StereoSample> destination)
        => Voice?.CopyMonitor(destination) ?? 0;

    // this machine's own level on top of Volume, for a listener's slider on a stream. never replicated -xlinka
    public float LocalGain { get; set; } = 1f;

    // what the authored fields say, Global on or no spatial share at all
    public bool AuthoredGlobal => Global.Value || Clamp01(SpatialBlend.Value) <= 0.0001f;

    // this machines own pick, true heard everywhere, false from the source, null follows the authored fields. never
    // replicated or saved, read every frame by the params push -xlinka
    public bool? LocalGlobal { get; set; }

    public bool HeardGlobally => LocalGlobal ?? AuthoredGlobal;

    // this machines own spot for the sound instead of the slot, a voice at someones free camera. never synced or saved,
    // the move there is a jump not a speed so doppler never hears it -xlinka
    public float3? HeardFrom
    {
        get => _heardFrom;
        set
        {
            if (_heardFrom.HasValue != value.HasValue)
                HasLastPosition = false;
            _heardFrom = value;
        }
    }

    private float3? _heardFrom;

    public float ActualVolume
    {
        get
        {
            float volume = Clamp01(Volume.Value) * Clamp(Sanitize(LocalGain), 0f, User.MaxLocalVolume);
            // per-user level folded in here not written to Volume, Volume is authored and replicated and a local
            // per-user slider is neither
            var user = ActiveUser;
            if (user != null)
                volume *= Clamp(Sanitize(user.LocalVolume), 0f, User.MaxLocalVolume);
            var system = Engine.Current?.AudioSystem;
            return system == null ? volume : volume * system.GetGroupVolume(MixGroup.Value);
        }
    }

    // authored distances, scaled by the slot when the output is in local space. infinite max stays infinite, not NaN
    public void GetActualDistances(out float minDistance, out float maxDistance, out float startDistance, out float transitionRange)
    {
        float scale = 1f;
        if (RangeSpace.Value == SpaceKind.Local && Slot != null)
        {
            var slotScale = Slot.GlobalScale;
            float average = (slotScale.x + slotScale.y + slotScale.z) / 3f;
            scale = Clamp(average, Sanitize(MinRangeScale.Value), MaxRangeScale.Value);
            if (!IsFinite(scale) || scale < 0f)
                scale = 1f;
        }

        minDistance = Sanitize(MinDistance.Value) * scale;
        maxDistance = float.IsPositiveInfinity(MaxDistance.Value)
            ? float.PositiveInfinity
            : Sanitize(MaxDistance.Value) * scale;
        startDistance = Sanitize(SpatialFadeStart.Value) * scale;
        transitionRange = Sanitize(SpatialFadeRange.Value) * scale;

        if (minDistance > maxDistance)
        {
            minDistance = maxDistance;
            maxDistance += minDistance * 0.0001f;
        }
    }

    internal AudioOutputParams BuildParams(float seconds)
    {
        var position = _heardFrom ?? (Slot != null ? Slot.GlobalPosition : float3.Zero);
        var rotation = Slot != null ? Slot.GlobalRotation : floatQ.Identity;
        var velocity = WorldAudioManager.TrackVelocity(ref Velocity, ref StillFor, LastPosition, position, seconds, HasLastPosition);
        LastPosition = position;
        HasLastPosition = true;

        GetActualDistances(out float minDistance, out float maxDistance, out float start, out float transition);

        float blend = Clamp01(SpatialBlend.Value);
        bool spatialize = Spatialize.Value;
        bool global = HeardGlobally;
        // a local pick of positioned on an authored global output needs a share to position, all of it if there was none
        if (LocalGlobal == false && AuthoredGlobal)
        {
            if (blend <= 0.0001f)
                blend = 1f;
            spatialize = true;
        }
        else if (LocalGlobal == true)
        {
            blend = 0f;
        }

        bool voice = MixGroup.Value == GroupKind.Voice && !global;
        float listenerScale = System.MathF.Abs(World?.LocalUser?.Root?.GlobalScale ?? 1f);
        if (!float.IsFinite(listenerScale) || listenerScale <= 0f)
            listenerScale = 1f;

        return new AudioOutputParams
        {
            Position = position,
            Rotation = rotation,
            Velocity = velocity,
            Volume = ActualVolume,
            Priority = Priority.Value,
            Spatialize = spatialize,
            SpatialBlend = blend,
            PanningStrength = voice ? EngineSettings.VoiceDirectionality : 1f,
            AttenuationExponent = voice ? EngineSettings.VoiceFalloff : 1f,
            HearingDistance = voice ? EngineSettings.VoiceHearingRange * listenerScale : 0f,
            SpatializationStartDistance = start,
            SpatializationTransitionRange = transition,
            Pitch = Sanitize(Pitch.Value),
            DopplerLevel = Sanitize(DopplerLevel.Value),
            Shape = global ? AudioShape.Global : AudioShape.Sphere(minDistance, maxDistance, RolloffMode.Value),
            IgnoreEffects = BypassEffects.Value,
            FirstChannel = FirstChannel.Value < 0 ? 0 : FirstChannel.Value,
            ChannelCount = ChannelCount.Value < 0 ? 0 : ChannelCount.Value,
            Speakers = Speakers.Value,
        };
    }

    // CHANNELS
    // read off this machine's mixer, so nothing here until the output has a voice

    // how many channels Source has, 0 with none
    public int SourceChannels => ResolvedSource is { } source ? System.Math.Clamp(source.ChannelCount, 1, WideSample.MaxChannels) : 0;

    public int CarriedChannels
    {
        get
        {
            var source = ResolvedSource;
            if (source == null)
                return 0;
            AudioChannelMap.Carried(source.ChannelCount, source.ChannelMask, FirstChannel.Value, ChannelCount.Value, out _, out int carried);
            return carried;
        }
    }

    // how many pairs this output's own effect chain runs over
    internal int EffectPairs
    {
        get
        {
            var source = ResolvedSource;
            return source == null ? 1 : AudioOutputVoice.EffectPairsFor(source.ChannelCount, source.ChannelMask, FirstChannel.Value, ChannelCount.Value);
        }
    }

    // RMS and peak of one carried channel in the mixers last block, 0 = first channel
    // calling it keeps the meter running so the first call after a quiet while reads 0
    public float ChannelLevel(int channel, out float peak)
    {
        peak = 0f;
        var voice = Voice;
        if (voice == null || channel < 0 || channel >= WideSample.MaxChannels)
            return 0f;
        voice.RequestChannelLevels();
        System.Span<float> peaks = stackalloc float[WideSample.MaxChannels];
        System.Span<float> rms = stackalloc float[WideSample.MaxChannels];
        int count = voice.CopyChannelLevels(peaks, rms);
        if (channel >= count)
            return 0f;
        peak = peaks[channel];
        return rms[channel];
    }

    // pushed only when the ref moved, a source swap resets the stream on the audio thread and a reset per frame is a
    // stutter per frame
    internal void PushSource()
    {
        var voice = Voice;
        if (voice == null)
            return;
        IAudioDataSource? source = ResolvedSource;
        if (ReferenceEquals(source, _pushedSource))
            return;
        _pushedSource = source;
        voice.SetSource(source);
    }

    internal void ClearPushedSource() => _pushedSource = null;

    // listeners this machine excludes, on top of the replicated list. local only cos that list is authored scene data
    // a peer writing to it would push its choice to all users and be a foreign write to a host-allocated element -xlinka
    private readonly List<AudioListener> _locallyExcluded = new List<AudioListener>();

    public bool IsLocallyExcluded(AudioListener listener)
        => listener != null && _locallyExcluded.Contains(listener);

    public void SetLocallyExcluded(AudioListener listener, bool excluded)
    {
        if (listener == null)
            return;
        bool present = _locallyExcluded.Contains(listener);
        if (present == excluded)
            return;
        if (excluded)
            _locallyExcluded.Add(listener);
        else
            _locallyExcluded.Remove(listener);
        // manager re-reads the list on the next frame's exclusion pass
        ExclusionsDirty = true;
    }

    internal void CollectExcludedVoices(List<AudioListenerVoice> output)
    {
        for (int i = 0; i < MutedListeners.Count; i++)
        {
            var listener = MutedListeners[i];
            var voice = listener?.Voice;
            if (voice != null)
                output.Add(voice);
        }

        for (int i = _locallyExcluded.Count - 1; i >= 0; i--)
        {
            var listener = _locallyExcluded[i];
            if (listener == null || listener.IsDestroyed)
            {
                _locallyExcluded.RemoveAt(i);
                continue;
            }
            var voice = listener.Voice;
            if (voice != null && !output.Contains(voice))
                output.Add(voice);
        }
    }

    public void SetupAsUI()
    {
        MixGroup.Value = GroupKind.UI;
        DopplerLevel.Value = 0f;
        BypassEffects.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        World?.Audio?.RegisterOutput(this);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        // any change pass re-reads the exclusion list, it's a few refs and change passes here are rare next to the
        // per-frame parameter push
        ExclusionsDirty = true;
        World?.Audio?.MarkOutputChanged(this);
    }

    public override void OnDestroy()
    {
        World?.Audio?.UnregisterOutput(this);
        base.OnDestroy();
    }

    private static float Clamp01(float value)
        => float.IsNaN(value) ? 0f : (value < 0f ? 0f : (value > 1f ? 1f : value));

    private static float Clamp(float value, float min, float max)
        => value < min ? min : (value > max ? max : value);

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static float Sanitize(float value)
        => float.IsNaN(value) || value < 0f ? 0f : value;
}
