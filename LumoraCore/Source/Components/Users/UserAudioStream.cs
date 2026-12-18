// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Audio;
using Lumora.Core.Audio;
using Lumora.Core.Components.Audio;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class UserAudioStream : Component, IWorldAudioFeed
{
    public readonly SyncRef<AudioStream> Stream;

    [OldName("UseFilteredData")]
    public readonly Sync<bool> Filtered;

    // off for device streams, a non-voice capture ignores the voice mute and the host silencing this users mic
    public readonly Sync<bool> IsVoiceCapture;

    // not Enabled, a disabled component gets no update so it couldnt close capture or notice re-enable -xlinka
    public readonly Sync<bool> Paused;

    // which of the inputs channels a device stream sends, 0 the first. InputChannelCount of them, 0 runs to the
    // last. the defaults send what the device gives folded to stereo. one channel goes out mono, two as a pair
    // a voice capture ignores both -xlinka
    public readonly Sync<int> FirstInputChannel;
    public readonly Sync<int> InputChannelCount;

    private AudioInput? _preferredInput;

    // mirrors for the audio and capture threads, the mixer calls IsActive and Read on the audio thread and neither
    // may
    // touch a sync member
    private AudioStream? _source;
    private volatile bool _sourceUsable;

    private AudioStream? _captureTarget;
    private volatile bool _muted = true;

    private AudioInput? _subscribedInput;
    private bool _subscribed;
    private bool _subscribedFiltered = true;
    private bool _wasPaused;

    // a pick out of a stereo input done here on the capture thread, -1 sends the frames as they come
    private volatile int _stereoPick = -1;
    private StereoSample[] _picked = Array.Empty<StereoSample>();

    public UserAudioStream()
    {
        Stream = new SyncRef<AudioStream>(this);
        Filtered = new Sync<bool>(this, true);
        IsVoiceCapture = new Sync<bool>(this, true);
        Paused = new Sync<bool>(this, false);
        FirstInputChannel = new Sync<int>(this, 0);
        InputChannelCount = new Sync<int>(this, 0);
    }

    // local only, input devices are per machine so this can't be a replicated field
    public AudioInput? PreferredInput
    {
        get => _preferredInput;
        set => _preferredInput = value;
    }

    // input this stream captures from, so anything else on the same voice like the mouth taps the same device
    public AudioInput? CaptureInput => _preferredInput ?? Engine.Current?.AudioSystem?.DefaultAudioInput;

    public User? TargetUser => Stream.Target?.Owner ?? Slot?.ActiveUserRoot?.ActiveUser;

    // true while this machine sends nothing for this user. local user only, a remote always reads muted
    public bool IsMuted => _muted;

    // AUDIO THREAD

    public int ChannelCount => _source?.ChannelCount ?? 2;

    public bool IsActive
    {
        get
        {
            var source = _source;
            return _sourceUsable && source != null && source.IsActive;
        }
    }

    public void Read(Span<StereoSample> buffer, AudioSimulator simulator)
    {
        var source = _source;
        if (source == null)
        {
            buffer.Clear();
            return;
        }
        source.Read(buffer, simulator);
    }

    // WORLD THREAD

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var stream = Stream.Target;
        _source = stream;
        bool paused = Paused.Value;
        // flush the receiver's buffered tail or it plays the moment the stream comes back
        if (paused && !_wasPaused && stream != null && !stream.IsDestroyed && !stream.IsLocal)
            stream.ResetBuffer();
        _wasPaused = paused;
        _sourceUsable = stream != null && !stream.IsDestroyed && Enabled.Value && !paused;

        if (stream == null || stream.IsDestroyed)
        {
            Unsubscribe();
            return;
        }

        var owner = stream.Owner;
        if (owner == null || !ReferenceEquals(owner, World?.LocalUser))
        {
            // remote voice comes off the wire, not this machine's mic
            Unsubscribe();
            return;
        }

        _captureTarget = stream;
        ApplyCaptureState(stream, owner);
    }

    private void ApplyCaptureState(AudioStream stream, User owner)
    {
        // read before the state, the state seen below is at least this new
        long inputAt = MicTalk.InputAt;
        bool voice = IsVoiceCapture.Value;
        // a voice message being recorded on the same microphone is for one friend, not the room -xlinka
        bool muted = !Enabled.Value
            || Paused.Value
            || Slot?.IsActive != true
            || (voice ? !AudioInput.IsVoiceCaptureAllowed(owner, World) || VoiceRecorder.IsRecordingMessageFrom(CaptureInput)
                : World?.IsFocused != true);

        if (muted)
        {
            if (!_muted)
            {
                _muted = true;
                // half-encoded audio at mute is dropped, not held for the next mic open
                (stream as EncodedAudioStream)?.FlushEncoder();
            }
            Unsubscribe();
            return;
        }

        var input = voice ? CaptureInput : PickedInput(CaptureInput, stream);
        bool filtered = Filtered.Value;
        if (!ReferenceEquals(input, _subscribedInput) || filtered != _subscribedFiltered)
        {
            Unsubscribe();
            Subscribe(input, filtered);
        }

        // push to talk with the control up stays subscribed so the device and the filters keep running, only the
        // send stops and the half built frame goes
        bool talking = !voice || MicTalk.Sending;
        // the same goes for a whisper nobody near can hear yet, see VoiceSendGate
        if (voice && talking && VoiceSendGate.Holds(owner))
            talking = false;
        bool wasSending = !_muted;
        _muted = !_subscribed || !talking;
        if (wasSending && !talking)
            (stream as EncodedAudioStream)?.FlushEncoder();
        // what was captured up to this input pass may go, anything later waits for the next frame to look again
        else if (!_muted)
            (stream as EncodedAudioStream)?.GateAt(inputAt);
    }

    // an input wider than stereo hands the picked channels over as an input of its own, one thats stereo already
    // is picked from on the way past. a single channel makes the stream mono so it plays as one point
    private AudioInput? PickedInput(AudioInput? input, AudioStream stream)
    {
        int first = System.Math.Max(0, FirstInputChannel.Value);
        int count = System.Math.Max(0, InputChannelCount.Value);
        bool picking = first > 0 || count > 0;
        int width = input?.ChannelCount ?? 2;
        int start = System.Math.Min(first, width - 1);
        int carried = !picking ? 2 : count > 0 ? System.Math.Min(count, width - start) : width - start;
        if (stream is OpusStream opus && opus.Channels.Value != (carried == 1 ? 1 : 2))
            opus.Channels.Value = carried == 1 ? 1 : 2;

        if (!picking || input == null)
        {
            _stereoPick = -1;
            return input;
        }
        if (width > 2)
        {
            _stereoPick = -1;
            return Engine.Current?.AudioSystem?.ChannelView(input, first, count) ?? input;
        }
        // both channels of a stereo input are the frames as they come
        _stereoPick = carried >= 2 ? -1 : start;
        return input;
    }

    private void Subscribe(AudioInput? input, bool filtered)
    {
        if (input == null || _subscribed)
            return;

        try
        {
            if (filtered)
                input.NewFilteredSamples += OnCapturedSamples;
            else
                input.NewRawSamples += OnCapturedSamples;
            _subscribedInput = input;
            _subscribedFiltered = filtered;
            _subscribed = true;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UserAudioStream: could not open the capture input: {ex.Message}");
            _subscribedInput = null;
            _subscribed = false;
        }
    }

    private void Unsubscribe()
    {
        _muted = true;
        if (!_subscribed)
        {
            _subscribedInput = null;
            return;
        }

        var input = _subscribedInput;
        bool filtered = _subscribedFiltered;
        _subscribed = false;
        _subscribedInput = null;

        try
        {
            if (input != null)
            {
                if (filtered)
                    input.NewFilteredSamples -= OnCapturedSamples;
                else
                    input.NewRawSamples -= OnCapturedSamples;
            }
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"UserAudioStream: could not close the capture input: {ex.Message}");
        }
    }

    // CAPTURE THREAD
    // plain fields only, plus a stream write that locks for one memcpy
    private void OnCapturedSamples(ReadOnlySpan<StereoSample> samples)
    {
        if (_muted)
            return;

        var stream = _captureTarget;
        if (stream == null || stream.IsDestroyed)
            return;

        int pick = _stereoPick;
        if (pick >= 0)
        {
            if (_picked.Length < samples.Length)
                _picked = new StereoSample[System.Math.Max(samples.Length, _picked.Length * 2)];
            for (int i = 0; i < samples.Length; i++)
                _picked[i] = new StereoSample(pick == 0 ? samples[i].left : samples[i].right);
            stream.Write(new ReadOnlySpan<StereoSample>(_picked, 0, samples.Length));
            return;
        }

        stream.Write(samples);
    }

    public override void OnDestroy()
    {
        Unsubscribe();
        _captureTarget = null;
        _source = null;
        _sourceUsable = false;
        base.OnDestroy();
    }
}
