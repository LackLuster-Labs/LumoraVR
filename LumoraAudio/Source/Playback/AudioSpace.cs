// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Math;

namespace Lumora.Audio;

// inactive spaces skip the render so a background world goes silent, outputs keep state
public sealed class AudioSpace
{
    internal AudioSpace(AudioSimulator simulator) { Simulator = simulator; }

    private readonly object _lock = new object();
    private readonly List<AudioListenerVoice> _listeners = new List<AudioListenerVoice>();
    private readonly List<AudioOutputVoice> _outputs = new List<AudioOutputVoice>();
    private readonly List<AudioListenerVoice> _listenerAdds = new List<AudioListenerVoice>();
    private readonly List<AudioListenerVoice> _listenerRemoves = new List<AudioListenerVoice>();
    private readonly List<AudioOutputVoice> _outputAdds = new List<AudioOutputVoice>();
    private readonly List<AudioOutputVoice> _outputRemoves = new List<AudioOutputVoice>();

    private long[] _cullKeys = Array.Empty<long>();
    private int[] _cullSlots = Array.Empty<int>();
    private AudioOutputVoice[] _rendered = Array.Empty<AudioOutputVoice>();
    private volatile bool _isActive;

    public AudioSimulator Simulator { get; }

    public bool IsActive
    {
        get => _isActive;
        internal set => _isActive = value;
    }

    public AudioListenerVoice AddListener()
    {
        AudioListenerVoice listener = new AudioListenerVoice(this);
        lock (_lock)
        {
            _listenerAdds.Add(listener);
            if (!Simulator.RenderThreadLive) ApplyPendingLocked();
        }
        return listener;
    }

    public void RemoveListener(AudioListenerVoice listener)
    {
        if (listener == null) return;
        lock (_lock)
        {
            _listenerRemoves.Add(listener);
            if (!Simulator.RenderThreadLive) ApplyPendingLocked();
        }
    }

    public AudioOutputVoice AddOutput()
    {
        AudioOutputVoice output = new AudioOutputVoice(this);
        lock (_lock)
        {
            _outputAdds.Add(output);
            if (!Simulator.RenderThreadLive) ApplyPendingLocked();
        }
        return output;
    }

    public void RemoveOutput(AudioOutputVoice output)
    {
        if (output == null) return;
        lock (_lock)
        {
            _outputRemoves.Add(output);
            if (!Simulator.RenderThreadLive) ApplyPendingLocked();
        }
    }

    internal void ApplyPending()
    {
        lock (_lock) { ApplyPendingLocked(); }
    }

    private void ApplyPendingLocked()
    {
        bool changed = false;

        for (int i = 0; i < _listenerAdds.Count; i++)
        {
            AudioListenerVoice listener = _listenerAdds[i];
            if (_listeners.Contains(listener)) continue;
            _listeners.Add(listener);
            changed = true;
        }
        _listenerAdds.Clear();

        for (int i = 0; i < _outputAdds.Count; i++)
        {
            AudioOutputVoice output = _outputAdds[i];
            if (_outputs.Contains(output)) continue;
            _outputs.Add(output);
            changed = true;
        }
        _outputAdds.Clear();

        for (int i = 0; i < _listenerRemoves.Count; i++)
        {
            AudioListenerVoice listener = _listenerRemoves[i];
            if (!_listeners.Remove(listener)) continue;
            changed = true;
            // per-pair ramp state is keyed by listener so drop a removed one from every output or the dict just grows
            // for the whole bloody session
            for (int o = 0; o < _outputs.Count; o++) _outputs[o].ForgetListener(listener);
        }
        _listenerRemoves.Clear();

        for (int i = 0; i < _outputRemoves.Count; i++)
        {
            if (_outputs.Remove(_outputRemoves[i])) changed = true;
        }
        _outputRemoves.Clear();

        if (!changed) return;

        _sharingMoved = true;

        if (_cullKeys.Length < _outputs.Count)
        {
            int capacity = System.Math.Max(16, _outputs.Count * 2);
            _cullKeys = new long[capacity];
            _cullSlots = new int[capacity];
            _rendered = new AudioOutputVoice[capacity];
        }

        int frame = Simulator.FrameSize;
        for (int i = 0; i < _listeners.Count; i++) _listeners[i].EnsureBuffers(frame);
        for (int i = 0; i < _outputs.Count; i++) _outputs[i].EnsureBuffers(frame);
    }

    internal void EnsureBuffers(int frameSize)
    {
        for (int i = 0; i < _listeners.Count; i++) _listeners[i].EnsureBuffers(frameSize);
        for (int i = 0; i < _outputs.Count; i++) _outputs[i].EnsureBuffers(frameSize);
    }

