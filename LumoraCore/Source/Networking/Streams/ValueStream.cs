// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Nexus.Protocol;

namespace Lumora.Core.Networking.Streams;

public enum ValueEncoding
{
    Full,

    Quantized,

    // quantized full keyframes with bit-packed deltas between, cheaper for slow-changing values
    Delta,

    // arrays of weights, a byte a component and only those off rest when that's shorter. every sample stands alone
    Bytes
}

public class ValueStream<T> : ImplicitStream, IValue<T>
{
    protected T _value = default!;

    protected readonly Sync<bool> _isInterpolated = new();
    protected readonly Sync<float> _interpolationOffset = new();
    protected readonly Sync<ValueEncoding> _encoding = new();
    protected readonly Sync<int> _fullFrameBits = new();
    protected readonly Sync<T> _fullFrameMin = new();
    protected readonly Sync<T> _fullFrameMax = new();
    protected readonly Sync<int> _deltaFrameBits = new();
    protected readonly Sync<T> _deltaFrameMin = new();
    protected readonly Sync<T> _deltaFrameMax = new();

    // delta-frame state, full keyframe every 30 then bit-packed deltas, bounds drift from a lost frame
    private const int KeyframeInterval = 30;
    private T _lastEncodedValue = default!;
    private bool _hasLastEncoded;
    private int _keyframeCounter;
    private T _lastDecodedValue = default!;
    private bool _hasLastDecoded;

    private bool _receivedFirstData;

    // SMOOTHING WHAT ARRIVES. remote only, samples kept on the owners clock and played on the owner's one playout clock,
    // see StreamPlayout. the ring holds every sample the clock can still be behind, a lag over two gaps played the
    // oldest of three kept samples a whole step at a time - xlinka
    private const double SmoothBreak = 0.6;
    private const int RingSize = 32;
    private const int RingMask = RingSize - 1;
    private T[]? _ringValues;
    private double[]? _ringTimes;
    // a jump is never played as motion. a sample the sender could not have moved to from the one before is a teleport,
    // the body holds where it was until that sample's moment and shows it in one frame, never a glide across - xlinka
    private bool[]? _ringCut;
    private double _shownFrom = double.NegativeInfinity;
    // the turn and size of a body step where its place jumped, set on them by what moves the body - xlinka
    internal bool StepsWithBody;
    private int _ringHead;
    private int _ringCount;
    private StreamPlayout? _playout;

    // positions and turns smooth always, any other stream when its owner asks for interpolation. the body animation,
    // eyes and mouth then play on the same clock as the body they belong to
    protected virtual bool SmoothsArrivals => false;

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    // direct field writes hold against owner samples at or before the write time
    // NaN marks another users write waiting on an owner resend, every hold runs out at the cap - xlinka
    private const double HoldMostSeconds = 1.0;
    private bool _held;
    private double _heldUntil;
    private double _heldSince;

    internal void HoldWritten(T value, double ownerTime)
    {
        _value = value;
        _held = true;
        _heldUntil = ownerTime;
        _heldSince = Now;
        // what came before the write is not played into what comes after it
        _ringCount = 0;
    }

    // stream and field stamp the same sync cycle with the same world time, give or take the tick rounding
    private const double SameMoment = 1e-5;

    // SYNC THREAD. the owner's own write of the field this stream carries, one more sample at the owner's time on it.
    // false leaves it to HoldWritten. a write older than what's kept is old news, the stream already moved past it. at
    // the same moment the field wins, it's the frame's last word and the stream sample was taken mid-frame
    internal bool KeepWritten(T value, double ownerTime)
    {
        if (IsLocal || !(SmoothsArrivals || IsInterpolated))
            return false;
        if (_held)
        {
            // the owner answering someone else's write, nothing from before that write plays into what follows
            _held = false;
            _ringCount = 0;
        }
        _receivedFirstData = true;
        if (_ringCount > 0)
        {
            int newest = (_ringHead + _ringCount - 1) & RingMask;
            double kept = _ringTimes![newest];
            if (ownerTime < kept - SameMoment)
                return true;
            if (ownerTime <= kept + SameMoment)
            {
                _ringValues![newest] = value;
                if (_ringCount > 1)
                {
                    int before = (newest - 1) & RingMask;
                    _ringCut![newest] = Jumps(_ringValues[before], value, kept - _ringTimes[before]);
                    if (_ringCut[newest] && Owner != null)
                        (_playout ??= StreamPlayout.For(Owner)).Cut(kept);
                }
                else
                {
                    _value = value;
                }
                return true;
            }
        }
        KeepSample(value, ownerTime);
        return true;
    }

