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

// SourceId identifies one connection, not a reusable device slot. Drivers publish once per input pass.
public readonly record struct PeripheralSample(long SourceId, string Name, string Guid, PeripheralKind Kind,
    float[] Axes, byte[] Buttons, byte[] Hats);

public sealed class PeripheralState
{
    public int Id { get; }
    public long SourceId { get; }
    public string Name { get; }
    public string Guid { get; }
    public PeripheralKind Kind { get; }
    public bool Connected { get; }
    public int AxisCount => _axes.Length;
    public int ButtonCount => _buttons.Length;
    public int HatCount => _hats.Length;

    private readonly float[] _axes;
    private readonly byte[] _buttons, _hats;
    private readonly bool[] _pressed, _released;

    internal PeripheralState(int id, in PeripheralSample sample, PeripheralState? previous, bool connected = true)
    {
        Id = id;
        SourceId = sample.SourceId;
        Name = sample.Name ?? string.Empty;
        Guid = sample.Guid ?? string.Empty;
        Kind = sample.Kind;
        Connected = connected;
        _axes = (float[])(sample.Axes ?? Array.Empty<float>()).Clone();
        _buttons = (byte[])(sample.Buttons ?? Array.Empty<byte>()).Clone();
        _hats = (byte[])(sample.Hats ?? Array.Empty<byte>()).Clone();
        _pressed = new bool[_buttons.Length];
        _released = new bool[_buttons.Length];
        for (int i = 0; i < _axes.Length; i++)
            _axes[i] = float.IsFinite(_axes[i]) ? System.Math.Clamp(_axes[i], -1f, 1f) : 0f;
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

    internal PeripheralState Disconnect() => new(Id,
        new PeripheralSample(SourceId, Name, Guid, Kind, new float[AxisCount], new byte[ButtonCount], new byte[HatCount]), this, false);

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

// No action-map bindings: these devices are available to creator graphs only.
public sealed class PeripheralInput
{
    public bool Supported { get; set; }
    private int _nextId;
    private readonly Dictionary<long, int> _idsBySource = new();
    private volatile Dictionary<int, PeripheralState> _states = new();

    public int[] DeviceIds => _states.Values.Where(s => s.Connected).Select(s => s.Id).OrderBy(id => id).ToArray();
    public PeripheralState? Get(int id) => _states.TryGetValue(id, out var state) ? state : null;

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
