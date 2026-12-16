// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Lumora.Core.Math;

namespace Lumora.Core.Input;

// keyed on the RAW UniqueID on purpose, local settings store only, never leaves the machine
// anything replicated or shared keys on PublicID -xlinka
public struct TrackerMapping
{
    public string UniqueID;
    public BodyNode Node;

    // tracking-space units, bodyNodePose = trackerPose * offset, CHILD transform under the device slot
    // only calibration writes this
    public float3 PositionOffset;
    public floatQ RotationOffset;

    public bool Enabled;
    public string? CustomName;

    // runtime's suggested role at calibration time, diagnostic only
    // a later session giving the same serial another role is a warning, never a reason to move the mapping
    public TrackerRole CalibratedRole;
    public long CalibratedUtcTicks;

    // where the tracker sat against the calibration T-pose, user root units in the bodys own frame, see TrackerFit
    // lets another avatar work out its own offsets without a new calibration
    public bool HasFit;
    public float3 FitPosition;
    public floatQ FitRotation;

    // the place was picked by hand. the next calibration keeps it as long as the tracker can be there
    public bool Placed;

    // SwitchedOff is set by the user and calibration leaves it alone. Enabled is set by calibration, off for a
    // tracker that lined up with nothing
    public bool SwitchedOff;

    // placed by hand where it was never calibrated, moves nothing until the next calibration
    public bool NeedsCalibration;

    // model like VIVE Tracker, saved so it has a name while it is off. never anything unique to one device
    public string? Model;

    public bool IsValid => !string.IsNullOrEmpty(UniqueID) && Node != BodyNode.NONE;

    public bool On => Enabled && !SwitchedOff;

    public bool Drives => On && !NeedsCalibration && IsValid && TrackerRoles.IsMappable(Node);

    public static TrackerMapping Default(string uniqueId, BodyNode node) => new()
    {
        UniqueID = uniqueId,
        Node = node,
        PositionOffset = float3.Zero,
        RotationOffset = floatQ.Identity,
        Enabled = true,
        CustomName = null,
        CalibratedRole = TrackerRole.None,
        CalibratedUtcTicks = 0,
        HasFit = false,
        FitPosition = float3.Zero,
        FitRotation = floatQ.Identity,
    };

    public static TrackerMapping Unplaced(string uniqueId) => Default(uniqueId, BodyNode.NONE);
}

public interface ITrackerMappingReceiver
{
    void ApplyMapping(in TrackerMapping mapping);
    void ClearMapping();
}

public static class TrackerMappingStore
{
    private const string Root = "Input.Trackers";

    private const string KeyUniqueID = "UniqueID";
    private const string KeyNode = "Node";
    private const string KeyPositionOffset = "PositionOffset";
    private const string KeyRotationOffset = "RotationOffset";
    private const string KeyEnabled = "Enabled";
    private const string KeyName = "Name";
    private const string KeyRole = "Role";
    private const string KeyCalibratedUtc = "CalibratedUtc";
    private const string KeyFitPosition = "FitPosition";
    private const string KeyFitRotation = "FitRotation";
    private const string KeyPlaced = "Placed";
    private const string KeySwitchedOff = "SwitchedOff";
    private const string KeyNeedsCalibration = "NeedsCalibration";
    private const string KeyModel = "Model";

    // after a mapping write or enabled/name change. the device layer listens so a new calibration applies without a reconnect
    public static event Action<TrackerMapping>? Changed;

    // raw UniqueID of the removed entry
    public static event Action<string>? Removed;

    private static long _generation;

    // bumps on every write or removal, anything holding offsets worked out from the store knows to redo them
    public static long Generation => System.Threading.Interlocked.Read(ref _generation);

    public static bool Has(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return false;
        return Settings.HasValue(Key(uniqueId, KeyNode));
    }

    public static bool TryGet(string uniqueId, out TrackerMapping mapping)
    {
        mapping = default;
        if (string.IsNullOrEmpty(uniqueId))
            return false;

        string segment = Segment(uniqueId);
        if (!Settings.HasValue(Root + "." + segment + "." + KeyNode))
            return false;

        return TryRead(segment, out mapping) && mapping.IsValid;
    }

