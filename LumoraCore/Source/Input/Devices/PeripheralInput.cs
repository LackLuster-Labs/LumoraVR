// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

public enum PeripheralKind
{
    Unknown, Gamepad, Wheel, ArcadeStick, FlightStick, DancePad, Guitar, DrumKit, ArcadePad, Throttle
}

// SourceId is one connection, not a reusable device slot. drivers publish once per input pass
// Serial is the unit's own number where the hardware gives one, most dont
public readonly record struct PeripheralSample(long SourceId, string Name, string Guid, PeripheralKind Kind,
    float[] Axes, byte[] Buttons, byte[] Hats, string? Serial = null);

public sealed class PeripheralState
{
    public int Id { get; }
    public long SourceId { get; }
    public string Name { get; }
    public string Guid { get; }
    public string Serial { get; }
    public PeripheralKind Kind { get; }
    public bool Connected { get; }
    public int AxisCount => _axes.Length;
    public int ButtonCount => _buttons.Length;
    public int HatCount => _hats.Length;

    private readonly float[] _axes;
    private readonly byte[] _buttons, _hats;
    private readonly bool[] _pressed, _released;
    private readonly AxisPast[] _past;

    // some drivers report nothing for an axis until it first moves and it reads a flat 0, half way on a pedal
    // First = the first real value, Low and High = the range since it was plugged in - xlinka
    private sealed class AxisPast
    {
        public bool Reported;
        public float First, Low, High;
    }

    internal PeripheralState(int id, in PeripheralSample sample, PeripheralState? previous, bool connected = true)
    {
        Id = id;
        SourceId = sample.SourceId;
        Name = sample.Name ?? string.Empty;
        Guid = sample.Guid ?? string.Empty;
        Serial = sample.Serial ?? string.Empty;
        Kind = sample.Kind;
        Connected = connected;
        _axes = (float[])(sample.Axes ?? Array.Empty<float>()).Clone();
        _buttons = (byte[])(sample.Buttons ?? Array.Empty<byte>()).Clone();
        _hats = (byte[])(sample.Hats ?? Array.Empty<byte>()).Clone();
        _pressed = new bool[_buttons.Length];
        _released = new bool[_buttons.Length];
        for (int i = 0; i < _axes.Length; i++)
            _axes[i] = float.IsFinite(_axes[i]) ? System.Math.Clamp(_axes[i], -1f, 1f) : 0f;
        _past = previous is { Connected: true } && previous._past.Length == _axes.Length ? previous._past : NoPast(_axes.Length);
        for (int i = 0; connected && i < _axes.Length; i++)
        {
            var past = _past[i];
            if (!past.Reported)
            {
                if (_axes[i] == 0f)
                    continue;
                past.Reported = true;
                past.First = past.Low = past.High = _axes[i];
                continue;
            }
            past.Low = MathF.Min(past.Low, _axes[i]);
            past.High = MathF.Max(past.High, _axes[i]);
        }
        for (int i = 0; i < _buttons.Length; i++)
        {
            bool down = _buttons[i] != 0;
            bool wasDown = previous != null && i < previous.ButtonCount && previous._buttons[i] != 0;
            _pressed[i] = down && !wasDown;
            _released[i] = !down && wasDown;
        }
        for (int i = 0; i < _hats.Length; i++)
            _hats[i] &= 15;
    }

    private static AxisPast[] NoPast(int count)
    {
        var past = new AxisPast[count];
        for (int i = 0; i < count; i++)
            past[i] = new AxisPast();
        return past;
    }

    internal PeripheralState Disconnect() => new(Id,
        new PeripheralSample(SourceId, Name, Guid, Kind, new float[AxisCount], new byte[ButtonCount], new byte[HatCount], Serial), this, false);

    // false while the hardware hasn't said where this axis is yet
    public bool AxisReported(int index) => Connected && (uint)index < (uint)AxisCount && _past[index].Reported;

    // the first reported value, an untouched pedal sits at one end
    public float AxisFirst(int index) => AxisReported(index) ? _past[index].First : 0f;

    // range covered since it was plugged in, 0 to 2
    public float AxisTravel(int index) => AxisReported(index) ? _past[index].High - _past[index].Low : 0f;

    public bool TryAxis(int index, out float value)
    {
        bool valid = Connected && (uint)index < (uint)AxisCount;
        value = valid ? _axes[index] : 0f;
        return valid;
    }

    public bool TryButton(int index, out bool held, out bool pressed, out bool released)
    {
        bool exists = (uint)index < (uint)ButtonCount;
        held = exists && Connected && _buttons[index] != 0;
        pressed = exists && Connected && _pressed[index];
        // Keep the release for one pass on disconnect so a held switch cannot stay latched in a graph.
        released = exists && _released[index];
        return Connected && exists;
    }

    public bool TryHat(int index, out float2 direction, out int mask)
    {
        bool valid = Connected && (uint)index < (uint)HatCount;
        mask = valid ? _hats[index] : 0;
        direction = new float2(((mask & 2) != 0 ? 1 : 0) - ((mask & 8) != 0 ? 1 : 0),
            ((mask & 1) != 0 ? 1 : 0) - ((mask & 4) != 0 ? 1 : 0));
        return valid;
    }
}

public sealed class PeripheralInput
{
    public bool Supported { get; set; }
    private int _nextId;
    private readonly Dictionary<long, int> _idsBySource = new();
    private volatile Dictionary<int, PeripheralState> _states = new();

    public int[] DeviceIds => _states.Values.Where(s => s.Connected).Select(s => s.Id).OrderBy(id => id).ToArray();
    public PeripheralState? Get(int id) => _states.TryGetValue(id, out var state) ? state : null;
    internal Dictionary<int, PeripheralState>.ValueCollection States => _states.Values;

    public int Find(string? name, string? guid, int index = 0)
    {
        if (index < 0) return -1;
        var states = _states;
        foreach (var state in states.Values.OrderBy(s => s.Id))
        {
            if (!state.Connected || (!string.IsNullOrEmpty(name) && !state.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrEmpty(guid) && !string.Equals(state.Guid, guid, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (index-- == 0) return state.Id;
        }
        return -1;
    }

    public void Publish(IEnumerable<PeripheralSample> samples)
    {
        var previous = _states;
        var next = new Dictionary<int, PeripheralState>();
        var sources = new HashSet<long>();
        foreach (var sample in samples)
        {
            if (!sources.Add(sample.SourceId)) continue;
            if (!_idsBySource.TryGetValue(sample.SourceId, out int id))
                _idsBySource.Add(sample.SourceId, id = checked(_nextId++));
            previous.TryGetValue(id, out var old);
            next.Add(id, new PeripheralState(id, sample, old));
        }
        foreach (var old in previous.Values)
        {
            if (old.Connected && !next.ContainsKey(old.Id))
                next.Add(old.Id, old.Disconnect());
        }
        _states = next;
    }

    public void Clear()
    {
        _states = new();
        _idsBySource.Clear();
        Supported = false;
    }
}
