// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core.Components.Utility;
using Lumora.Core.Networking;
using Lumora.Core.Networking.Sync;
using Lumora.Core.Persistence;

namespace Lumora.Core;

public enum PlaybackLoopMode : byte
{
    // clamps to the range, holds the last frame
    Once = 0,

    Loop = 1,

    PingPong = 2
}

public static class PlaybackLoop
{
    public static float Wrap(float time, float length, PlaybackLoopMode mode)
    {
        if (!float.IsFinite(time))
            return 0f;

        // clip length only comes after probing and a keyless animation has none, zero would park readers at the start
        if (length <= 0f)
            return time < 0f ? 0f : time;

        switch (mode)
        {
            case PlaybackLoopMode.Loop:
                {
                    float t = time % length;
                    return t < 0f ? t + length : t;
                }
            case PlaybackLoopMode.PingPong:
                {
                    float period = length * 2f;
                    float t = time % period;
                    if (t < 0f)
                        t += period;
                    return t <= length ? t : period - t;
                }
            default:
                return time < 0f ? 0f : (time > length ? length : time);
        }
    }

    // loop and ping-pong never finish
    public static bool IsFinished(float time, float length, PlaybackLoopMode mode)
        => mode == PlaybackLoopMode.Once && length > 0f && time >= length;
}

// use shared session time rather than per-peer world time and do not rely on sample-accurate audio alignment - xlinka
public class SyncPlayback : ConflictingSyncElement, ISyncMemberCopy
{
    private double _anchor;
    private float _anchorPosition;
    private float _speed = 1f;
    private bool _playing;
    private PlaybackLoopMode _loop;

    private float _length = -1f;

    public event Action<SyncPlayback>? OnPlaybackChange;

    // not state, the clip or media replicates on its own. negative = unknown, never wraps, never finishes
    public float Length
    {
        get => _length;
        set => _length = float.IsFinite(value) ? value : -1f;
    }

    public bool HasLength => _length > 0f;

    private double NowSeconds => UtilityClock.Seconds(World);

    // when the head was at AnchorPosition, session-clock seconds
    public double AnchorSeconds => _anchor;

    public float AnchorPosition => _anchorPosition;

    // raw flag, use IsPlaying. a Once clip that ran out keeps it set and clearing would need a write from some peer
    public bool Playing => _playing;

    public float Speed
    {
        get => _speed;
        set
        {
            value = float.IsFinite(value) ? value : 0f;
            if (value == _speed)
                return;

            // re-anchor first or the head jumps, elapsed time under the old anchor would replay at the new rate
            if (_playing)
                InternalSetState(anchor: NowSeconds, anchorPosition: RawPositionAt(NowSeconds), speed: value);
            else
                InternalSetState(speed: value);
        }
    }

    public PlaybackLoopMode LoopMode
    {
        get => _loop;
        set
        {
            if (value == _loop)
                return;

            // leaving a loop past the end would clamp the head to the last frame, re-anchor at the wrapped position
            // so it stays put
            InternalSetState(loop: value, anchor: NowSeconds, anchorPosition: PositionAt(NowSeconds));
        }
    }

    // wrapped into the range. a write re-anchors, so a scrub replicates as a state change, not a stream
    public float Position
    {
        get => PositionAt(NowSeconds);
        set => Seek(value);
    }

    public float RawPosition => RawPositionAt(NowSeconds);

    public float NormalizedPosition
    {
        get => HasLength ? Position / _length : -1f;
        set
        {
            if (HasLength)
                Seek(value * _length);
        }
    }

    public bool IsPlaying => IsPlayingAt(NowSeconds);

    public bool IsFinished => !IsPlaying && _loop == PlaybackLoopMode.Once && HasLength
        && (_speed >= 0f ? RawPosition >= _length : RawPosition <= 0f);

    public float StartPosition => _speed >= 0f ? 0f : (HasLength ? _length : 0f);

    // EVALUATION

