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

// chain array swapped by reference, world thread never touches it after, so the audio thread reads it lockless
// a ringing chain keeps the voice running on silence for the filter's reported tail, else 0.25 s after output goes quiet -xlinka
public sealed class AudioOutputVoice
{
    internal AudioOutputVoice(AudioSpace space)
    {
        Space = space;
        int frame = System.Math.Max(1, space.Simulator.FrameSize);
        _scratch = new StereoSample[frame];
        _block = new StereoSample[frame];
        _earMix = new StereoSample[frame];
        _fifo = new CircularAudioBuffer<StereoSample>(frame * FifoFrames);
        _spareEars = new BinauralEars(space.Simulator.SampleRate);
    }

    private const int FifoFrames = 4;
    private const int MaxFeedBlocks = 96;
    private const float SilenceFloor = 1e-6f;
    private const double QuietSeconds = 0.25;
    private const double MinRate = 1.0 / 64.0;
    private const double MaxRate = 64.0;
    // a rate step over a few percent per frame zips audibly on a moving source
    private const double MaxRateStep = 0.03;
    // seconds. velocities arrive once per world frame, doppler glides between them
    private const double DopplerGlideSeconds = 0.08;
    // shift under this is inaudible, at exactly 1 the voice stays on the native read
    private const double DopplerDeadband = 0.0005;
    private const double DopplerLanded = 0.00001;

    private struct PairGain
    {
        public float Left;
        public float Right;
    }

    private readonly object _paramLock = new object();
    private readonly HashSet<AudioListenerVoice> _stagedExcluded = new HashSet<AudioListenerVoice>();
    private readonly HashSet<AudioListenerVoice> _excluded = new HashSet<AudioListenerVoice>();
    private readonly Dictionary<AudioListenerVoice, PairGain> _pairs = new Dictionary<AudioListenerVoice, PairGain>(2);

    // EARS
    // per listener, kept across the stereo and routed mixes so a switch between them doesnt restart the cues
    // made here on the world thread with room for two so the usual one ear never allocates on the audio thread
    // a listener that comes and goes hands its ears back as the spare - xlinka
    private readonly Dictionary<AudioListenerVoice, BinauralEars> _ears = new Dictionary<AudioListenerVoice, BinauralEars>(2);
    private BinauralEars? _spareEars;
    private StereoSample[] _earMix;

    private AudioOutputParams _staged = AudioOutputParams.Default;
    private AudioOutputParams _current = AudioOutputParams.Default;
    private IAudioDataSource? _stagedSource;
    private IAudioDataSource? _source;
    private bool _paramsDirty;
    private bool _sourceDirty;
    private bool _excludedDirty;

    private StereoSample[] _scratch;
    private StereoSample[] _block;
    private CircularAudioBuffer<StereoSample> _fifo;
    private long _fifoPosition;
    private double _fifoFraction;
    private StereoSample _fifoLast;
    private double _rate = 1.0;
    private double _pitchRate = 1.0;
    private double _dopplerRate = 1.0;
    private bool _rateStarted;
    private bool _hasActiveSource;
    private bool _sourceActive;
    private float _peak;

    private IAudioDspFilter[] _stagedEffects = Array.Empty<IAudioDspFilter>();
    private IAudioDspFilter[] _effects = Array.Empty<IAudioDspFilter>();
    private bool _ringing;
    private int _quietSamples;

    // WIDE AND ROUTED
    // a source past stereo, a channel picked out of one or a listener on more than two speakers goes routed, carried
    // channels through a gain matrix per listener
    // a stereo source at defaults on a stereo listener never touches any of it -xlinka
    private int _sourceChannels = 2;
    private uint _sourceMask;
    private int _shapeFirst = int.MinValue;
    private int _shapeCount = int.MinValue;
    private AudioSpeakerLayout _signal = AudioSpeakerLayout.Stereo;
    private AudioSpeakerLayout _routedSignal = AudioSpeakerLayout.Stereo;
    private int _carryStart;
    private bool _wideSource;
    private bool _wideSignal;
    private bool _wasShared;
    internal SharedPull? SharedPull;
    private IAudioDspFilter[][] _stagedPairEffects = Array.Empty<IAudioDspFilter[]>();
    private IAudioDspFilter[][] _pairEffects = Array.Empty<IAudioDspFilter[]>();
    private volatile int _levelsWanted;

    // made the first time this voice goes wide or routed, a stereo voice only carries a null here
    private WideState? _w;

    private WideState W => _w ??= new WideState();

    private sealed class WideState
    {
        public readonly float[] RoutedFold = new float[2 * WideSample.MaxChannels];
        public AudioSpeakerLayout? FoldFor;
        public WideSample[] In = Array.Empty<WideSample>();
        public WideSample[] Frames = Array.Empty<WideSample>();
        public WideSample[] Block = Array.Empty<WideSample>();
        public CircularAudioBuffer<WideSample>? Fifo;
        public long FifoPosition;
        public double FifoFraction;
        public WideSample FifoLast;
        public SharedPull? OwnPull;
        public StereoSample[] PairScratch = Array.Empty<StereoSample>();
        public readonly Dictionary<AudioListenerVoice, float[]> Matrices = new();
        public readonly float[] Target = new float[WideSample.MaxChannels * WideSample.MaxChannels];
        public readonly float[] Pan = new float[WideSample.MaxChannels * WideSample.MaxChannels];
        public readonly StaticGainSlot A = new();
        public readonly StaticGainSlot B = new();
        public bool NextA = true;
        public readonly float[] LevelPeak = new float[WideSample.MaxChannels];
        public readonly float[] LevelRms = new float[WideSample.MaxChannels];
        public int LevelChannels;
    }