    // also finds trackers with no place on the body, for the name and the switch
    public static bool TryGetKnown(string uniqueId, out TrackerMapping mapping)
    {
        mapping = default;
        return !string.IsNullOrEmpty(uniqueId) && TryRead(Segment(uniqueId), out mapping);
    }

    public static void Set(in TrackerMapping mapping)
    {
        if (string.IsNullOrEmpty(mapping.UniqueID))
            return;

        string segment = Segment(mapping.UniqueID);
        string prefix = Root + "." + segment + ".";

        Settings.WriteValue(prefix + KeyUniqueID, mapping.UniqueID);
        Settings.WriteValue(prefix + KeyNode, mapping.Node.ToString());
        Settings.WriteValue(prefix + KeyPositionOffset, Pack(mapping.PositionOffset));
        Settings.WriteValue(prefix + KeyRotationOffset, Pack(mapping.RotationOffset));
        // older builds dont know the flags below, so Enabled is saved as off for anything that must not move the body
        Settings.WriteValue(prefix + KeyEnabled, mapping.On && !mapping.NeedsCalibration);
        WriteFlag(prefix + KeyPlaced, mapping.Placed);
        WriteFlag(prefix + KeySwitchedOff, mapping.SwitchedOff);
        WriteFlag(prefix + KeyNeedsCalibration, mapping.NeedsCalibration);
        if (string.IsNullOrEmpty(mapping.Model))
            Settings.DeleteValue(prefix + KeyModel);
        else
            Settings.WriteValue(prefix + KeyModel, mapping.Model);
        Settings.WriteValue(prefix + KeyRole, mapping.CalibratedRole.ToString());
        Settings.WriteValue(prefix + KeyCalibratedUtc, mapping.CalibratedUtcTicks);
        if (string.IsNullOrEmpty(mapping.CustomName))
            Settings.DeleteValue(prefix + KeyName);
        else
            Settings.WriteValue(prefix + KeyName, mapping.CustomName);
        if (mapping.HasFit)
        {
            Settings.WriteValue(prefix + KeyFitPosition, Pack(mapping.FitPosition));
            Settings.WriteValue(prefix + KeyFitRotation, Pack(mapping.FitRotation));
        }
        else
        {
            Settings.DeleteValue(prefix + KeyFitPosition);
            Settings.DeleteValue(prefix + KeyFitRotation);
        }

        System.Threading.Interlocked.Increment(ref _generation);
        Changed?.Invoke(mapping);
    }

    public static bool SetEnabled(string uniqueId, bool enabled)
    {
        if (!TryGet(uniqueId, out var mapping))
            return false;
        mapping.Enabled = enabled;
        Set(mapping);
        var device = FindDevice(uniqueId);
        if (device != null)
            Apply(device, mapping);
        return true;
    }

