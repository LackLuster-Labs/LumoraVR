// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// what is there right now comes from InputInterface.Worn, changes to a tracker go through TrackerPlaces
public sealed partial class SettingsScreen
{
    private const string TrackersPath = "devices.trackers";
    private const string FacePath = "devices.face";
    private const string KindDevicesBoard = "devicesboard";
    private const string KindTrackerBoard = "trackerboard";

    private const float WhichSeconds = 15f;
    private const float FoundSeconds = 5f;
    private const float SureSeconds = 4f;
    private const float NoteSeconds = 12f;

    private readonly Dictionary<string, (string Words, float Left)> _trackerNotes = new(StringComparer.Ordinal);
    private readonly List<string> _staleNotes = new();
    private string? _openTracker;
    private string? _foundTracker;
    private string? _sureTracker;
    private float _whichLeft, _foundLeft, _sureLeft;
    private int _wornList = -1;
    private string _devicesPage = string.Empty;

    private static WornDevices? Worn => Engine.Current?.InputInterface?.Worn;

    private void BuildDevices()
    {
        Describe(DevicesPath, "Settings.Devices.Blurb".AsLocale("Everything you are wearing and whether it works"));
        _entries.Add(DevicesPath, new ListingCustom("devicesboard", KindDevicesBoard, "Settings.Devices.Board".AsLocale("Connected devices"))
        {
            DetailText = "Settings.Devices.Board.Hint".AsLocale("Headset, controllers, trackers and gamepads with their battery"),
        });
        Cards(DevicesPath);
        AddPage(DevicesPath, TrackersPath, "location", "Settings.Devices.Trackers".AsLocale("Body Trackers"),
            "Settings.Devices.Trackers.Blurb".AsLocale("Give every tracker its place, then calibrate once"),
            "Settings.Devices.Trackers.Card".AsLocale("Place, name, calibrate, smoothing"));
        AddPage(DevicesPath, FacePath, "eye", "Settings.Devices.Face".AsLocale("Face & Eyes"),
            "Settings.Devices.Face.Blurb".AsLocale("Switch on what you have, its port is inside"),
            "Settings.Devices.Face.Card".AsLocale("Eye and face trackers, with a live preview"));
        BuildBodyTracking(TrackersPath);
        BuildTrackerSmoothing(TrackersPath);
        BuildFaceTracking(FacePath);
    }

    private void MapDeviceRows(ListingTemplateMapper mapper)
    {
        mapper.MapKind(KindDevicesBoard, new DevicesBoardTemplate(_fonts, _rowFit, Icon, ShowTracker));
        mapper.MapKind(KindTrackerBoard, new TrackerBoardTemplate(_fonts, _rowFit, Icon, this));
        mapper.MapKind(KindEyePreview, new FacePreviewTemplate(_fonts, _rowFit, Icon));
    }