    // SYNC THREAD. a new parent from the owner: every kept sample is a place in the old one, the stream starts over from
    // the written value at the owner's time. one older than that is dropped as late. false leaves it to HoldWritten
    internal bool RestartAt(T value, double ownerTime)
    {
        if (IsLocal || !(SmoothsArrivals || IsInterpolated))
            return false;
        _held = false;
        _ringCount = 0;
        _receivedFirstData = true;
        KeepSample(value, ownerTime);
        return true;
    }

    // a body that was being shown at this owner time on another path, riding a seat's delta, carries on from there
    // instead of freezing till the late clock gets to it, and drops back onto the clock as slowly as the clock itself
    // ever slows. WORLD THREAD reads it, set under the lock from the sync thread
    private const double AheadLetGo = 0.25;
    private double _aheadFrom = double.NaN;
    private double _ahead;
    private double _aheadAt;

    internal void PlayFrom(double ownerTime) => _aheadFrom = ownerTime;

    private double Ahead(double play)
    {
        if (!double.IsNaN(_aheadFrom))
        {
            _ahead = System.Math.Max(0.0, _aheadFrom - play);
            _aheadAt = Now;
            _aheadFrom = double.NaN;
        }
        if (_ahead <= 0.0)
            return play;
        double left = _ahead - (Now - _aheadAt) * AheadLetGo;
        if (left <= 0.0)
        {
            _ahead = 0.0;
            return play;
        }
        return play + left;
    }

    // SYNC THREAD. false when the sample is from before the write and gets dropped
    private bool PastHold(DateTime time)
    {
        if (!_held)
            return true;
        if (Now - _heldSince > HoldMostSeconds)
        {
            _held = false;
            return true;
        }
        if (double.IsNaN(_heldUntil) || time.Ticks / (double)TimeSpan.TicksPerSecond <= _heldUntil)
            return false;
        _held = false;
        return true;
    }

    public ValueEncoding Encoding
    {
        get => _encoding.Value;
        set
        {
            CheckOwnership();
            _encoding.Value = value;
        }
    }

    public int FullFrameBits
    {
        get => _fullFrameBits.Value;
        set { CheckOwnership(); _fullFrameBits.Value = value; }
    }

    public T FullFrameMin
    {
        get => _fullFrameMin.Value;
        set { CheckOwnership(); _fullFrameMin.Value = value; }
    }

    public T FullFrameMax
    {
        get => _fullFrameMax.Value;
        set { CheckOwnership(); _fullFrameMax.Value = value; }
    }

    public int DeltaFrameBits
    {
        get => _deltaFrameBits.Value;
        set { CheckOwnership(); _deltaFrameBits.Value = value; }
    }

    public T DeltaFrameMin
    {
        get => _deltaFrameMin.Value;
        set { CheckOwnership(); _deltaFrameMin.Value = value; }
    }

    public T DeltaFrameMax
    {
        get => _deltaFrameMax.Value;
        set { CheckOwnership(); _deltaFrameMax.Value = value; }
    }

    public bool IsInterpolated
    {
        get => _isInterpolated.Value;
        set
        {
            CheckOwnership();
            _isInterpolated.Value = value;
        }
    }

    // seconds
    public float InterpolationOffset
    {
        get => _interpolationOffset.Value;
        set
        {
            CheckOwnership();
            _interpolationOffset.Value = value;
        }
    }

    public override bool HasValidData
    {
        get
        {
            if (!_receivedFirstData)
                return IsLocal;
            return true;
        }
    }

    public T Value
    {
        get => _value;
        set
        {
            CheckOwnership();
            _value = value;
        }
    }

