// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core;
using Lumora.Core.Components.Audio;
using Lumora.Core.Networking.Streams;
using AudioInput = Lumora.Core.Audio.AudioInput;

namespace Lumora.Core.Components.Avatar;

// updates ahead of VisemeWeightDriver and the animator so both read this frame's mouth
// wearer taps the mic after the high pass, ahead of the suppressor, which runs 20 ms behind
// other machines analyse decoded voice, window picked at the playback cursor so it lands with the sound -xlinka
[ComponentCategory("Users/Avatar")]
[DefaultUpdateOrder(-200)]
public sealed class LipSyncAnalyzer : Component
{
    // mouth shuts after this long with nothing new off the mic
    private const float CaptureIdleSeconds = 0.25f;

    // per-avatar trim for rigs whose mouth shapes are authored hot
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> Strength;

    // read on the world thread
    private readonly VisemeAnalysis _analysis = new();
    private readonly float[] _scratch = new float[VisemeAnalysis.Count];

    // fed on the voice chain or sync thread, always under _feedLock
    // built on first use so an avatar in an inventory carries no window buffers
    private readonly object _feedLock = new();
    private VisemeAnalysis? _source;
    private VisemeFrames? _frames;
    private AudioInput? _tapped;
    private AudioStream? _remote;
    private bool _hasDecoded;
    private long _nextDecoded;

    private readonly VisemeClock _clock = new();
    private bool _hasShown;
    private long _shownStamp;
    private float _sinceCapture;

    private User? _user;
    private readonly AvatarFaceWearer _wearer = new();

    // goes by the wearer, not the hierarchy it sits in, so only the wearer's machine taps a mic
    private bool IsWornLocally => _user != null && ReferenceEquals(_user, World?.LocalUser);

    public LipSyncAnalyzer()
    {
        Strength = new Sync<float>(this, 1f);
    }

    // 1 = no speech
    public float Silence => _analysis[VisemeAnalysis.Silence];

    private float Gain => Strength.Value is > 0f and < float.PositiveInfinity ? Strength.Value : 0f;

    // voice level 0..1, the non-silence weight already scaled by loudness. a jaw that only opens and shuts follows this
    public float Level => MathF.Min(1f, (1f - Silence) * Gain);

    // closest viseme, 0 (silence) to 14 in viseme order
    public int Dominant
    {
        get
        {
            int dominant = VisemeAnalysis.Silence;
            float highest = _analysis[VisemeAnalysis.Silence];
            for (int i = 1; i < VisemeAnalysis.Count; i++)
            {
                if (_analysis[i] > highest)
                {
                    highest = _analysis[i];
                    dominant = i;
                }
            }
            return dominant;
        }
    }

    public float this[Viseme viseme]
    {
        get
        {
            int i = (int)viseme;
            if (i < 0 || i >= VisemeAnalysis.Count)
                return 0f;
            // turn up the whole syllable together so a gain above one keeps the mix intact
            float gain = Gain;
            float speech = 1f - Silence;
            if (i == VisemeAnalysis.Silence)
                return MathF.Min(Silence * gain, 1f - MathF.Min(1f, speech * gain));
            return speech > 0f ? MathF.Min(1f, _analysis[i] * MathF.Min(gain, 1f / speech)) : 0f;
        }
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveChanged += OnSlotActiveChanged;
    }

    // release microphone and stream here, not on the next update
    private void OnSlotActiveChanged(Slot slot)
    {
        if (Slot == null || Slot.IsActive)
            return;
        StopFeeds();
        _user = null;
        _analysis.Reset();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= OnSlotActiveChanged;
        StopFeeds();
        base.OnDestroy();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();

        // new wearer or none, drop the last ones mic and stream and start from silence
        if (_wearer.Update(Slot))
        {
            StopFeeds();
            _user = null;
            _analysis.Reset();
        }
        var wearer = _wearer.Current;
        if (wearer == null)
            return;
        _user = wearer.ActiveUser;
        if (_user == null)
            return;

        float delta = World?.Time.Delta ?? 0f;

        if (IsWornLocally)
        {
            StopListening();
            // same rule as the voice stream, muted, silenced, push to talk let go or focused on another world keeps the
            // mouth shut
            if (AudioInput.IsVoiceSending(_user, World))
            {
                EnsureTap(wearer);
                ShowCaptured(delta);
            }
            else
            {
                Untap();
                _analysis.AcceptSilence();
            }
        }
        else
        {
            Untap();
            EnsureListening(wearer);
            ShowHeard(delta);
        }

        _analysis.Advance(delta);
    }

    private void ShowCaptured(float delta)
    {
        if (_frames != null && _frames.TakeLatest(_scratch))
        {
            _analysis.Accept(_scratch);
            _sinceCapture = 0f;
            return;
        }

        _sinceCapture += delta;
        if (_sinceCapture >= CaptureIdleSeconds)
            _analysis.AcceptSilence();
    }