    // machine-local, used for every body this machine solves. steadier tracked parts for a little lag
    private void BuildTrackerSmoothing(string path)
    {
        Header(path, "Trackers", "Settings.Movement.Section.TrackerSmoothing".AsLocale("Tracker Smoothing"));
        Func<float, string> steadied = v => v <= 0.001f ? "Settings.Movement.TrackerSmoothing.Off".AsLocale("Off").Resolve() : $"{v:0.00}";
        Slider(path, "smoothhands", "Settings.Movement.TrackerSmoothing.Hands".AsLocale("Hands"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingHands, v => EngineSettings.TrackerSmoothingHands = v, steadied);
        Slider(path, "smoothhips", "Settings.Movement.TrackerSmoothing.Hips".AsLocale("Hips"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingHips, v => EngineSettings.TrackerSmoothingHips = v, steadied);
        Slider(path, "smoothfeet", "Settings.Movement.TrackerSmoothing.Feet".AsLocale("Feet"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingFeet, v => EngineSettings.TrackerSmoothingFeet = v, steadied);
        Slider(path, "smoothother", "Settings.Movement.TrackerSmoothing.Other".AsLocale("Chest, Elbows and Knees"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingOther, v => EngineSettings.TrackerSmoothingOther = v, steadied);
    }

    private void RefreshDevices(float delta)
    {
        bool here = _activeCategory.StartsWith(DevicesPath, StringComparison.Ordinal);
        if (here || _trackerCalibrationWorld != null)
            RefreshBodyTracking(force: _devicesPage != _activeCategory);
        _devicesPage = _activeCategory;
        if (!here || Worn is not { } worn)
            return;
        RefreshSources();
        if (worn.ListVersion != _wornList)
        {
            _wornList = worn.ListVersion;
            _rowFit.MarkStale();
        }
        if (_whichLeft > 0f)
        {
            _whichLeft -= delta;
            if (worn.Shaken is { } shaken)
            {
                _whichLeft = 0f;
                _foundTracker = shaken;
                _foundLeft = FoundSeconds;
                Note(shaken, "Settings.Devices.Which.This".AsLocale("This is the one you shook").Resolve());
            }
            if (_whichLeft <= 0f)
                TrackerBoardVersion++;
        }
        if (_foundLeft > 0f && (_foundLeft -= delta) <= 0f)
        {
            _foundTracker = null;
            TrackerBoardVersion++;
        }
        if (_sureLeft > 0f && (_sureLeft -= delta) <= 0f)
        {
            _sureTracker = null;
            TrackerBoardVersion++;
        }
        AgeNotes(delta);
    }

    private void AgeNotes(float delta)
    {
        if (_trackerNotes.Count == 0)
            return;
        _staleNotes.Clear();
        _staleNotes.AddRange(_trackerNotes.Keys);
        foreach (string key in _staleNotes)
        {
            var (words, left) = _trackerNotes[key];
            if (left > delta)
            {
                _trackerNotes[key] = (words, left - delta);
                continue;
            }
            _trackerNotes.Remove(key);
            TrackerBoardVersion++;
        }
    }

    internal string? OpenedTracker => _openTracker;

    // goes up when the rows have to redraw for something the devices dont report, a note or an opened row
    internal int TrackerBoardVersion { get; private set; }

    internal bool AskingWhich => _whichLeft > 0f;

    internal bool SureToForget(string key) => _sureTracker == key;

    internal string TrackerNote(string key) => _trackerNotes.TryGetValue(key, out var note) ? note.Words : string.Empty;

    // one at a time, the pointed one first, then the one just shaken, then the fastest moving
    internal string? LitTracker(string? pointed)
    {
        if (pointed != null)
            return pointed;
        if (_foundTracker != null)
            return _foundTracker;
        WornDevice? most = null;
        if (Worn is { } worn)
        {
            var all = worn.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Motion >= WornDevices.MovingFast && all[i].Motion > (most?.Motion ?? 0f))
                    most = all[i];
            }
        }
        return most?.Key;
    }

    internal void OpenTracker(string key)
    {
        _openTracker = _openTracker == key ? null : key;
        _sureTracker = null;
        TrackerBoardVersion++;
        _entryView?.HoldPlace();
        _entryView?.Refresh();
        MarkDirty();
    }

    private void ShowTracker(string key)
    {
        _openTracker = key;
        TrackerBoardVersion++;
        OpenPage(TrackersPath);
    }

    internal void AskWhichTracker()
    {
        _whichLeft = _whichLeft > 0f ? 0f : WhichSeconds;
        _foundTracker = null;
        _foundLeft = 0f;
        Worn?.ListenForShake();
        TrackerBoardVersion++;
        RefreshRows();
    }

    internal void RenameTracker(string key, string name)
    {
        if (Worn?.Find(key) is not { } device)
            return;
        TrackerPlaces.Rename(device.UniqueId, name, KeptModel(device));
        ReadDevices();
    }

    internal void SwitchTracker(string key, bool on)
    {
        if (Worn?.Find(key) is not { } device)
            return;
        TrackerPlaces.Switch(device.UniqueId, on, KeptModel(device));
        ReadDevices();
    }

    // needs a second press, the name and the calibration go with it
    internal void ForgetTracker(string key)
    {
        if (Worn?.Find(key) is not { } device)
            return;
        if (_sureTracker != key)
        {
            _sureTracker = key;
            _sureLeft = SureSeconds;
            TrackerBoardVersion++;
            RefreshRows();
            return;
        }
        _sureTracker = null;
        _openTracker = null;
        TrackerPlaces.Forget(device.UniqueId);
        ReadDevices();
        _entryView?.HoldPlace();
        _entryView?.Refresh();
    }

    internal void PickPlace(Slot from, string key)
    {
        if (_entryView == null || Worn is not { } worn || worn.Find(key) is not { } device)
            return;
        var nodes = TrackerRoles.Mappable;
        var options = new string[nodes.Length + 1];
        var details = new string[nodes.Length + 1];
        options[0] = WornWords.Nowhere.Resolve();
        details[0] = "Settings.Devices.Nowhere.Hint".AsLocale("Nothing follows it until the next calibration").Resolve();
        int picked = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            options[i + 1] = WornWords.Place(nodes[i]);
            details[i + 1] = string.Empty;
            if (device.Place == nodes[i])
                picked = i + 1;
            else if (OnPlace(worn, nodes[i]) is { } other)
                details[i + 1] = (device.Place != BodyNode.NONE
                    ? "Settings.Devices.Place.Swap".AsLocale("{0} is there, they swap", other.Name)
                    : "Settings.Devices.Place.Taken".AsLocale("{0} is there and goes nowhere", other.Name)).Resolve();
        }
        SettingsDropButton.Open(_entryView, from, new ListingDropdown("trackerplace", device.Name)
        {
            Options = options,
            OptionDetails = details,
            ListHint = "Settings.Devices.Place".AsLocale("Where does it sit?"),
            Read = () => picked,
            Write = index => MoveTracker(key, index <= 0 ? BodyNode.NONE : nodes[index - 1]),
        });
    }

    private static WornDevice? OnPlace(WornDevices worn, BodyNode node)
    {
        foreach (var device in worn.All)
        {
            if (device.Kind == WornKind.Tracker && device.Place == node)
                return device;
        }
        return null;
    }

    internal void MoveTracker(string key, BodyNode to)
    {
        if (Worn is not { } worn || worn.Find(key) is not { } device || (device.Place == to && !device.SwitchedOff))
            return;
        var other = to == BodyNode.NONE ? null : OnPlace(worn, to);
        if (ReferenceEquals(other, device))
            other = null;
        string name = device.Name, otherName = other?.Name ?? string.Empty;
        var move = TrackerPlaces.Move(device.UniqueId, to, KeptModel(device));
        if (!move.Done)
            return;
        _trackerNotes.Clear();
        ReadDevices();
        if (move.Seat == TrackerSeat.TakenOver)
            Note(key, (move.OtherPlace == BodyNode.NONE
                ? "Settings.Devices.Moved.Took".AsLocale("Took over from {0}, right if it is strapped on the same way", otherName)
                : "Settings.Devices.Moved.TakenOver".AsLocale("Swapped with {0}, right if both are strapped on the same way", otherName)).Resolve());
        else if (move.Seat == TrackerSeat.Fitted)
            Note(key, "Settings.Devices.Moved.Fitted".AsLocale("Moved, the last calibration still fits").Resolve());
        if (other == null)
            return;
        if (move.OtherPlace == BodyNode.NONE)
            Note(other.Key, "Settings.Devices.Moved.Gave".AsLocale("Gave its place to {0}, pick a new one", name).Resolve());
        else if (move.OtherSeat != TrackerSeat.NeedsCalibration)
            Note(other.Key, "Settings.Devices.Moved.Swapped".AsLocale("Swapped with {0}", name).Resolve());
    }

    private void Note(string key, string words)
    {
        _trackerNotes[key] = (words, NoteSeconds);
        TrackerBoardVersion++;
    }

    // the model name to keep for when its off, only worth it when the hardware reported it itself
    private static string? KeptModel(WornDevice device)
        => device.Family is TrackerFamily.Runtime or TrackerFamily.Device && device.Told.Length > 0 ? device.Told : null;

    private void ReadDevices()
    {
        Worn?.ReadNow();
        TrackerBoardVersion++;
        RefreshRows();
    }

    private void RefreshRows()
    {
        _entryView?.RefreshValues();
        MarkDirty();
    }
}