    public float RawPositionAt(double sessionSeconds)
    {
        if (!_playing || _speed == 0f)
            return _anchorPosition;
        return _anchorPosition + (float)((sessionSeconds - _anchor) * _speed);
    }

    public float PositionAt(double sessionSeconds)
        => PlaybackLoop.Wrap(RawPositionAt(sessionSeconds), _length, _loop);

    public bool IsPlayingAt(double sessionSeconds)
    {
        if (!_playing || IsDisposed)
            return false;
        if (_loop != PlaybackLoopMode.Once)
            return true;
        if (!HasLength)
            return true;

        float raw = RawPositionAt(sessionSeconds);
        if (!float.IsFinite(raw))
            return false;
        return _speed >= 0f ? raw < _length : raw > 0f;
    }

    public int LoopCountAt(double sessionSeconds)
    {
        if (_loop == PlaybackLoopMode.Once || !HasLength)
            return 0;
        float raw = RawPositionAt(sessionSeconds);
        if (!float.IsFinite(raw))
            return 0;
        float period = _loop == PlaybackLoopMode.PingPong ? _length * 2f : _length;
        return (int)(raw / period);
    }

    // TRANSPORT

    // from the start, in the speed's direction
    public void Play() => InternalSetState(playing: true, anchor: NowSeconds, anchorPosition: StartPosition);

    // from the current head. a finished Once clip starts over
    public void Resume()
    {
        if (IsPlaying)
            return;
        if (_loop == PlaybackLoopMode.Once && HasLength
            && (_speed >= 0f ? RawPosition >= _length : RawPosition <= 0f))
        {
            Play();
            return;
        }
        InternalSetState(playing: true, anchor: NowSeconds, anchorPosition: Position);
    }

    public void Pause()
    {
        if (!_playing)
            return;
        InternalSetState(playing: false, anchor: NowSeconds, anchorPosition: Position);
    }

    // stops and rewinds
    public void Stop() => InternalSetState(playing: false, anchor: NowSeconds, anchorPosition: StartPosition);

    public void Restart() => Play();

    public void Seek(float position)
    {
        if (!float.IsFinite(position))
            position = 0f;
        InternalSetState(anchor: NowSeconds, anchorPosition: position);
    }

    public void TogglePlayback()
    {
        if (IsPlaying)
            Pause();
        else
            Resume();
    }

    // re-seeks only past the tolerance, so a follower tracking an external source doesn't re-anchor and replicate every frame
    public void SeekIfDrifted(float position, float tolerance)
    {
        float current = Position;
        float distance = _loop != PlaybackLoopMode.Once && HasLength
            ? WrappedDistance(current, PlaybackLoop.Wrap(position, _length, _loop), _length)
            : System.Math.Abs(current - position);
        if (!float.IsFinite(current) || distance > tolerance)
            Seek(position);
    }

    private static float WrappedDistance(float a, float b, float length)
    {
        float direct = System.Math.Abs(a - b);
        return System.Math.Min(direct, length - direct);
    }

    // STATE

    private void InternalSetState(
        bool? playing = null,
        PlaybackLoopMode? loop = null,
        double? anchor = null,
        float? anchorPosition = null,
        float? speed = null,
        bool sync = true,
        bool change = true)
    {
        if (!BeginModification(throwOnError: false))
            return;

        _playing = playing ?? _playing;
        _loop = loop ?? _loop;
        _anchor = anchor ?? _anchor;
        _anchorPosition = anchorPosition ?? _anchorPosition;
        _speed = speed ?? _speed;

        if (sync)
            InvalidateSyncElement();

        if (change)
        {
            BlockModification();
            PlaybackChanged();
            UnblockModification();
        }

        EndModification();
    }

    private void PlaybackChanged()
    {
        WasChanged = true;
        try
        {
            OnPlaybackChange?.Invoke(this);
        }
        catch (Exception ex)
        {
            Logging.Logger.Error($"SyncPlayback: playback change handler threw: {ex}");
        }
    }