    private void ShowHeard(float delta)
    {
        var stream = _remote;
        var frames = _frames;
        if (stream == null || frames == null)
        {
            _analysis.AcceptSilence();
            return;
        }

        double latency = Engine.Current?.AudioSystem?.OutputLatencySeconds ?? 0.0;
        long heard = _clock.Update(stream.PlaybackIndex, latency, stream.SampleRate, delta);
        if (frames.TakeUpTo(heard, _scratch, out long stamp))
        {
            _analysis.Accept(_scratch);
            _shownStamp = stamp;
            _hasShown = true;
        }

        // nothing new arriving or past the last analysed window means voice stopped
        if (_clock.IsIdle || !_hasShown || heard - _shownStamp >= VisemeAnalysis.WindowSize)
            _analysis.AcceptSilence();
    }

    private static UserAudioStream? VoiceOf(UserRoot wearer)
        => wearer.GetRegisteredComponent<AvatarVoiceSource>()?.Source.Target as UserAudioStream;

    private void EnsureTap(UserRoot wearer)
    {
        var input = VoiceOf(wearer)?.CaptureInput ?? Engine.Current?.AudioSystem?.DefaultAudioInput;
        if (ReferenceEquals(input, _tapped))
            return;

        Untap();
        if (input == null)
            return;

        lock (_feedLock)
        {
            var frames = _frames ??= new VisemeFrames();
            var source = _source ??= new VisemeAnalysis();
            source.Reset();
            source.TracksLevel = true;
            source.VoiceProbability = 1f;
            source.Output = frames;
            frames.Clear();
            _tapped = input;
        }
        _sinceCapture = 0f;
        input.HighPassedSamples += OnHighPassedSamples;
    }

    private void Untap()
    {
        var input = _tapped;
        if (input == null)
            return;
        input.HighPassedSamples -= OnHighPassedSamples;
        lock (_feedLock)
            _tapped = null;
    }

    private void EnsureListening(UserRoot wearer)
    {
        var stream = VoiceOf(wearer)?.Stream.Target;
        if (stream != null && stream.IsDestroyed)
            stream = null;
        if (ReferenceEquals(stream, _remote))
            return;

        StopListening();
        if (stream == null)
            return;

        lock (_feedLock)
        {
            var frames = _frames ??= new VisemeFrames();
            var source = _source ??= new VisemeAnalysis();
            source.Reset();
            source.TracksLevel = false;
            source.VoiceProbability = 1f;
            source.Output = frames;
            frames.Clear();
            _hasDecoded = false;
            _remote = stream;
        }
        _clock.Reset();
        _hasShown = false;
        stream.SamplesDecoded += OnSamplesDecoded;
    }

    private void StopListening()
    {
        var stream = _remote;
        if (stream == null)
            return;
        stream.SamplesDecoded -= OnSamplesDecoded;
        lock (_feedLock)
            _remote = null;
    }

    private void StopFeeds()
    {
        Untap();
        StopListening();
    }

    // VOICE CHAIN THREAD
    // the analysis owns its buffers and touches nothing in the datamodel
    private void OnHighPassedSamples(AudioInput input, StereoSample[] buffer, int count)
    {
        if (buffer == null || count <= 0)
            return;

        lock (_feedLock)
        {
            var source = _source;
            if (source == null || !ReferenceEquals(input, _tapped))
                return;
            try
            {
                source.VoiceProbability = input.VoiceProbability;
                source.Write(buffer.AsSpan(0, System.Math.Min(count, buffer.Length)), input.TargetSampleRate);
            }
            catch
            {
                // a throw here lands in the voice chain, drop the bad frame
            }
        }
    }

    // SYNC THREAD, per decoded packet
    private void OnSamplesDecoded(AudioStream stream, ReadOnlySpan<StereoSample> samples, long firstIndex)
    {
        lock (_feedLock)
        {
            var source = _source;
            if (source == null || !ReferenceEquals(stream, _remote))
                return;
            try
            {
                // audio that doesnt follow the last packet, or lands in a ring the mixer already read dry when the
                // speaker paused, starts a fresh window, not one finished with the last sentences tail
                if (!_hasDecoded || firstIndex != _nextDecoded || stream.PlaybackIndex >= firstIndex)
                {
                    if (_hasDecoded && firstIndex < _nextDecoded)
                        _frames?.Clear();
                    source.Restart();
                }
                source.Write(samples, stream.SampleRate, firstIndex);
                _nextDecoded = firstIndex + samples.Length;
                _hasDecoded = true;
            }
            catch
            {
                // a throw here lands in the sync loop, a bad packet just means a still mouth
            }
        }
    }
}