    private sealed class StaticGainSlot
    {
        public AudioSpeakerLayout? Signal;
        public AudioSpeakerLayout? Bus;
        public AudioSpeakerTarget Target;
        public readonly float[] Gains = new float[WideSample.MaxChannels * WideSample.MaxChannels];
    }

    // never draw from a streams Read, it advances the cursor and eats the fucking audio. copy this block instead -xlinka
    private readonly StereoSample[] _monitor = new StereoSample[1024];
    private int _monitorCount;
    private readonly object _monitorLock = new();

    public AudioSpace Space { get; }

    public void Update(in AudioOutputParams parameters)
    {
        lock (_paramLock)
        {
            _staged = parameters;
            _paramsDirty = true;
        }
    }

    public void SetSource(IAudioDataSource? source)
    {
        lock (_paramLock)
        {
            _stagedSource = source;
            _sourceDirty = true;
        }
    }

    // effect chain on this outputs own sound before positioning, null or empty = none
    // a filter cant be in two chains at once
    // lock free, copied into a fresh array on the callers thread and the audio thread picks it up next render
    public void SetEffects(IReadOnlyList<IAudioDspFilter>? effects)
    {
        int count = 0;
        if (effects != null)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                if (effects[i] != null) count++;
            }
        }
        IAudioDspFilter[] chain = count == 0 ? Array.Empty<IAudioDspFilter>() : new IAudioDspFilter[count];
        int at = 0;
        for (int i = 0; at < count; i++)
        {
            IAudioDspFilter filter = effects![i];
            if (filter != null) chain[at++] = filter;
        }
        Volatile.Write(ref _stagedEffects, chain);
    }

    // wider than stereo runs its chain once per channel pair, each with its own filters
    // pair 0 is SetEffects' chain, these are the rest in EffectPairs order of the carried channels
    public void SetPairEffects(int pair, IReadOnlyList<IAudioDspFilter>? effects)
    {
        if (pair <= 0 || pair >= WideSample.MaxChannels)
            return;
        IAudioDspFilter[] chain = AudioListenerVoice.CopyChain(effects);
        lock (_paramLock)
        {
            IAudioDspFilter[][] current = _stagedPairEffects;
            var next = new IAudioDspFilter[Math.Max(current.Length, pair + 1)][];
            for (int i = 0; i < next.Length; i++)
                next[i] = i < current.Length ? current[i] : Array.Empty<IAudioDspFilter>();
            next[pair] = chain;
            Volatile.Write(ref _stagedPairEffects, next);
        }
    }

    public static int EffectPairsFor(int sourceChannels, uint sourceMask, int firstChannel, int channelCount)
    {
        if (sourceChannels <= 2 && firstChannel <= 0 && (channelCount <= 0 || channelCount >= sourceChannels))
            return 1;
        var carried = AudioChannelMap.Carried(sourceChannels, sourceMask, firstChannel, channelCount, out int start, out int count);
        bool wide = sourceChannels > 2 || start > 0 || count < Math.Clamp(sourceChannels, 1, WideSample.MaxChannels);
        return wide ? carried.EffectPairs.Length : 1;
    }

    // per-channel levels are only measured while requested
    // a meter calls this every frame it shows them, measuring stops about a second after the last call
    public void RequestChannelLevels() => _levelsWanted = 100;

    // peak and RMS per carried channel, last measured block
    public int CopyChannelLevels(Span<float> peaks, Span<float> rms)
    {
        WideState? w = _w;
        if (w == null)
            return 0;
        lock (_monitorLock)
        {
            int n = Math.Min(w.LevelChannels, Math.Min(peaks.Length, rms.Length));
            w.LevelPeak.AsSpan(0, n).CopyTo(peaks);
            w.LevelRms.AsSpan(0, n).CopyTo(rms);
            return w.LevelChannels;
        }
    }

    // as of the last render
    public AudioSpeakerLayout CarriedLayout => _wideSignal ? _signal : _sourceChannels == 1 ? AudioSpeakerLayout.Mono : AudioSpeakerLayout.Stereo;

    public void SetExcludedListeners(IReadOnlyCollection<AudioListenerVoice>? excluded)
    {
        lock (_paramLock)
        {
            _stagedExcluded.Clear();
            if (excluded != null)
            {
                // copied here, not on the audio thread, the caller's collection is world thread and can change the
                // moment this returns
                foreach (AudioListenerVoice listener in excluded)
                {
                    if (listener != null) _stagedExcluded.Add(listener);
                }
            }
            _excludedDirty = true;
        }
    }

    // peak from the last frame this output rendered, for culling and meters
    public float LastPeakAmplitude => _peak;

    // returns samples written, 0 = nothing produced yet
    public int CopyMonitor(Span<StereoSample> destination)
    {
        lock (_monitorLock)
        {
            int n = System.Math.Min(destination.Length, _monitorCount);
            _monitor.AsSpan(0, n).CopyTo(destination);
            return n;
        }
    }

    internal int Priority => _current.Priority;

    internal bool HasActiveSource => _hasActiveSource;

    // true if this output switched source, the space recomputes sharing then
    internal bool ApplyStaged()
    {
        bool moved = false;
        _effects = Volatile.Read(ref _stagedEffects);
        _pairEffects = Volatile.Read(ref _stagedPairEffects);
        lock (_paramLock)
        {
            if (_paramsDirty)
            {
                _current = _staged;
                _paramsDirty = false;
            }
            if (_sourceDirty)
            {
                if (!ReferenceEquals(_source, _stagedSource))
                {
                    _source = _stagedSource;
                    ResetStream();
                    moved = true;
                }
                _sourceDirty = false;
            }
            if (_excludedDirty)
            {
                _excluded.Clear();
                foreach (AudioListenerVoice listener in _stagedExcluded) _excluded.Add(listener);
                _excludedDirty = false;
            }
        }
        return moved;
    }

    internal IAudioDataSource? CurrentSource => _source;

    internal void EnsureBuffers(int frameSize)
    {
        int size = System.Math.Max(1, frameSize);
        if (_scratch.Length == size) return;
        _scratch = new StereoSample[size];
        _block = new StereoSample[size];
        _earMix = new StereoSample[size];
        _fifo = new CircularAudioBuffer<StereoSample>(size * FifoFrames);
        if (_w?.Fifo != null)
            EnsureWide(size, force: true);
        ResetStream();
    }

    internal void ForgetListener(AudioListenerVoice listener)
    {
        _pairs.Remove(listener);
        _w?.Matrices.Remove(listener);
        if (_ears.Remove(listener, out BinauralEars? ears) && _spareEars == null)
        {
            ears.Reset();
            _spareEars = ears;
        }
    }

    // source this render reads, null while inactive. MarkShared groups outputs by it
    internal IAudioDataSource? PulledSource => _sourceActive ? _source : null;

    internal SharedPull OwnPull()
    {
        WideState w = W;
        SharedPull pull = w.OwnPull ??= new SharedPull();
        pull.Pulled = false;
        return pull;
    }

    // wide buffers only get allocated the first time something wide plays through this output
    private void EnsureWide(int frame, bool force = false)
    {
        WideState w = W;
        if (!force && w.Frames.Length >= frame && w.Fifo != null)
            return;
        int size = System.Math.Max(1, frame);
        w.In = new WideSample[size];
        w.Frames = new WideSample[size];
        w.Block = new WideSample[size];
        w.Fifo = new CircularAudioBuffer<WideSample>(size * FifoFrames);
        w.FifoPosition = 0;
        w.FifoFraction = 0.0;
        w.FifoLast = default;
    }

    // source channel count and which ones this output carries, re-read at the top of every pull
    private void ReadShape(IAudioDataSource? source, int frame)
    {
        int channels = 2;
        uint mask = 0;
        if (source != null)
        {
            // the mask only counts past stereo, two channels are L and R whatever it claims
            try
            {
                channels = source.ChannelCount;
                if (channels > 2)
                    mask = source.ChannelMask;
            }
            catch
            {
                channels = 2;
                mask = 0;
            }
        }
        if (channels < 1) channels = 1;
        else if (channels > WideSample.MaxChannels) channels = WideSample.MaxChannels;
        int first = _current.FirstChannel;
        int count = _current.ChannelCount;
        if (channels == _sourceChannels && mask == _sourceMask && first == _shapeFirst && count == _shapeCount)
            return;

        bool wasWideSource = _wideSource;
        _sourceChannels = channels;
        _sourceMask = mask;
        _shapeFirst = first;
        _shapeCount = count;
        _signal = AudioChannelMap.Carried(channels, mask, first, count, out _carryStart, out int carried);
        _wideSource = channels > 2;
        _wideSignal = _wideSource || _carryStart > 0 || carried < channels;
        _routedSignal = _wideSignal ? _signal : channels == 1 ? AudioSpeakerLayout.Mono : AudioSpeakerLayout.Stereo;
        if (_wideSignal)
            EnsureWide(frame);
        // a wide fifo holds frames of the old shape
        if (_wideSource != wasWideSource || _wideSource)
            ClearFifo();
    }

    internal bool Excludes(AudioListenerVoice listener) => _excluded.Count > 0 && _excluded.Contains(listener);

    internal void BeginFrame()
    {
        _peak = 0f;
        IAudioDataSource? source = _source;
        bool active = false;
        if (source != null)
        {
            try { active = source.IsActive; }
            catch { active = false; }
        }
        // FIFO leftovers are the tail of the sound that just stopped, keep them and they blip in front of the next one
        if (_sourceActive && !active) ClearFifo();
        _sourceActive = active;
        bool wasPlaying = _hasActiveSource;
        _hasActiveSource = active || (_ringing && _effects.Length > 0);
        // same for the ear lines, but only once nothing plays through them, an effect tail still needs what they hold
        if (wasPlaying && !_hasActiveSource) ClearEars();
        SharedPull = null;
    }

    internal float Audibility(List<AudioListenerVoice> listeners)
    {
        float best = 0f;
        bool anyBound = false;
        for (int i = 0; i < listeners.Count; i++)
        {
            AudioListenerVoice listener = listeners[i];
            if (listener.Device == null) continue;
            anyBound = true;
            float distance = (_current.Position - listener.CurrentParams.Position).Length;
            float gain = Spatializer.ShapeGain(_current, distance);
            if (gain > best) best = gain;
        }
        if (!anyBound) best = 1f;

        float audibility = _current.Volume * best;
        // the sort key packs this as raw float bits, so it has to be finite and non-negative
        if (!(audibility > 0f)) return 0f;
        return float.IsPositiveInfinity(audibility) ? float.MaxValue : audibility;
    }

    internal void PullFrame(AudioSimulator simulator, int frame, AudioListenerVoice? dopplerListener)
    {
        ReadShape(_source, frame);
        bool shared = SharedPull != null;
        if (shared != _wasShared)
        {
            _wasShared = shared;
            ClearFifo();
        }
        if (shared || _wideSignal)
            PullRouted(simulator, frame, dopplerListener, shared);
        else
            PullStereo(simulator, frame, dopplerListener);
        if (_levelsWanted > 0 && !_wideSignal)
            MeasureLevels(MemoryMarshal.Cast<StereoSample, float>(_scratch.AsSpan(0, frame)), 2, _sourceChannels == 1 ? 1 : 2, frame);
    }

    private void PullStereo(AudioSimulator simulator, int frame, AudioListenerVoice? dopplerListener)
    {
        IAudioDataSource? source = _source;
        Span<StereoSample> scratch = _scratch.AsSpan(0, frame);
        if (source == null || !_sourceActive)
        {
            // only hit while the output's own chain rings out, feed it silence
            scratch.Clear();
        }
        else
        {
            AdvanceRate(dopplerListener, frame, simulator.SampleRate);

            int produced = 0;
            if (_rate == 1.0)
            {
                // native rate skips the FIFO, the interpolating read holds its newest sample back and that costs a
                // whole frame
                // resampled leftovers play first so the switch doesnt skip or repeat a sample -xlinka
                produced = _fifo.Read(scratch, ref _fifoPosition);
                _fifoFraction = 0.0;
                if (produced < frame)
                {
                    Span<StereoSample> rest = scratch.Slice(produced);
                    try { source.Read(rest, simulator); }
                    catch { rest.Clear(); }
                    produced = frame;
                }
            }
            else
            {
                int blocks = 0;
                while (produced < frame && blocks < MaxFeedBlocks)
                {
                    produced += _fifo.Read(scratch.Slice(produced), ref _fifoPosition, _rate, ref _fifoFraction, ref _fifoLast);
                    if (produced >= frame) break;

                    Span<StereoSample> block = _block.AsSpan(0, frame);
                    try { source.Read(block, simulator); }
                    catch { block.Clear(); }
                    _fifo.Put(block);
                    blocks++;
                }
            }

            if (produced < frame) scratch.Slice(produced).Clear();
            SampleBuffers.Sanitize(scratch.Slice(0, frame));
        }

        bool tail = RunEffects(scratch, simulator.SampleRate);

        float peak = 0f;
        for (int i = 0; i < frame; i++)
        {
            float amplitude = scratch[i].AbsoluteAmplitude;
            if (amplitude > peak) peak = amplitude;
        }
        _peak = float.IsFinite(peak) ? peak : 0f;

        if (_effects.Length == 0)
        {
            _ringing = false;
        }
        else
        {
            _quietSamples = _peak > SilenceFloor ? 0 : System.Math.Min(int.MaxValue / 2, _quietSamples + frame);
            _ringing = tail || _quietSamples < QuietSeconds * simulator.SampleRate;
        }

        lock (_monitorLock)
        {
            int n = System.Math.Min(frame, _monitor.Length);
            scratch.Slice(0, n).CopyTo(_monitor);
            _monitorCount = n;
        }
    }

    // a block shared with other outputs, or a sound wider than stereo
    private void PullRouted(AudioSimulator simulator, int frame, AudioListenerVoice? dopplerListener, bool shared)
    {
        IAudioDataSource? source = _source;
        Span<StereoSample> scratch = _scratch.AsSpan(0, frame);
        if (source == null || !_sourceActive)
        {
            // only hit while the output's own chain rings out, feed it silence
            scratch.Clear();
            if (_wideSignal) W.In.AsSpan(0, frame).Clear();
        }
        else if (shared)
        {
            PullShared(source, simulator, frame, scratch);
        }
        else if (_wideSource)
        {
            PullWide(source, simulator, frame, dopplerListener);
        }
        else
        {
            AdvanceRate(dopplerListener, frame, simulator.SampleRate);

            int produced = 0;
            if (_rate == 1.0)
            {
                // native rate skips the FIFO, the interpolating read holds its newest sample back and that costs a
                // whole frame
                // resampled leftovers play first so the switch doesnt skip or repeat a sample -xlinka
                produced = _fifo.Read(scratch, ref _fifoPosition);
                _fifoFraction = 0.0;
                if (produced < frame)
                {
                    Span<StereoSample> rest = scratch.Slice(produced);
                    try { source.Read(rest, simulator); }
                    catch { rest.Clear(); }
                    produced = frame;
                }
            }
            else
            {
                int blocks = 0;
                while (produced < frame && blocks < MaxFeedBlocks)
                {
                    produced += _fifo.Read(scratch.Slice(produced), ref _fifoPosition, _rate, ref _fifoFraction, ref _fifoLast);
                    if (produced >= frame) break;

                    Span<StereoSample> block = _block.AsSpan(0, frame);
                    try { source.Read(block, simulator); }
                    catch { block.Clear(); }
                    _fifo.Put(block);
                    blocks++;
                }
            }

            if (produced < frame) scratch.Slice(produced).Clear();
            SampleBuffers.Sanitize(scratch.Slice(0, frame));
        }

        if (_wideSignal)
        {
            FinishWide(simulator, frame, scratch, source != null && _sourceActive);
            return;
        }

        bool tail = RunEffects(scratch, simulator.SampleRate);

        float peak = 0f;
        for (int i = 0; i < frame; i++)
        {
            float amplitude = scratch[i].AbsoluteAmplitude;
            if (amplitude > peak) peak = amplitude;
        }
        _peak = float.IsFinite(peak) ? peak : 0f;

        if (_effects.Length == 0)
        {
            _ringing = false;
        }
        else
        {
            _quietSamples = _peak > SilenceFloor ? 0 : System.Math.Min(int.MaxValue / 2, _quietSamples + frame);
            _ringing = tail || _quietSamples < QuietSeconds * simulator.SampleRate;
        }

        lock (_monitorLock)
        {
            int n = System.Math.Min(frame, _monitor.Length);
            scratch.Slice(0, n).CopyTo(_monitor);
            _monitorCount = n;
        }

    }

    // first output to pull reads the block, the others on this source copy it
    private void PullShared(IAudioDataSource source, AudioSimulator simulator, int frame, Span<StereoSample> scratch)
    {
        SharedPull pull = SharedPull!;
        if (!pull.Pulled)
        {
            pull.Pulled = true;
            pull.Wide = _wideSource;
            if (_wideSource)
            {
                if (pull.WideFrames.Length < frame) pull.WideFrames = new WideSample[frame];
                Span<WideSample> block = pull.WideFrames.AsSpan(0, frame);
                try { source.Read(block, simulator); }
                catch { block.Clear(); }
                SampleBuffers.Sanitize(block.AsFloats());
            }
            else
            {
                if (pull.Stereo.Length < frame) pull.Stereo = new StereoSample[frame];
                Span<StereoSample> block = pull.Stereo.AsSpan(0, frame);
                try { source.Read(block, simulator); }
                catch { block.Clear(); }
                SampleBuffers.Sanitize(block);
            }
        }

        // group read one shape and this output saw another, the channel count changed between the two reads
        if (_wideSource)
        {
            Span<WideSample> input = W.In.AsSpan(0, frame);
            if (pull.Wide)
                pull.WideFrames.AsSpan(0, frame).CopyTo(input);
            else
                for (int i = 0; i < frame; i++) input[i] = WideSample.FromStereo(pull.Stereo[i]);
        }
        else if (!pull.Wide)
        {
            pull.Stereo.AsSpan(0, frame).CopyTo(scratch);
        }
        else
        {
            for (int i = 0; i < frame; i++) scratch[i] = pull.WideFrames[i].ToStereo();
        }
    }

    // the stereo pull but wide, same fifo rules, every channel
    private void PullWide(IAudioDataSource source, AudioSimulator simulator, int frame, AudioListenerVoice? dopplerListener)
    {
        AdvanceRate(dopplerListener, frame, simulator.SampleRate);
        WideState w = W;
        Span<WideSample> input = w.In.AsSpan(0, frame);
        CircularAudioBuffer<WideSample> fifo = w.Fifo!;
        int produced = 0;
        if (_rate == 1.0)
        {
            produced = fifo.Read(input, ref w.FifoPosition);
            w.FifoFraction = 0.0;
            if (produced < frame)
            {
                Span<WideSample> rest = input.Slice(produced);
                try { source.Read(rest, simulator); }
                catch { rest.Clear(); }
                produced = frame;
            }
        }
        else
        {
            int blocks = 0;
            while (produced < frame && blocks < MaxFeedBlocks)
            {
                produced += fifo.Read(input.Slice(produced), ref w.FifoPosition, _rate, ref w.FifoFraction, ref w.FifoLast);
                if (produced >= frame) break;

                Span<WideSample> block = w.Block.AsSpan(0, frame);
                try { source.Read(block, simulator); }
                catch { block.Clear(); }
                fifo.Put(block);
                blocks++;
            }
        }

        if (produced < frame) input.Slice(produced).Clear();
        SampleBuffers.Sanitize(input.AsFloats());
    }

    // the carried channels into the wide frames, then this output's own chain, meter and monitor on them
    private void FinishWide(AudioSimulator simulator, int frame, Span<StereoSample> scratch, bool read)
    {
        int carried = _signal.ChannelCount;
        WideState w = W;
        Span<float> fold = RoutedFold(w);
        Span<WideSample> wide = w.Frames.AsSpan(0, frame);
        Span<float> to = wide.AsFloats();
        to.Clear();
        if (!read)
        {
        }
        else if (_wideSource)
        {
            ReadOnlySpan<float> from = w.In.AsSpan(0, frame).AsFloats();
            for (int i = 0, at = 0; i < frame; i++, at += WideSample.MaxChannels)
            {
                for (int c = 0; c < carried; c++)
                    to[at + c] = from[at + _carryStart + c];
            }
        }
        else
        {
            for (int i = 0; i < frame; i++)
            {
                StereoSample s = scratch[i];
                wide[i] = carried == 1 ? new WideSample(_carryStart == 0 ? s.left : s.right, 0f) : new WideSample(s.left, s.right);
            }
        }

        bool tail = RunWideEffects(wide, frame, simulator.SampleRate);

        float peak = 0f;
        for (int i = 0, at = 0; i < frame; i++, at += WideSample.MaxChannels)
        {
            for (int c = 0; c < carried; c++)
            {
                float amplitude = MathF.Abs(to[at + c]);
                if (amplitude > peak) peak = amplitude;
            }
        }
        _peak = float.IsFinite(peak) ? peak : 0f;

        if (_effects.Length == 0)
        {
            _ringing = false;
        }
        else
        {
            _quietSamples = _peak > SilenceFloor ? 0 : System.Math.Min(int.MaxValue / 2, _quietSamples + frame);
            _ringing = tail || _quietSamples < QuietSeconds * simulator.SampleRate;
        }

        // monitor is stereo whatever plays, meters and analysers read a pair
        lock (_monitorLock)
        {
            int n = System.Math.Min(frame, _monitor.Length);
            SurroundBus.Fold(to.Slice(0, n * WideSample.MaxChannels), WideSample.MaxChannels, carried, fold, _monitor.AsSpan(0, n));
            _monitorCount = n;
        }

        if (_levelsWanted > 0)
            MeasureLevels(to, WideSample.MaxChannels, carried, frame);
    }

    private bool RunWideEffects(Span<WideSample> wide, int frame, int sampleRate)
    {
        if (_effects.Length == 0) return false;
        WideState w = W;
        Span<float> floats = wide.AsFloats();
        if (w.PairScratch.Length < frame) w.PairScratch = new StereoSample[frame];
        Span<StereoSample> pair = w.PairScratch.AsSpan(0, frame);
        bool tail = false;
        ReadOnlySpan<(int Left, int Right)> pairs = _signal.EffectPairs;
        for (int p = 0; p < pairs.Length; p++)
        {
            IAudioDspFilter[] chain = p == 0 ? _effects : p < _pairEffects.Length ? _pairEffects[p] : Array.Empty<IAudioDspFilter>();
            if (chain.Length == 0) continue;
            var (left, right) = pairs[p];
            SurroundBus.TakePair(floats, WideSample.MaxChannels, left, right, pair);
            for (int i = 0; i < chain.Length; i++)
            {
                IAudioDspFilter filter = chain[i];
                bool enabled;
                try { enabled = filter.Enabled; }
                catch { enabled = false; }
                if (!enabled) continue;
                try
                {
                    filter.Process(pair, sampleRate);
                    if (filter is IAudioTailFilter ringing && ringing.HasTail) tail = true;
                }
                catch
                {
                    pair.Clear();
                    break;
                }
            }
            SampleBuffers.Sanitize(pair);
            SurroundBus.PutPair(floats, WideSample.MaxChannels, left, right, pair);
        }
        return tail;
    }

    private void MeasureLevels(ReadOnlySpan<float> samples, int stride, int channels, int frame)
    {
        _levelsWanted--;
        WideState w = W;
        lock (_monitorLock)
        {
            for (int c = 0; c < channels; c++)
            {
                float peak = 0f;
                double square = 0.0;
                for (int i = 0, at = c; i < frame; i++, at += stride)
                {
                    float s = samples[at];
                    float a = MathF.Abs(s);
                    if (a > peak) peak = a;
                    square += s * s;
                }
                w.LevelPeak[c] = peak;
                w.LevelRms[c] = frame > 0 ? (float)System.Math.Sqrt(square / frame) : 0f;
            }
            w.LevelChannels = channels;
        }
    }

    // once per render, in place. true if a filter reported a tail still to come
    private bool RunEffects(Span<StereoSample> buffer, int sampleRate)
    {
        IAudioDspFilter[] effects = _effects;
        if (effects.Length == 0) return false;

        bool tail = false;
        for (int i = 0; i < effects.Length; i++)
        {
            IAudioDspFilter filter = effects[i];
            bool enabled;
            try { enabled = filter.Enabled; }
            catch { enabled = false; }
            if (!enabled) continue;
            try
            {
                filter.Process(buffer, sampleRate);
                if (filter is IAudioTailFilter ringing && ringing.HasTail) tail = true;
            }
            catch
            {
                // a filter that threw left the buffer in fuck knows what state, silence beats noise
                buffer.Clear();
                tail = false;
                break;
            }
        }
        SampleBuffers.Sanitize(buffer);
        return tail;
    }

    // Only the device mix counts. Excluded listeners never reach MixInto.
    public volatile bool TrackDirection;
    private long _lastDirectionalSound;

    private void TrackSound(AudioListenerVoice listener, float distance, float gain)
    {
        if (TrackDirection && listener.Device != null && _peak * gain > 0.003f
            && Spatializer.PositionedShare(_current, distance) > 0f)
            Volatile.Write(ref _lastDirectionalSound, Stopwatch.GetTimestamp());
    }

    public bool RecentlyHeard
    {
        get
        {
            long last = Volatile.Read(ref _lastDirectionalSound);
            return last != 0 && Stopwatch.GetTimestamp() - last < Stopwatch.Frequency / 4;
        }
    }

    internal void MixInto(AudioListenerVoice listener, int frame)
    {
        if (_wideSignal || listener.IsSurround || _current.Speakers != AudioSpeakerTarget.Auto)
        {
            MixRouted(listener, frame);
            return;
        }
        // back from routed, fade in from zero not some stale gain from before the route
        if (_w != null && _w.Matrices.Count > 0 && _w.Matrices.Remove(listener))
            _pairs.Remove(listener);

        ref readonly AudioListenerParams listenerParams = ref listener.CurrentParams;
        float3 delta = _current.Position - listenerParams.Position;
        float distance = delta.Length;
        if (!float.IsFinite(distance)) distance = 0f;

        float shape = Spatializer.ShapeGain(_current, distance);
        Spatializer.ChannelGains(_current, listenerParams, delta, distance, shape, Space.Simulator.SampleRate,
            out float left, out float right, out BinauralCues cues);

        TrackSound(listener, distance, MathF.Max(left, right));
        _pairs.TryGetValue(listener, out PairGain previous);
        _pairs[listener] = new PairGain { Left = left, Right = right };

        if (previous.Left == 0f && previous.Right == 0f && left == 0f && right == 0f) return;

        Span<StereoSample> target = _current.IgnoreEffects ? listener.DryBuffer(frame) : listener.WetBuffer(frame);
        BinauralEars? ears = EarsFor(listener, Spatializer.PositionedShare(_current, distance) > 0f);
        if (ears == null)
        {
            SampleBuffers.MixRamped(target, _scratch.AsSpan(0, frame), previous.Left, left, previous.Right, right);
            return;
        }
        ears.Mix(_scratch.AsSpan(0, frame), target, previous.Left, left, previous.Right, right, cues,
            previous.Left == 0f && previous.Right == 0f);
    }

    // the pair's ears from the first block it is positioned, kept after so the lines always hold the past a delay
    // reads, and with no cues they mix to the bit what the plain gain mix does
    // null while the output never was positioned for this listener
    private BinauralEars? EarsFor(AudioListenerVoice listener, bool positioned)
    {
        if (_ears.TryGetValue(listener, out BinauralEars? ears))
            return ears;
        if (!positioned)
            return null;
        ears = _spareEars ?? new BinauralEars(Space.Simulator.SampleRate);
        _spareEars = null;
        _ears[listener] = ears;
        return ears;
    }

    private void ClearEars()
    {
        foreach (BinauralEars ears in _ears.Values)
            ears.Clear();
    }

    // carried channels x listener speakers. unpositioned = static map, positioned = panner
    // the blend between them is a straight mix of the two gains, same as the stereo law
    private void MixRouted(AudioListenerVoice listener, int frame)
    {
        ref readonly AudioListenerParams listenerParams = ref listener.CurrentParams;
        float3 delta = _current.Position - listenerParams.Position;
        float distance = delta.Length;
        if (!float.IsFinite(distance)) distance = 0f;
        float shape = Spatializer.ShapeGain(_current, distance);
        TrackSound(listener, distance, shape * _current.Volume);

        AudioSpeakerLayout bus = listener.Bus;
        AudioSpeakerLayout signal = _routedSignal;
        WideState w = W;
        int speakers = bus.ChannelCount;
        int carried = signal.ChannelCount;
        int size = speakers * carried;
        Span<float> target = w.Target.AsSpan(0, size);
        RoutedGains(w, listenerParams, delta, distance, shape, signal, bus, target, out BinauralCues cues);

        if (!w.Matrices.TryGetValue(listener, out float[]? previous) || previous.Length != size)
        {
            previous = new float[size];
            w.Matrices[listener] = previous;
            _pairs.Remove(listener);
        }

        bool sounding = false;
        bool wasSilent = true;
        for (int i = 0; i < size; i++)
        {
            if (previous[i] != 0f)
                wasSilent = false;
            if (previous[i] != 0f || target[i] != 0f)
                sounding = true;
        }
        if (sounding)
        {
            Span<float> into = _current.IgnoreEffects ? listener.DryChannels(frame) : listener.WetChannels(frame);
            // a pair of ears takes the gain matrix into its own pair first, then the cues into the mix
            // real speakers round the room get none, the listener's own head does that bit
            bool positioned = Spatializer.PositionedShare(_current, distance) > 0f;
            BinauralEars? ears = bus.IsSurround ? null : EarsFor(listener, positioned);
            Span<StereoSample> pair = default;
            if (ears != null)
            {
                pair = _earMix.AsSpan(0, frame);
                pair.Clear();
            }
            Span<float> to = ears != null ? MemoryMarshal.Cast<StereoSample, float>(pair) : into;
            if (_wideSignal)
                SurroundBus.MixRamped(to, speakers, w.Frames.AsSpan(0, frame).AsFloats(), WideSample.MaxChannels, carried, previous, target, frame);
            else
                SurroundBus.MixRamped(to, speakers, MemoryMarshal.Cast<StereoSample, float>(_scratch.AsSpan(0, frame)), 2, carried, previous, target, frame);
            if (ears != null)
                ears.Mix(pair, MemoryMarshal.Cast<float, StereoSample>(into), 1f, 1f, 1f, 1f, cues, wasSilent);
        }
        target.CopyTo(previous);
    }

    private void RoutedGains(WideState w, in AudioListenerParams listener, float3 delta, float distance, float shape,
        AudioSpeakerLayout signal, AudioSpeakerLayout bus, Span<float> gains, out BinauralCues cues)
    {
        Span<float> fold = RoutedFold(w);
        int speakers = bus.ChannelCount;
        int carried = signal.ChannelCount;
        int size = speakers * carried;
        float flat = shape * _current.Volume;
        if (!float.IsFinite(flat)) flat = 0f;
        ReadOnlySpan<float> unplaced = StaticGains(w, signal, bus, _current.Speakers).Slice(0, size);
        cues = BinauralCues.None;

        float blend = Spatializer.PositionedShare(_current, distance);
        if (!(blend > 0f))
        {
            for (int i = 0; i < size; i++) gains[i] = unplaced[i] * flat;
            return;
        }

        Span<float> placed = w.Pan.AsSpan(0, size);
        placed.Clear();
        float3 local = listener.Rotation.Inverse * delta;
        if (bus.IsSurround)
        {
            SurroundPanner.Direction(local.x, local.y, local.z, out float azimuth, out float directness);
            if (carried == 1)
            {
                SurroundPanner.AddPoint(bus, azimuth, directness, SurroundPanner.MonoWeight, placed, 0, 1);
            }
            else
            {
                // a pair of points, then folded onto however many channels the signal has
                Span<float> points = stackalloc float[2 * WideSample.MaxChannels];
                points = points.Slice(0, 2 * speakers);
                points.Clear();
                SurroundPanner.AddPoint(bus, azimuth - SurroundPanner.PairHalfWidth, directness, 1f, points, 0, 2);
                SurroundPanner.AddPoint(bus, azimuth + SurroundPanner.PairHalfWidth, directness, 1f, points, 1, 2);
                for (int s = 0; s < speakers; s++)
                {
                    float l = points[s * 2];
                    float r = points[s * 2 + 1];
                    for (int c = 0; c < carried; c++)
                        placed[s * carried + c] = l * fold[c] + r * fold[carried + c];
                }
            }
        }
        else
        {
            Spatializer.StereoPan(local, out float panLeft, out float panRight, _current.PanningStrength);
            Spatializer.Cues(local, blend, Space.Simulator.SampleRate, out cues, _current.PanningStrength);
            for (int c = 0; c < carried; c++)
            {
                placed[c] = panLeft * fold[c];
                placed[carried + c] = panRight * fold[carried + c];
            }
        }

        for (int i = 0; i < size; i++)
        {
            float gain = flat * (unplaced[i] + (placed[i] - unplaced[i]) * blend);
            gains[i] = float.IsFinite(gain) ? gain : 0f;
        }
    }

    // two slots, an output usually mixes for one listener on the device and maybe one more
    // routed signal's fold to a pair, recomputed only when the signal shape changes
    private Span<float> RoutedFold(WideState w)
    {
        if (!ReferenceEquals(w.FoldFor, _routedSignal))
        {
            AudioChannelMap.FoldToStereo(_routedSignal, w.RoutedFold);
            w.FoldFor = _routedSignal;
        }
        return w.RoutedFold;
    }

    private static ReadOnlySpan<float> StaticGains(WideState w, AudioSpeakerLayout signal, AudioSpeakerLayout bus, AudioSpeakerTarget target)
    {
        if (ReferenceEquals(w.A.Signal, signal) && ReferenceEquals(w.A.Bus, bus) && w.A.Target == target)
            return w.A.Gains;
        if (ReferenceEquals(w.B.Signal, signal) && ReferenceEquals(w.B.Bus, bus) && w.B.Target == target)
            return w.B.Gains;
        StaticGainSlot slot = w.NextA ? w.A : w.B;
        w.NextA = !w.NextA;
        AudioChannelMap.Static(signal, target, bus, slot.Gains);
        slot.Signal = signal;
        slot.Bus = bus;
        slot.Target = target;
        return slot.Gains;
    }

    private void AdvanceRate(AudioListenerVoice? dopplerListener, int frame, int sampleRate)
    {
        double pitch = _current.Pitch;
        if (!(pitch > MinRate)) pitch = MinRate;
        else if (pitch > MaxRate) pitch = MaxRate;

        double doppler = 1.0;
        if (dopplerListener != null)
        {
            ref readonly AudioListenerParams listenerParams = ref dopplerListener.CurrentParams;
            float3 delta = _current.Position - listenerParams.Position;
            float distance = delta.Length;
            if (float.IsFinite(distance)) doppler = Spatializer.Doppler(_current, listenerParams, delta, distance);
        }
        if (System.Math.Abs(doppler - 1.0) < DopplerDeadband) doppler = 1.0;

        if (!_rateStarted)
        {
            _pitchRate = pitch;
            _dopplerRate = doppler;
            _rateStarted = true;
        }
        else
        {
            double step = System.Math.Max(_pitchRate * MaxRateStep, 0.0005);
            double move = pitch - _pitchRate;
            if (move > step) move = step;
            else if (move < -step) move = -step;
            _pitchRate += move;

            double glide = doppler - _dopplerRate;
            _dopplerRate = System.Math.Abs(glide) < DopplerLanded
                ? doppler
                : _dopplerRate + glide * (1.0 - System.Math.Exp(-frame / (DopplerGlideSeconds * sampleRate)));
        }

        _rate = _pitchRate * _dopplerRate;
        if (!(_rate > MinRate)) _rate = MinRate;
        else if (_rate > MaxRate) _rate = MaxRate;
    }

    private void ResetStream()
    {
        ClearFifo();
        _rateStarted = false;
        _peak = 0f;
    }

    private void ClearFifo()
    {
        _fifo.Clear();
        _fifoPosition = 0;
        _fifoFraction = 0.0;
        _fifoLast = default;
        WideState? w = _w;
        if (w?.Fifo == null) return;
        w.Fifo.Clear();
        w.FifoPosition = 0;
        w.FifoFraction = 0.0;
        w.FifoLast = default;
    }
}
