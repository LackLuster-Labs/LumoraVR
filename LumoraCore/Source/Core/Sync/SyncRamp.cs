// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Components.Utility;
using Lumora.Core.Math;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// on the session clock. only the two line numbers replicate
// no rotations: quaternion spin is composition, not linear. use a spinner component -xlinka
public class SyncRamp<T> : ConflictingSyncElement, ISyncMemberCopy
{
    private T _base;
    private T _rate;
    private double _anchor;
    private bool _running;

    public event Action<SyncRamp<T>>? OnRampChange;

    public SyncRamp()
    {
        // not in a static constructor, that runs on any touch of the closed type
        // and then IsSupportedType couldnt be called for an unsupported T, cheers C# -xlinka
        if (!IsSupportedType)
            throw new Exception($"{typeof(T)} cannot ramp: no additive blend for it");

        _base = SyncCoder.GetDefault<T>();
        _rate = default!;
    }

    // rotations blend but don't add linearly, so out. a ramp only needs component-wise lerp and add
    public static bool IsSupportedType
        => typeof(T) != typeof(floatQ) && ValueOps<T>.CanBlend && ValueOps<T>.CanStep;

    private double NowSeconds => UtilityClock.Seconds(World);

    // value at AnchorSeconds
    public T BaseValue => _base;

    public double AnchorSeconds => _anchor;

    public double Elapsed => _running ? NowSeconds - _anchor : 0.0;

    // per second
    public T Rate
    {
        get => _rate;
        set
        {
            if (SyncCoder.Equals(_rate, value))
                return;
            // re-anchor first or elapsed time replays at the new rate and the value jumps
            if (_running)
                SetAll(ValueAt(NowSeconds), value, NowSeconds, true);
            else
                SetAll(_base, value, _anchor, false);
        }
    }

    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value)
                return;
            // start and stop both freeze the current value into the base, start continues from here and stop holds
            // where it stopped
            SetAll(ValueAt(NowSeconds), _rate, NowSeconds, value);
        }
    }

    // a write re-anchors
    public T Value
    {
        get => ValueAt(NowSeconds);
        set => SetAll(value, _rate, NowSeconds, _running);
    }

    // explicit instant so callers can look ahead without the clock
    public T ValueAt(double sessionSeconds)
    {
        if (!_running)
            return _base;
        float elapsed = (float)(sessionSeconds - _anchor);
        if (!float.IsFinite(elapsed))
            return _base;
        return ValueOps<T>.Step!(_base, Scale(_rate, elapsed));
    }

    // lerp from zero is scaling, a + (b - a) * t component-wise, and every supported types zero is its default
    // reuses the ValueOps blend so theres no second per-type arithmetic table to drift -xlinka
    private static T Scale(T value, float factor) => ValueOps<T>.Blend!(default!, value, factor);

    public void Start()
    {
        if (!_running)
            SetAll(ValueAt(NowSeconds), _rate, NowSeconds, true);
    }

    public void Stop()
    {
        if (_running)
            SetAll(ValueAt(NowSeconds), _rate, NowSeconds, false);
    }

    // restarts from value, rate and running flag untouched
    public void Reanchor(T value) => SetAll(value, _rate, NowSeconds, _running);

    private void SetAll(T baseValue, T rate, double anchor, bool running, bool sync = true, bool change = true)
    {
        if (!double.IsFinite(anchor))
            anchor = 0.0;

        if (!BeginModification(throwOnError: false))
            return;

        _base = baseValue;
        _rate = rate;
        _anchor = anchor;
        _running = running;

        if (sync)
            InvalidateSyncElement();

        if (change)
        {
            BlockModification();
            WasChanged = true;
            try
            {
                OnRampChange?.Invoke(this);
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"SyncRamp: ramp change handler threw: {ex}");
            }
            UnblockModification();
        }

        EndModification();
    }

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write(_running);
        writer.Write(_anchor);
        SyncCoder.Encode(writer, _base);
        SyncCoder.Encode(writer, _rate);
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        bool running = reader.ReadBoolean();
        double anchor = reader.ReadDouble();
        T baseValue = SyncCoder.Decode<T>(reader);
        T rate = SyncCoder.Decode<T>(reader);
        // session-clock seconds cross raw, the clock already applied the offset
        SetAll(baseValue, rate, anchor, running, sync: false);
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
        => InternalEncodeFull(writer, outboundMessage);

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
        => InternalDecodeFull(reader, inboundMessage);

    protected override void InternalClearDirty()
    {
    }

    // saves the CURRENT value never the anchor, a restored anchor measures against a clock that moved on
    // a running ramp would reload having travelled however long the world sat on disk. same call as SyncTimeAnchor

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Running", _running);
        dictionary.Add("Value", DataTreeCoder.Encode(ValueAt(NowSeconds)));
        dictionary.Add("Rate", DataTreeCoder.Encode(_rate));
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        bool running = dictionary.ExtractOrDefault("Running", false);
        T baseValue = dictionary.TryGetNode("Value") is { } valueNode
            ? DataTreeCoder.Decode<T>(valueNode)
            : SyncCoder.GetDefault<T>();
        T rate = dictionary.TryGetNode("Rate") is { } rateNode
            ? DataTreeCoder.Decode<T>(rateNode)
            : default!;

        SetAll(baseValue, rate, NowSeconds, running, sync: LoadReplicates, change: false);
    }

    // four plain values, no sync member, so the duplication walk cant reach them and a copy comes out at default and stopped
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncRamp<T> other || ReferenceEquals(other, this))
            return;
        SetAll(other._base, other._rate, other._anchor, other._running);
    }

    public override object? GetValueAsObject() => Value;

    public override void Dispose()
    {
        OnRampChange = null;
        base.Dispose();
    }

    public override string ToString() => $"{Value} ({(_running ? "running" : "held")} at {_rate}/s)";
}