    // ENCODING

    protected override void InternalEncodeFull(BinaryWriter writer, BinaryMessageBatch outboundMessage)
    {
        writer.Write(_playing);
        writer.Write((byte)_loop);
        writer.Write(_anchor);
        writer.Write(_anchorPosition);
        writer.Write(_speed);
    }

    protected override void InternalDecodeFull(BinaryReader reader, BinaryMessageBatch inboundMessage)
    {
        bool playing = reader.ReadBoolean();
        var loop = (PlaybackLoopMode)reader.ReadByte();
        double anchor = reader.ReadDouble();
        float anchorPosition = reader.ReadSingle();
        float speed = reader.ReadSingle();

        if (loop > PlaybackLoopMode.PingPong)
            loop = PlaybackLoopMode.Once;

        // anchor crosses raw in session-clock seconds, re-basing here would apply the offset a second time
        InternalSetState(playing, loop, anchor, anchorPosition, speed, sync: false);
    }

    protected override void InternalEncodeDelta(BinaryWriter writer, BinaryMessageBatch outboundMessage)
        => InternalEncodeFull(writer, outboundMessage);

    protected override void InternalDecodeDelta(BinaryReader reader, BinaryMessageBatch inboundMessage)
        => InternalDecodeFull(reader, inboundMessage);

    protected override void InternalClearDirty()
    {
    }

    // PERSISTENCE
    // POSITION is saved, never the anchor. a restored anchor replays however long the world sat on disk -xlinka

    public override DataTreeNode Save(SaveControl control)
    {
        var dictionary = new DataTreeDictionary();
        dictionary.Add("Playing", _playing);
        dictionary.Add("Loop", _loop.ToString());
        // wrapped where theres a range, a clip looping for an hour saves a small number not one out of float
        dictionary.Add("Position", HasLength ? Position : RawPosition);
        dictionary.Add("Speed", _speed);
        return dictionary;
    }

    public override void Load(DataTreeNode node, LoadControl control)
    {
        if (node is not DataTreeDictionary dictionary)
            return;

        bool playing = dictionary.ExtractOrDefault("Playing", false);
        float position = dictionary.ExtractOrDefault("Position", 0f);
        float speed = dictionary.ExtractOrDefault("Speed", 1f);
        var loop = ParseLoopMode(dictionary.TryGetNode("Loop"), PlaybackLoopMode.Once);

        SetLoadedState(playing, loop, position, speed);
    }

    // also used by workers migrating an older save shape onto this member
    public void SetLoadedState(bool playing, PlaybackLoopMode loop, float position, float speed)
    {
        InternalSetState(
            playing,
            loop,
            NowSeconds,
            float.IsFinite(position) ? position : 0f,
            float.IsFinite(speed) ? speed : 1f,
            sync: LoadReplicates,
            change: false);
    }

    // enums persist as NAME, an unknown one is a build without that mode not corrupt data. fall back dont throw
    public static PlaybackLoopMode ParseLoopMode(DataTreeNode? node, PlaybackLoopMode fallback)
    {
        if (node is not DataTreeValue { IsNull: false } value)
            return fallback;
        string? name = value.Extract<string>();
        if (string.IsNullOrEmpty(name))
            return fallback;
        return Enum.TryParse<PlaybackLoopMode>(name, out var parsed) ? parsed : fallback;
    }

    // five plain values, no sync member, so the duplication walk cant reach them and a copy comes out stopped at zero
    public void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild)
    {
        if (source is not SyncPlayback other || ReferenceEquals(other, this))
            return;
        _length = other._length;
        InternalSetState(other._playing, other._loop, other._anchor, other._anchorPosition, other._speed);
    }

    public override void Dispose()
    {
        OnPlaybackChange = null;
        base.Dispose();
    }

    public override string ToString()
        => $"{(_playing ? "playing" : "paused")} {Position:0.###}s x{_speed:0.##} {_loop}";
}
