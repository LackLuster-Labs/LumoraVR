// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input.Vehicles;

namespace Lumora.Core.Input.Worn;

// everything worn, held or plugged in. reads all the time since silent seconds count from the last steady read
// and allocates nothing while nothing changes - xlinka
public sealed class WornDevices
{
    private const float ReadEvery = 0.25f;

    // ms, a device that stops tracking reads Silent for this long and only then Off
    private const long ForgetSilence = 10 * 60 * 1000;

    public const float MovingFast = 0.9f;

    // direction flips that count as a shake, and how many more than the runner up it needs
    private const float Shaking = 2f;
    private const float ShakeAhead = 1f;

    private readonly InputInterface _input;
    private readonly Dictionary<string, WornDevice> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackerMotion> _motions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TrackerMapping> _stored = new(StringComparer.Ordinal);
    private readonly List<TrackerMapping> _known = new();

    // went off with nothing stored for them, kept out of All until they track again
    private readonly List<ITracker> _left = new();
    private WornDevice[] _all = Array.Empty<WornDevice>();
    private float _wait;
    private float _watched;

    private int _seenDevices = -1;
    private long _seenGeneration = -1;
    private long _seenModels = -1;
    private int _seenVehicles = -1;
    private bool _seenVR;
    private bool _seenPad;
    private string? _seenPadName, _seenHeadset, _seenRuntime, _seenLeft, _seenRight, _seenLanguage;

    internal WornDevices(InputInterface input) => _input = input;

    public IReadOnlyList<WornDevice> All => _all;

    // bumps on state, battery or silence changes too, ListVersion only when the list itself is rebuilt
    public int Version { get; private set; }

    public int ListVersion { get; private set; }

    public WornDevice? Find(string? key) => key != null && _byKey.TryGetValue(key, out var device) ? device : null;

    // motion and shakes only get worked out for a second after this, so call it a few times a second while its on show
    public void Watch() => _watched = 1f;

    public void ListenForShake()
    {
        Shaken = null;
        foreach (var motion in _motions.Values)
            motion.ForgetFlips();
    }

    // key of the one tracker shaken clearly harder than all the rest, null while there is none
    public string? Shaken { get; private set; }

    internal void Step(float delta)
    {
        if (_watched > 0f)
        {
            _watched -= delta;
            if (_watched > 0f)
                StepMotion(delta);
            else
                StopMotion();
        }
        _wait -= delta;
        if (_wait > 0f)
            return;
        _wait = ReadEvery;
        Read(Environment.TickCount64);
    }

    public void ReadNow() => Read(Environment.TickCount64);

    private void Read(long now)
    {
        if (Changed() | CameBack())
            Rebuild(now);
        bool seen = false, gone = false;
        foreach (var device in _all)
        {
            bool wasOn = device.SteadyAt >= 0;
            seen |= Refresh(device, now);
            if (!wasOn || device.State != WornState.Off || device.Stored || device.Tracker is not { } tracker)
                continue;
            _left.Add(tracker);
            gone = true;
        }
        if (gone)
            Rebuild(now);
        else if (seen)
            Version++;
    }

    private static bool Live(ITracker? tracker) => tracker is { IsDeviceActive: true, IsTracking: true };

    private bool CameBack()
    {
        bool any = false;
        for (int i = _left.Count - 1; i >= 0; i--)
        {
            if (!Live(_left[i]))
                continue;
            _left.RemoveAt(i);
            any = true;
        }
        return any;
    }

    private bool Changed()
    {
        bool vr = _input.IsVRActive;
        var pad = _input.Gamepad;
        var head = _input.HeadDevice;
        bool changed = _seenDevices != _input.InputDeviceCount
            || _seenGeneration != TrackerMappingStore.Generation
            || _seenModels != TrackerSupply.ModelsVersion
            || _seenVehicles != VehicleVersion
            || _seenVR != vr
            || _seenPad != (pad?.IsConnected == true)
            || !ReferenceEquals(_seenPadName, pad?.DeviceName)
            || !ReferenceEquals(_seenHeadset, head?.DeviceName)
            || !ReferenceEquals(_seenRuntime, head?.RuntimeName)
            || !ReferenceEquals(_seenLeft, _input.LeftController?.Profile)
            || !ReferenceEquals(_seenRight, _input.RightController?.Profile)
            || !ReferenceEquals(_seenLanguage, Localization.LocaleManager.CurrentLocale);
        if (!changed)
            return false;
        _seenDevices = _input.InputDeviceCount;
        _seenModels = TrackerSupply.ModelsVersion;
        _seenVehicles = VehicleVersion;
        _seenVR = vr;
        _seenPad = pad?.IsConnected == true;
        _seenPadName = pad?.DeviceName;
        _seenHeadset = head?.DeviceName;
        _seenRuntime = head?.RuntimeName;
        _seenLeft = _input.LeftController?.Profile;
        _seenRight = _input.RightController?.Profile;
        _seenLanguage = Localization.LocaleManager.CurrentLocale;
        return true;
    }