    public event Action<IChangeable> Changed = null!;

    protected override void OnInit()
    {
        base.OnInit();

        _interpolationOffset.Value = 0.05f;
        _encoding.Value = ValueEncoding.Full;
        _fullFrameBits.Value = 16;
        _deltaFrameBits.Value = 8;
    }

    // called by the streams creator before its sent anywhere, like InitializeDefaults for active and group
    // the host creates a joiners tracking streams and the joiners first sample has to already decode with the right encoding
    internal void InitializeQuantized(int bits, T min, T max)
    {
        _encoding.SetValueSilently(ValueEncoding.Quantized, change: false);
        _fullFrameBits.SetValueSilently(bits, change: false);
        _fullFrameMin.SetValueSilently(min, change: false);
        _fullFrameMax.SetValueSilently(max, change: false);
        _encoding.InvalidateSyncElement();
        _fullFrameBits.InvalidateSyncElement();
        _fullFrameMin.InvalidateSyncElement();
        _fullFrameMax.InvalidateSyncElement();
    }

    public void SetInterpolation()
    {
        CheckOwnership();
        _isInterpolated.Value = true;
        _interpolationOffset.Value = 0.05f;
    }

    public override void Update()
    {
        if (_held && !IsLocal)
        {
            if (Now - _heldSince <= HoldMostSeconds)
            {
                Changed?.Invoke(this);
                return;
            }
            _held = false;
        }
        if (_ringCount > 0 && !IsLocal)
            PlaySamples();

        Changed?.Invoke(this);
    }

    // SYNC THREAD, under the data model lock like every decode
    private void KeepSample(T value, double time)
    {
        double arrived = Now;
        _ringValues ??= new T[RingSize];
        _ringTimes ??= new double[RingSize];
        _ringCut ??= new bool[RingSize];
        double gap = 0.0;
        if (_ringCount > 0)
        {
            double newest = _ringTimes[(_ringHead + _ringCount - 1) & RingMask];
            // clock back by over 1s = sender restarted, anything else older is a late packet
            if (time <= newest && time > newest - 1.0)
                return;
            gap = time - newest;
            if (gap > SmoothBreak || gap < 0.0)
            {
                _ringCount = 0;
                gap = 0.0;
            }
        }
        if (_ringCount == RingSize)
        {
            _ringHead = (_ringHead + 1) & RingMask;
            _ringCount--;
        }
        int slot = (_ringHead + _ringCount) & RingMask;
        _ringCut[slot] = _ringCount > 0 && Jumps(_ringValues[(slot - 1) & RingMask], value, gap);
        if (_ringCut[slot] && Owner != null)
            (_playout ??= StreamPlayout.For(Owner)).Cut(time);
        if (_ringCount == 0)
            _shownFrom = double.NegativeInfinity;
        _ringValues[slot] = value;
        _ringTimes[slot] = time;
        _ringCount++;
        // the first after a break shows at once, the clock is behind it and holds it till it gets there
        if (_ringCount == 1)
            _value = value;
        if (Owner != null)
            (_playout ??= StreamPlayout.For(Owner)).Note(time, arrived, gap, GroupIndex);
    }

    // WORLD THREAD
    private void PlaySamples()
    {
        var values = _ringValues!;
        var times = _ringTimes!;
        int newest = (_ringHead + _ringCount - 1) & RingMask;
        if (_ringCount < 2 || Owner == null)
        {
            _value = values[newest];
            return;
        }
        double play = Ahead((_playout ??= StreamPlayout.For(Owner)).Play(Now, World?.Time.UpdateIndex ?? 0));
        if (play >= times[newest])
        {
            _value = values[newest];
            Shown(newest);
            return;
        }
        for (int k = _ringCount - 2; k >= 0; k--)
        {
            int i = (_ringHead + k) & RingMask;
            if (play < times[i])
                continue;
            int j = (i + 1) & RingMask;
            double span = times[j] - times[i];
            bool step = _ringCut![j] || (StepsWithBody && _playout!.CutBetween(times[i], times[j]));
            _value = step ? values[i] : Interpolate(values[i], values[j], span > 1e-9 ? (float)((play - times[i]) / span) : 1f);
            Shown(i);
            return;
        }
        _value = values[_ringHead];
    }