    public static bool SetCustomName(string uniqueId, string? name)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return false;
        if (!TryGetKnown(uniqueId, out var mapping))
            mapping = TrackerMapping.Unplaced(uniqueId);
        mapping.CustomName = string.IsNullOrWhiteSpace(name) ? null : name!.Trim();
        Set(mapping);
        return true;
    }

    public static bool Remove(string uniqueId)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return false;
        string segment = Segment(uniqueId);
        if (!Settings.HasValue(Root + "." + segment + "." + KeyNode))
            return false;
        Settings.ClearSettings(Root + "." + segment);
        System.Threading.Interlocked.Increment(ref _generation);
        var device = FindDevice(uniqueId);
        if (device is ITrackerMappingReceiver receiver)
            receiver.ClearMapping();
        else if (device is TrackedObject tracked)
            ClearTracked(tracked);
        Removed?.Invoke(uniqueId);
        return true;
    }

    private static void WriteFlag(string key, bool on)
    {
        if (on)
            Settings.WriteValue(key, true);
        else if (Settings.HasValue(key))
            Settings.DeleteValue(key);
    }

    // offline devices too, a change made while a puck is off must be on it when it comes back
    internal static ITracker? FindDevice(string uniqueId)
    {
        var input = Engine.Current?.InputInterface;
        if (input == null)
            return null;
        var found = new List<ITracker>(1);
        input.GetDevices(found, t => t.UniqueID == uniqueId);
        return found.Count > 0 ? found[0] : null;
    }

    // connected or not. broken entries, hand-edited file, half-written save, are skipped, not returned as a mapping to NONE
    public static void GetAll(List<TrackerMapping> into)
    {
        foreach (var segment in Settings.ListSettings(Root))
        {
            if (TryRead(segment, out var mapping) && mapping.IsValid)
                into.Add(mapping);
        }
    }

    // includes trackers with no place on the body
    public static void GetKnown(List<TrackerMapping> into)
    {
        foreach (var segment in Settings.ListSettings(Root))
        {
            if (TryRead(segment, out var mapping))
                into.Add(mapping);
        }
    }

    // doesnt raise Changed. a device layer with neither the receiver seam nor the TrackedObject setters must
    // subscribe to Changed and call TryGet on connect, or the mapping is stored but never worn -xlinka
    public static bool TryApply(ITracker tracker)
    {
        if (tracker == null)
            return false;
        if (!TryGet(tracker.UniqueID, out var mapping))
            return false;
        return Apply(tracker, mapping);
    }

    public static bool Apply(ITracker tracker, in TrackerMapping mapping)
    {
        if (tracker == null || string.IsNullOrEmpty(mapping.UniqueID))
            return false;

        if (tracker is ITrackerMappingReceiver receiver)
        {
            if (mapping.Drives)
                receiver.ApplyMapping(mapping);
            else
                receiver.ClearMapping();
            return true;
        }

        if (tracker is TrackedObject tracked)
        {
            if (mapping.Drives)
            {
                tracked.CorrespondingBodyNode = mapping.Node;
                tracked.BodyNodePositionOffset = mapping.PositionOffset;
                tracked.BodyNodeRotationOffset = mapping.RotationOffset;
            }
            else
            {
                ClearTracked(tracked);
            }
            return true;
        }

        return false;
    }

    private static void ClearTracked(TrackedObject tracked)
    {
        tracked.CorrespondingBodyNode = BodyNode.NONE;
        tracked.BodyNodePositionOffset = float3.Zero;
        tracked.BodyNodeRotationOffset = floatQ.Identity;
    }

    public static BodyNode ResolveNode(ITracker tracker)
    {
        if (tracker == null)
            return BodyNode.NONE;
        if (TryGet(tracker.UniqueID, out var mapping))
            return mapping.Drives ? mapping.Node : BodyNode.NONE;

        // no saved mapping, no mapping. the suggested role with an identity offset puts the joint on the puck, not
        // where it's strapped
        // only calibration turns a suggestion into a mapping
        return BodyNode.NONE;
    }

    private static bool TryRead(string segment, out TrackerMapping mapping)
    {
        mapping = default;
        string prefix = Root + "." + segment + ".";

        string uniqueId = Settings.ReadValue<string>(prefix + KeyUniqueID, string.Empty) ?? string.Empty;
        if (uniqueId.Length == 0)
            return false;

        string nodeText = Settings.ReadValue<string>(prefix + KeyNode, string.Empty) ?? string.Empty;
        if (!Enum.TryParse<BodyNode>(nodeText, ignoreCase: false, out var node) || node == BodyNode.END)
            return false;

        mapping.UniqueID = uniqueId;
        mapping.Node = node;
        mapping.PositionOffset = UnpackFloat3(Settings.ReadValue<string>(prefix + KeyPositionOffset, string.Empty), float3.Zero);
        mapping.RotationOffset = UnpackFloatQ(Settings.ReadValue<string>(prefix + KeyRotationOffset, string.Empty), floatQ.Identity);
        mapping.Placed = Settings.ReadValue<bool>(prefix + KeyPlaced, false);
        mapping.SwitchedOff = Settings.ReadValue<bool>(prefix + KeySwitchedOff, false);
        mapping.NeedsCalibration = Settings.ReadValue<bool>(prefix + KeyNeedsCalibration, false);
        mapping.Enabled = Settings.ReadValue<bool>(prefix + KeyEnabled, true) || mapping.SwitchedOff || mapping.NeedsCalibration;
        string model = Settings.ReadValue<string>(prefix + KeyModel, string.Empty) ?? string.Empty;
        mapping.Model = model.Length > 0 ? model : null;
        string name = Settings.ReadValue<string>(prefix + KeyName, string.Empty) ?? string.Empty;
        mapping.CustomName = name.Length > 0 ? name : null;
        string roleText = Settings.ReadValue<string>(prefix + KeyRole, string.Empty) ?? string.Empty;
        mapping.CalibratedRole = Enum.TryParse<TrackerRole>(roleText, ignoreCase: false, out var role) ? role : TrackerRole.None;
        mapping.CalibratedUtcTicks = Settings.ReadValue<long>(prefix + KeyCalibratedUtc, 0L);
        mapping.FitRotation = floatQ.Identity;
        if (TryParseFloats(Settings.ReadValue<string>(prefix + KeyFitPosition, string.Empty), 3, out var fitPosition))
        {
            var fitRotation = UnpackFloatQ(Settings.ReadValue<string>(prefix + KeyFitRotation, string.Empty), new floatQ(0f, 0f, 0f, 0f));
            if (fitRotation.LengthSquared > 0.5f)
            {
                mapping.HasFit = true;
                mapping.FitPosition = new float3(fitPosition[0], fitPosition[1], fitPosition[2]);
                mapping.FitRotation = fitRotation;
            }
        }
        return true;
    }

    private static string Key(string uniqueId, string leaf) => Root + "." + Segment(uniqueId) + "." + leaf;

    // ListSettings splits on the dot, a raw id with a dot shatters into nested segments
    // hash keeps ids that sanitise to the same text apart. raw id stored inside the entry, never reversed -xlinka
    private static string Segment(string uniqueId)
    {
        var sb = new StringBuilder(uniqueId.Length + 10);
        int kept = 0;
        for (int i = 0; i < uniqueId.Length && kept < 40; i++)
        {
            char c = uniqueId[i];
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
            sb.Append(ok ? c : '_');
            kept++;
        }
        sb.Append('_');
        sb.Append(Fnv1a(uniqueId).ToString("x8", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static uint Fnv1a(string text)
    {
        uint hash = 2166136261u;
        for (int i = 0; i < text.Length; i++)
        {
            hash ^= text[i];
            hash *= 16777619u;
        }
        return hash;
    }

    private static string Pack(in float3 v)
        => string.Join(" ", F(v.x), F(v.y), F(v.z));

    private static string Pack(in floatQ q)
        => string.Join(" ", F(q.x), F(q.y), F(q.z), F(q.w));

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static float3 UnpackFloat3(string? text, float3 fallback)
    {
        if (!TryParseFloats(text, 3, out var parts))
            return fallback;
        return new float3(parts[0], parts[1], parts[2]);
    }

    private static floatQ UnpackFloatQ(string? text, floatQ fallback)
    {
        if (!TryParseFloats(text, 4, out var parts))
            return fallback;
        var q = new floatQ(parts[0], parts[1], parts[2], parts[3]);
        float len = q.Length;
        if (len < 1e-6f || float.IsNaN(len) || float.IsInfinity(len))
            return fallback;
        return q.Normalized;
    }

    private static bool TryParseFloats(string? text, int count, out float[] parts)
    {
        parts = new float[count];
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var tokens = text!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != count)
            return false;
        for (int i = 0; i < count; i++)
        {
            if (!float.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parts[i]))
                return false;
            if (float.IsNaN(parts[i]) || float.IsInfinity(parts[i]))
                return false;
        }
        return true;
    }
}
