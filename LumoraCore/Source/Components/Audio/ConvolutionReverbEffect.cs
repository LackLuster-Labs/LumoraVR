// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Script;
using Room = Lumora.Audio.ImpulseResponse;

namespace Lumora.Core.Components.Audio;

// Level is decibels on the room only, PreDelay milliseconds. Mix 0 dry, 0.5 both at full level, 1 room alone
// prepared per machine from the clip, only the fields cross the wire. response normalised to unit energy -xlinka
[ComponentCategory("Audio")]
public class ConvolutionReverbEffect : AudioEffect
{
    public readonly AssetRef<AudioClip> ImpulseResponse;

    [Range(ConvolutionSettings.MinMix, ConvolutionSettings.MaxMix, "0.00")]
    public readonly Sync<float> Mix;

    // room only, dry signal untouched
    [Range(ConvolutionSettings.MinLevel, ConvolutionSettings.MaxLevel, "0.0")]
    public readonly Sync<float> Level;

    [Range(ConvolutionSettings.MinPreDelay, ConvolutionSettings.MaxPreDelay, "0")]
    [Quantity(typeof(TimeKind), "ms", Stored = "ms")]
    public readonly Sync<float> PreDelay;

    private readonly object _prepareLock = new();
    private ConvolutionFilter? _convolution;
    private AudioClipData? _requested;
    private int _requestedRate;
    private int _requestedBlock;
    private int _generation;
    private volatile bool _preparing;
    private volatile string? _failure;

    public ConvolutionReverbEffect()
    {
        ImpulseResponse = new AssetRef<AudioClip>(this);
        Mix = new Sync<float>(this, ConvolutionSettings.DefaultMix);
        Level = new Sync<float>(this, ConvolutionSettings.DefaultLevel);
        PreDelay = new Sync<float>(this, ConvolutionSettings.DefaultPreDelay);
    }

    // raw field values, the filter clamps them
    public ConvolutionSettings Settings => new()
    {
        Mix = Mix.Value,
        Level = Level.Value,
        PreDelay = PreDelay.Value,
    };

    // null until the clip has loaded and been prepared on this machine
    public Room? PreparedResponse => _convolution?.Response;

    public bool IsPreparing => _preparing;

    // why the last clip failed to prepare, or null
    public string? PrepareFailure => _failure;

    private static int MixerFrameSize => Engine.Current?.AudioSystem?.Simulator.FrameSize ?? AudioSimulator.DefaultFrameSize;

    protected override IAudioDspFilter CreateFilter()
    {
        _convolution = new ConvolutionFilter(MixerSampleRate, Settings);
        return _convolution;
    }

    // a pair filter starts on the already prepared room, the main filter's preparation pushes every later one to it
    protected override IAudioDspFilter CreatePairFilter()
    {
        var pair = new ConvolutionFilter(MixerSampleRate, Settings);
        lock (_prepareLock)
            pair.SetResponse(_convolution?.Response);
        return pair;
    }

    private void SetResponseEverywhere(ConvolutionFilter filter, Room? room)
    {
        filter.SetResponse(room);
        foreach (var pair in PairFilters)
            ((ConvolutionFilter)pair).SetResponse(room);
    }

    protected override void ApplySettings(IAudioDspFilter filter)
    {
        var convolution = (ConvolutionFilter)filter;
        convolution.Settings = Settings;
        if (ReferenceEquals(convolution, _convolution))
            Refresh(convolution);
    }

    // clip changes reach OnChanges, a new mixer frame size doesn't, so check it here
    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_convolution != null && !IsDestroyed)
            Refresh(_convolution);
    }

    public override void OnDestroy()
    {
        lock (_prepareLock)
            _generation++;
        base.OnDestroy();
    }

    // world thread. re-prepares when the clip, mixer rate or frame size changed, an overtaken preparation is dropped
    // when it finishes
    private void Refresh(ConvolutionFilter filter)
    {
        var clip = ImpulseResponse.Asset;
        var data = clip != null && clip.IsReady ? clip.Data : null;
        int rate = MixerSampleRate;
        int block = Room.BlockSizeFor(MixerFrameSize);
        if (data == null)
        {
            if (ImpulseResponse.Target == null && _requested != null)
            {
                _requested = null;
                lock (_prepareLock)
                {
                    _generation++;
                    SetResponseEverywhere(filter, null);
                }
                _preparing = false;
                _failure = null;
            }
            return;
        }
        if (ReferenceEquals(data, _requested) && rate == _requestedRate && block == _requestedBlock)
            return;

        _requested = data;
        _requestedRate = rate;
        _requestedBlock = block;
        int generation;
        lock (_prepareLock)
            generation = ++_generation;
        _preparing = true;
        _failure = null;
        Task.Run(() => Prepare(filter, data, rate, block, generation));
    }

    private void Prepare(ConvolutionFilter filter, AudioClipData data, int rate, int block, int generation)
    {
        try
        {
            var room = Room.FromClip(data, rate, block);
            lock (_prepareLock)
            {
                if (generation == _generation)
                    SetResponseEverywhere(filter, room);
            }
        }
        catch (Exception ex)
        {
            bool current;
            lock (_prepareLock)
                current = generation == _generation;
            if (current)
            {
                _failure = ex.Message;
                Logging.Logger.Warn($"Convolution Reverb: the impulse response could not be prepared: {ex.Message}");
            }
        }
        finally
        {
            if (generation == Volatile.Read(ref _generation))
                _preparing = false;
        }
    }
}