    private int VehicleVersion => _input.Actions?.Vehicles?.Devices.Version ?? 0;

    private void Rebuild(long now)
    {
        long generation = TrackerMappingStore.Generation;
        if (generation != _seenGeneration)
        {
            _seenGeneration = generation;
            _known.Clear();
            _stored.Clear();
            TrackerMappingStore.GetKnown(_known);
            foreach (var mapping in _known)
                _stored[mapping.UniqueID] = mapping;
        }

        var list = new List<WornDevice>();
        string runtime = WornNames.Runtime(_input.HeadDevice?.RuntimeName);
        if (_input.IsVRActive)
        {
            Add(list, "headset", WornKind.Headset, WornNames.Headset(_input.HeadDevice?.DeviceName), runtime);
            AddHand(list, "left", WornKind.LeftController, _input.LeftController, runtime);
            AddHand(list, "right", WornKind.RightController, _input.RightController, runtime);
        }
        AddTrackers(list, runtime);
        if (_input.Gamepad is { IsConnected: true } pad)
            Add(list, "gamepad", WornKind.Gamepad, pad.DeviceName, string.Empty);
        if (_input.Actions?.Vehicles is { } vehicles)
        {
            foreach (var gear in vehicles.Devices.All)
                Add(list, gear.Key, WornKind.Vehicle, gear.Name, string.Empty);
        }

        bool same = list.Count == _all.Length;
        for (int i = 0; same && i < list.Count; i++)
            same = ReferenceEquals(list[i], _all[i]);
        if (!same)
        {
            _all = list.ToArray();
            _byKey.Clear();
            foreach (var device in _all)
                _byKey[device.Key] = device;
            ListVersion++;
        }
        Version++;
    }

    private WornDevice Add(List<WornDevice> list, string key, WornKind kind, string name, string source)
    {
        if (!_byKey.TryGetValue(key, out var device) || device.Kind != kind)
            device = new WornDevice { Key = key, Kind = kind };
        device.Name = device.Model = name;
        device.Source = source;
        device.Version++;
        list.Add(device);
        return device;
    }

    private void AddHand(List<WornDevice> list, string key, WornKind kind, VRController? controller, string runtime)
        => Add(list, key, kind, ControllerNames.Of(controller?.Profile), runtime).BareHand = controller?.Profile.Contains("hand_interaction", StringComparison.Ordinal) == true;

    private void AddTrackers(List<WornDevice> list, string runtime)
    {
        var rows = new List<(int Order, string Id, ITracker? Tracker)>();
        var there = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _input.InputDeviceCount; i++)
        {
            if (_input.GetDevice(i) is ITracker tracker && !string.IsNullOrEmpty(tracker.UniqueID) && there.Add(tracker.UniqueID))
                rows.Add((OrderOf(tracker.UniqueID, tracker.SuggestedRole), tracker.UniqueID, tracker));
        }
        foreach (var mapping in _known)
        {
            if (there.Add(mapping.UniqueID))
                rows.Add((OrderOf(mapping.UniqueID, mapping.CalibratedRole), mapping.UniqueID, null));
        }
        rows.Sort(static (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : string.CompareOrdinal(a.Id, b.Id));

        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        var made = new List<WornDevice>(rows.Count);
        foreach (var (_, id, tracker) in rows)
        {
            bool stored = _stored.TryGetValue(id, out var mapping);
            string key = tracker?.PublicID is { Length: > 0 } known ? known : TrackerIdentity.PublicIdFor(id);
            if (tracker != null)
            {
                // forgetting a tracker drops it from the list when its off, one thats on just shows up as new
                if (stored)
                    _left.Remove(tracker);
                else if (_byKey.TryGetValue(key, out var before) && before.Stored && !Live(tracker) && !_left.Contains(tracker))
                    _left.Add(tracker);
                if (!stored && _left.Contains(tracker))
                    continue;
            }
            var family = TrackerFamilies.Of(id);
            string told = tracker?.Model is { Length: > 0 } own ? own : TrackerSupply.ModelOf(id);
            if (told.Length == 0 && stored)
                told = mapping.Model ?? string.Empty;
            string model = WornNames.TrackerModel(family, told);
            var device = Add(list, key, WornKind.Tracker, model, family switch
            {
                TrackerFamily.SlimeVR => "SlimeVR",
                TrackerFamily.Pico => "Pico",
                _ => runtime,
            });
            device.Number = made.Count + 1;
            device.UniqueId = id;
            device.Told = told;
            device.Tracker = tracker;
            device.Stored = stored;
            device.Family = family;
            device.Role = tracker?.SuggestedRole ?? mapping.CalibratedRole;
            device.GivenName = stored ? mapping.CustomName ?? string.Empty : string.Empty;
            device.SwitchedOff = stored && mapping.SwitchedOff;
            device.LeftOut = stored && mapping.IsValid && !mapping.Enabled;
            device.Place = stored && mapping.Enabled && TrackerRoles.IsMappable(mapping.Node) ? mapping.Node : BodyNode.NONE;
            device.NeedsCalibration = stored && mapping.NeedsCalibration && device.Place != BodyNode.NONE;
            device.CalibratedAt = stored && mapping.HasFit && mapping.CalibratedUtcTicks > 0 && mapping.CalibratedUtcTicks < DateTime.MaxValue.Ticks
                ? new DateTime(mapping.CalibratedUtcTicks, DateTimeKind.Utc)
                : null;
            count[model] = count.GetValueOrDefault(model) + 1;
            made.Add(device);
        }
        foreach (var device in made)
        {
            device.Name = device.GivenName.Length > 0 ? device.GivenName
                : count[device.Model] > 1 ? device.Model + " " + device.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : device.Model;
        }
    }

