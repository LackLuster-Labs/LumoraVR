// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Input.Vehicles;

// keyed so a device is found again after a replug. hardware gives a model, sometimes a serial and never a port,
// so two of one model without a serial are numbered in the order they turned up - xlinka
public sealed class VehicleDevices
{
    private readonly PeripheralInput _input;
    private readonly List<VehicleDevice> _devices = new();
    private readonly Dictionary<string, VehicleDevice> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<int, VehicleDevice> _byId = new();

    // the number of each connection among devices of the same model, freed when it is unplugged
    private readonly Dictionary<int, (string Model, int Place)> _places = new();
    private readonly List<int> _gone = new();

    public IReadOnlyList<VehicleDevice> All => _devices;
    public bool Any => _devices.Count > 0;
    public bool Supported => _input.Supported;

    public int Version { get; private set; }

    internal VehicleDevices(PeripheralInput input) => _input = input;

    public VehicleDevice? Find(string? key) => key != null && _byKey.TryGetValue(key, out var device) ? device : null;

    internal PeripheralState? StateOf(string key) => _byKey.TryGetValue(key, out var device) ? device.State : null;

    // once per input pass, after the drivers published
    internal void Step()
    {
        bool changed = false;
        int known = 0;
        foreach (var state in _input.States)
        {
            if (!state.Connected || VehicleHardware.IsPad(state.Kind, state.Name, state.Guid))
                continue;
            if (_byId.TryGetValue(state.Id, out var device))
            {
                device.State = state;
                known++;
                continue;
            }
            changed = true;
        }
        if (!changed && known == _devices.Count)
            return;
        Rebuild();
    }

    private void Rebuild()
    {
        var live = new List<PeripheralState>();
        foreach (var state in _input.States)
        {
            if (state.Connected && !VehicleHardware.IsPad(state.Kind, state.Name, state.Guid))
                live.Add(state);
        }
        live.Sort((a, b) => a.Id.CompareTo(b.Id));

        _gone.Clear();
        foreach (int id in _places.Keys)
        {
            if (!live.Exists(state => state.Id == id))
                _gone.Add(id);
        }
        foreach (int id in _gone)
            _places.Remove(id);

        _devices.Clear();
        _byKey.Clear();
        _byId.Clear();
        foreach (var state in live)
        {
            if (!_places.TryGetValue(state.Id, out var place))
            {
                string model = ModelOf(state);
                place = (model, FreePlace(model));
                _places.Add(state.Id, place);
            }
            string name = string.IsNullOrWhiteSpace(state.Name) ? "?" : state.Name.Trim();
            var device = new VehicleDevice(KeyOf(place.Model, place.Place), name,
                VehicleHardware.KindOf(state.Kind, name, state.AxisCount, state.ButtonCount, state.HatCount), state);
            foreach (var other in _devices)
            {
                if (_places[other.State.Id].Model != place.Model)
                    continue;
                device.Twin ??= other;
                other.Twin ??= device;
            }
            _devices.Add(device);
            _byKey[device.Key] = device;
            _byId[state.Id] = device;
        }
        Version++;
    }

    private int FreePlace(string model)
    {
        for (int place = 1; ; place++)
        {
            bool taken = false;
            foreach (var held in _places.Values)
                taken |= held.Place == place && held.Model == model;
            if (!taken)
                return place;
        }
    }

    private static string KeyOf(string model, int place) => model + "#" + place.ToString(CultureInfo.InvariantCulture);

    private static string ModelOf(PeripheralState state)
    {
        string model = Plain(state.Guid.Length > 0 ? state.Guid : state.Name);
        return state.Serial.Length > 0 ? model + "!" + Plain(state.Serial) : model;
    }

    // / and : split a saved control id and # comes before the number, so a name cant have any of them
    private static string Plain(string text) => text.Replace('/', '_').Replace(':', '_').Replace('#', '_');
}