    // order matters and its piss easy to break, pull every source before clearing any listener buffer
    // a source reading CurrentBuffer has to get last frames finished mix not a half-built one
    internal void Render(int frame, ref int activeOutputs, ref int culledOutputs, ref int activeListeners)
    {
        for (int i = 0; i < _listeners.Count; i++) _listeners[i].ApplyStaged();
        bool moved = _sharingMoved;
        for (int i = 0; i < _outputs.Count; i++) moved |= _outputs[i].ApplyStaged();
        if (moved)
        {
            _sharingMoved = false;
            _anyShared = AnyShared();
        }

        AudioListenerVoice? dopplerListener = null;
        for (int i = 0; i < _listeners.Count; i++)
        {
            if (_listeners[i].Device == null) continue;
            dopplerListener = _listeners[i];
            break;
        }

        int candidates = 0;
        for (int i = 0; i < _outputs.Count; i++)
        {
            AudioOutputVoice output = _outputs[i];
            output.BeginFrame();
            if (!output.HasActiveSource) continue;
            // priority in the high 32 bits, audibility bits in the low 32, one long sorts both with no comparer or boxing
            _cullKeys[candidates] = ((long)output.Priority << 32) | (uint)BitConverter.SingleToInt32Bits(output.Audibility(_listeners));
            _cullSlots[candidates] = i;
            candidates++;
        }

        int limit = System.Math.Max(0, Simulator.MaxActiveOutputs);
        int take = System.Math.Min(candidates, limit);
        if (take < candidates) Array.Sort(_cullKeys, _cullSlots, 0, candidates);

        int rendered = 0;
        for (int i = candidates - take; i < candidates; i++) _rendered[rendered++] = _outputs[_cullSlots[i]];

        MarkShared(rendered);

        for (int i = 0; i < rendered; i++) _rendered[i].PullFrame(Simulator, frame, dopplerListener);

        for (int i = 0; i < _listeners.Count; i++)
        {
            AudioListenerVoice listener = _listeners[i];
            listener.BeginFrame(frame);
            for (int o = 0; o < rendered; o++)
            {
                AudioOutputVoice output = _rendered[o];
                if (output.Excludes(listener)) continue;
                output.MixInto(listener, frame);
            }
            listener.FinishFrame(Simulator.SampleRate, frame);
        }

        activeOutputs += rendered;
        culledOutputs += candidates - take;
        activeListeners += _listeners.Count;
    }

    // ONE SOURCE, SEVERAL OUTPUTS
    // a source is read once per block however many outputs point at it. clip players and streams move their cursor on
    // every read, otherwise a second output on the same player gets the next block
    // first output to pull reads it, the rest copy that block. no resampling, they play at the sound's own rate, no
    // per-output doppler or pitch
    // open table by identity hash, a pairwise compare of 64 voices was a measurable slice of a block -xlinka
    // a slot belongs to this block while its stamp matches, nothing is cleared between blocks
    // an old slot keeps its voice and source alive until reused, at most the table's length of them
    private IAudioDataSource?[] _shareKeys = new IAudioDataSource?[128];
    private AudioOutputVoice?[] _shareFirst = new AudioOutputVoice?[128];
    private int[] _shareStamps = new int[128];
    private int _shareStamp;

    // any two outputs on one source, recomputed only when a source or the output list changes
    // most blocks share nothing and skip the table
    private bool _anyShared;
    private bool _sharingMoved;

    private bool AnyShared()
    {
        for (int i = 1; i < _outputs.Count; i++)
        {
            IAudioDataSource? source = _outputs[i].CurrentSource;
            if (source == null) continue;
            for (int j = 0; j < i; j++)
            {
                if (ReferenceEquals(_outputs[j].CurrentSource, source))
                    return true;
            }
        }
        return false;
    }

    private void MarkShared(int rendered)
    {
        if (!_anyShared || rendered < 2) return;
        int size = _shareKeys.Length;
        if (size < rendered * 2 || _shareStamp == int.MaxValue)
        {
            while (size < rendered * 2) size <<= 1;
            _shareKeys = new IAudioDataSource?[size];
            _shareFirst = new AudioOutputVoice?[size];
            _shareStamps = new int[size];
            _shareStamp = 0;
        }
        int stamp = ++_shareStamp;
        int mask = size - 1;
        for (int i = 0; i < rendered; i++)
        {
            AudioOutputVoice voice = _rendered[i];
            IAudioDataSource? source = voice.PulledSource;
            if (source == null) continue;
            int at = RuntimeHelpers.GetHashCode(source) & mask;
            while (true)
            {
                if (_shareStamps[at] != stamp)
                {
                    _shareStamps[at] = stamp;
                    _shareKeys[at] = source;
                    _shareFirst[at] = voice;
                    break;
                }
                if (ReferenceEquals(_shareKeys[at], source))
                {
                    AudioOutputVoice first = _shareFirst[at]!;
                    voice.SharedPull = first.SharedPull ??= first.OwnPull();
                    break;
                }
                at = (at + 1) & mask;
            }
        }
    }
}