    // SlimeVR trackers go by the number in the id, the rest by role head down, so a tracker keeps its number between runs
    private static int OrderOf(string id, TrackerRole role)
    {
        var family = TrackerFamilies.Of(id);
        int place = family == TrackerFamily.SlimeVR && int.TryParse(id.AsSpan(TrackerFamilies.SlimeVrPrefix.Length), out int index)
            ? index
            : role == TrackerRole.None ? 999 : (int)role;
        return (int)family * 1000 + place;
    }

    private bool Refresh(WornDevice device, long now)
    {
        bool live;
        bool listening = true;
        BatteryState battery;
        switch (device.Kind)
        {
            case WornKind.Headset:
                live = _input.HeadDevice?.IsTracked == true;
                battery = _input.HeadDevice?.Battery ?? BatteryState.Unknown;
                break;
            case WornKind.LeftController:
            case WornKind.RightController:
                var controller = device.Kind == WornKind.LeftController ? _input.LeftController : _input.RightController;
                live = controller is { IsDeviceActive: true, IsTracked: true };
                battery = controller?.Battery ?? BatteryState.Unknown;
                break;
            case WornKind.Tracker:
                live = Live(device.Tracker);
                battery = device.Tracker?.Battery ?? BatteryState.Unknown;
                listening = device.Tracker != null && Listening(device.Family);
                break;
            case WornKind.Gamepad:
                live = true;
                battery = _input.Gamepad?.Battery ?? BatteryState.Unknown;
                break;
            default:
                live = true;
                battery = BatteryState.Unknown;
                break;
        }

        WornState state;
        int silent = -1;
        if (live)
        {
            device.SteadyAt = now;
            state = WornState.Steady;
        }
        else if (listening && device.SteadyAt >= 0 && now - device.SteadyAt < ForgetSilence)
        {
            state = WornState.Silent;
            silent = (int)((now - device.SteadyAt) / 1000);
            battery = BatteryState.Unknown;
        }
        else
        {
            device.SteadyAt = -1;
            state = WornState.Off;
            battery = BatteryState.Unknown;
        }

        if (state == device.State && silent == device.SilentSeconds && battery.LooksLike(device.Battery))
            return false;
        device.State = state;
        device.SilentSeconds = silent;
        device.Battery = battery;
        device.Version++;
        return true;
    }

    private bool Listening(TrackerFamily family) => _input.IsVRActive && family switch
    {
        TrackerFamily.SlimeVR => EngineSettings.SlimeVrTrackingEnabled,
        TrackerFamily.Pico => EngineSettings.PicoMotionTrackingEnabled,
        _ => true,
    };

    private void StopMotion()
    {
        _motions.Clear();
        Shaken = null;
        foreach (var device in _all)
            device.Motion = 0f;
    }

    private void StepMotion(float delta)
    {
        WornDevice? first = null;
        float most = 0f, second = 0f;
        foreach (var device in _all)
        {
            if (device.Kind != WornKind.Tracker || device.Tracker == null)
                continue;
            if (!_motions.TryGetValue(device.Key, out var motion))
                _motions[device.Key] = motion = new TrackerMotion();
            motion.Step(device.Tracker, delta);
            device.Motion = motion.Speed;
            if (motion.Flips > most)
            {
                second = most;
                most = motion.Flips;
                first = device;
            }
            else if (motion.Flips > second)
            {
                second = motion.Flips;
            }
        }
        Shaken = most >= Shaking && most >= second + ShakeAhead ? first!.Key : null;
    }
}