    // WORLD THREAD. the clock stepping onto a sample past a jump this frame tells the sender's swinging parts to carry
    // across it as they hung, the frame the body lands - xlinka
    private void Shown(int at)
    {
        double from = _ringTimes![at];
        if (from <= _shownFrom)
            return;
        for (int k = _ringCount - 1; k >= 0; k--)
        {
            int i = (_ringHead + k) & RingMask;
            double t = _ringTimes[i];
            if (t > from)
                continue;
            if (t <= _shownFrom)
                break;
            if (_ringCut![i])
            {
                _playout?.Jumped(World?.Time.UpdateIndex ?? 0);
                break;
            }
        }
        _shownFrom = from;
    }

    // a stream that knows what its values are says when two samples this far apart in this time cannot be motion
    // - xlinka
    protected virtual bool Jumps(T from, T to, double seconds) => false;

    public override void Decode(BinaryReader reader, StreamMessage message)
    {
        var enc = _encoding.Value;
        bool quantizable = StreamCoder.SupportsQuantization(typeof(T));
        T value;

        if (enc == ValueEncoding.Quantized && quantizable)
        {
            // A sample can beat its settings to the receiver. Reading raw wrist floats
            // as packed bits can put a hand hundreds of metres from the controller.
            int bytes = StreamCoder.QuantizedByteCount<T>(_fullFrameBits.Value);
            if (message.EntryLength is int length && length != bytes)
                return;
            var br = BitScratch.Read(reader, bytes);
            value = StreamCoder.DecodeQuantized(br, _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
        }
        else if (enc == ValueEncoding.Delta && quantizable)
        {
            if (!TryDecodeDeltaFrame(reader, out value))
                return; // a delta arrived before any keyframe, skip it, keep the current value
        }
        else
        {
            // The reader covers the whole group. Never finish a short pose with the next entry's header.
            if (message.EntryLength is int length &&
                ((typeof(T) == typeof(float3) && length != 3 * sizeof(float)) ||
                 (typeof(T) == typeof(floatQ) && length != 4 * sizeof(float))))
                return;
            value = SyncCoder.Decode<T>(reader);
        }

        WriteDataPoint(value, DateTime.FromBinary((long)(message.StreamTime * TimeSpan.TicksPerSecond)));
        _receivedFirstData = true;
    }

    public override void Encode(BinaryWriter writer)
    {
        var enc = _encoding.Value;
        bool quantizable = StreamCoder.SupportsQuantization(typeof(T));

        // FullFrameBits is synced so the quantized byte count is implied, no length prefix -xlinka
        if (enc == ValueEncoding.Quantized && quantizable)
        {
            var bw = BitScratch.Writer();
            StreamCoder.EncodeQuantized(bw, _value, _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
            writer.Write(bw.Packed());
        }
        else if (enc == ValueEncoding.Delta && quantizable)
        {
            EncodeDeltaFrame(writer);
        }
        else
        {
            SyncCoder.Encode(writer, _value);
        }
    }

    // delta frame = 1-bit full/delta flag then the bit-packed value, full = quantized absolute, delta = quantized
    // change from the last
    // length-prefixed since full and delta differ in size. keyframe every KeyframeInterval frames and on the first
    // so a lost deltas drift recovers at the next one -xlinka
    private void EncodeDeltaFrame(BinaryWriter writer)
    {
        bool full = !_hasLastEncoded || (_keyframeCounter % KeyframeInterval) == 0;

        var bw = BitScratch.Writer();
        bw.WriteBits(full ? 1u : 0u, 1);
        if (full)
            StreamCoder.EncodeQuantized(bw, _value, _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
        else
            StreamCoder.EncodeDelta(bw, _value, _lastEncodedValue, _deltaFrameMin.Value, _deltaFrameMax.Value, _deltaFrameBits.Value);

        var bytes = bw.Packed();
        writer.Write7BitEncodedInt(bytes.Length);
        writer.Write(bytes);

        _lastEncodedValue = _value;
        _hasLastEncoded = true;
        _keyframeCounter++;
    }

    private bool TryDecodeDeltaFrame(BinaryReader reader, out T value)
    {
        value = default!;

        int length = reader.Read7BitEncodedInt();
        if (length <= 0)
            return false;

        var br = BitScratch.Read(reader, length);
        bool full = br.ReadBits(1) == 1u;

        if (full)
        {
            value = StreamCoder.DecodeQuantized(br, _fullFrameMin.Value, _fullFrameMax.Value, _fullFrameBits.Value);
        }
        else
        {
            if (!_hasLastDecoded)
                return false; // can't apply a delta without a base value yet

            value = StreamCoder.DecodeDelta(br, _lastDecodedValue, _deltaFrameMin.Value, _deltaFrameMax.Value, _deltaFrameBits.Value);
        }

        _lastDecodedValue = value;
        _hasLastDecoded = true;
        return true;
    }

    protected void WriteDataPoint(T value, DateTime time)
    {
        if (!PastHold(time))
            return;
        if ((SmoothsArrivals || IsInterpolated) && !IsLocal)
            KeepSample(value, time.Ticks / (double)TimeSpan.TicksPerSecond);
        else
            _value = value;
    }

    protected virtual T Interpolate(T a, T b, float lerp)
    {
        return lerp < 0.5f ? a : b;
    }

    public override void Dispose()
    {
        _ringCount = 0;
        Changed = null!;
        base.Dispose();
    }
}

public class Float3ValueStream : ValueStream<Lumora.Core.Math.float3>
{
    protected override bool SmoothsArrivals => true;

    // set by what moves a body with this stream, unset never jumps. faster than this and several times the step before
    // is a teleport. fast motion keeps its speed from sample to sample so it still glides - xlinka
    internal float JumpSpeed = float.NaN;
    private const float JumpOverMotion = 4f;
    // a step is judged over a 60th of a second at least, a sample stamped a moment after the one before can still
    // carry a whole frame of motion - xlinka
    private const double JudgedOver = 1.0 / 60.0;
    private float _lastSpeed;

    protected override bool Jumps(Lumora.Core.Math.float3 from, Lumora.Core.Math.float3 to, double seconds)
    {
        float most = JumpSpeed;
        if (!(most > 0f) || seconds <= 0.0)
            return false;
        float distance = Lumora.Core.Math.float3.Distance(from, to);
        float judged = (float)(distance / System.Math.Max(seconds, JudgedOver));
        bool jump = judged > most && judged > _lastSpeed * JumpOverMotion;
        _lastSpeed = (float)(distance / seconds);
        return jump;
    }

    public override bool HasValidData
    {
        get
        {
            if (!base.HasValidData)
                return false;

            var v = _value;
            return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        }
    }

    protected override Lumora.Core.Math.float3 Interpolate(
        Lumora.Core.Math.float3 a,
        Lumora.Core.Math.float3 b,
        float lerp)
    {
        return new Lumora.Core.Math.float3(
            a.x + (b.x - a.x) * lerp,
            a.y + (b.y - a.y) * lerp,
            a.z + (b.z - a.z) * lerp
        );
    }

}

public class FloatQValueStream : ValueStream<Lumora.Core.Math.floatQ>
{
    protected override bool SmoothsArrivals => true;

    // a zero quaternion NaNs when normalized
    public override bool HasValidData
    {
        get
        {
            if (!base.HasValidData)
                return false;

            var q = _value;
            float lengthSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return lengthSq > 0.0001f;
        }
    }

    protected override Lumora.Core.Math.floatQ Interpolate(
        Lumora.Core.Math.floatQ a,
        Lumora.Core.Math.floatQ b,
        float lerp)
    {
        // slerp for constant angular velocity, no normalize-induced speed-up -xlinka
        return Lumora.Core.Math.floatQ.Slerp(a, b, lerp);
    }
}

// concrete subtype so it resolves by name on decode, the generic can't be instantiated over the wire
public class BoolValueStream : ValueStream<bool>
{
}

public class UShortValueStream : ValueStream<ushort>
{
}
