// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Input.Worn;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// tracker places set by hand, saved in the mapping store so they hold for a tracker thats off and after a
// restart. two trackers never share a place
// calibration stored where each one sat on the T-pose, so a place close by can be worked out without
// a new calibration, see Move - xlinka
public static class TrackerPlaces
{
    // tracker id on that place, null when its free. one the calibration dropped
    // keeps its stored place but doesnt count
    public static string? HolderOf(BodyNode node, string? except = null)
    {
        if (node == BodyNode.NONE)
            return null;
        string? idle = null;
        foreach (var mapping in Known())
        {
            if (mapping.Node != node || mapping.UniqueID == except)
                continue;
            if (mapping.On)
                return mapping.UniqueID;
            if (mapping.SwitchedOff)
                idle ??= mapping.UniqueID;
        }
        return idle;
    }

    // takes the place and gives the previous holder the place this one had
    // on a swap each takes over the others fit, right when both are the same model strapped on the same way. if only
    // the name was wrong the tracker still sits where it was measured, so its own fit is used when that was next to
    // the new place. the nearer measurement wins - xlinka
    public static TrackerMove Move(string uniqueId, BodyNode to, string? model = null)
    {
        if (string.IsNullOrEmpty(uniqueId) || (to != BodyNode.NONE && !TrackerRoles.IsMappable(to)))
            return default;
        if (!TrackerMappingStore.TryGetKnown(uniqueId, out var mine))
            mine = TrackerMapping.Unplaced(uniqueId);
        if (!string.IsNullOrEmpty(model))
            mine.Model = model;
        var from = mine.Node;
        var before = mine;

        if (to == BodyNode.NONE)
        {
            // keeps the fit, so moving back needs no new calibration
            mine.Node = BodyNode.NONE;
            mine.Placed = false;
            mine.NeedsCalibration = false;
            mine.SwitchedOff = false;
            mine.Enabled = true;
            Keep(mine);
            return new TrackerMove(TrackerSeat.Nowhere, null, BodyNode.NONE, TrackerSeat.Nowhere);
        }

        string? holder = HolderOf(to, uniqueId);
        TrackerMapping other = default;
        bool held = holder != null && TrackerMappingStore.TryGetKnown(holder, out other);
        if (from == to)
        {
            mine.SwitchedOff = false;
            mine.Enabled = true;
            Keep(mine);
            if (held)
                Unseat(other);
            return new TrackerMove(mine.NeedsCalibration ? TrackerSeat.NeedsCalibration : TrackerSeat.Fitted,
                held ? holder : null, BodyNode.NONE, TrackerSeat.Nowhere);
        }

        var otherBefore = other;
        var seat = Sit(ref mine, to, held ? otherBefore : null);
        mine.SwitchedOff = false;
        mine.Enabled = true;
        mine.Placed = true;

        // trackers the calibration dropped still have this place stored, clear it or it comes back over this one
        foreach (var stale in Known())
        {
            if (stale.Node == to && stale.UniqueID != uniqueId && stale.UniqueID != holder)
                Unseat(stale);
        }

        if (!held)
        {
            Keep(mine);
            return new TrackerMove(seat, null, BodyNode.NONE, TrackerSeat.Nowhere);
        }

        var otherSeat = TrackerSeat.Nowhere;
        if (from != BodyNode.NONE && HolderOf(from, uniqueId) == null)
        {
            otherSeat = Sit(ref other, from, before);
            other.Placed = true;
            other.Enabled = true;
        }
        else
        {
            from = BodyNode.NONE;
            other.Node = BodyNode.NONE;
            other.Placed = false;
            other.NeedsCalibration = false;
        }
        // write the one losing its place first, two trackers on one joint pull the body between them
        Keep(other);
        Keep(mine);
        return new TrackerMove(seat, holder, from, otherSeat);
    }

    // a switched off tracker drives nothing and calibration skips it. it keeps its
    // place until another tracker takes it
    public static void Switch(string uniqueId, bool on, string? model = null)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return;
        if (!TrackerMappingStore.TryGetKnown(uniqueId, out var mapping))
            mapping = TrackerMapping.Unplaced(uniqueId);
        if (!string.IsNullOrEmpty(model))
            mapping.Model = model;
        mapping.SwitchedOff = !on;
        if (on)
        {
            mapping.Enabled = true;
            if (mapping.Node != BodyNode.NONE && HolderOf(mapping.Node, uniqueId) != null)
            {
                mapping.Node = BodyNode.NONE;
                mapping.Placed = false;
                mapping.NeedsCalibration = false;
            }
        }
        Keep(mapping);
    }

    public static void Rename(string uniqueId, string? name, string? model = null)
    {
        if (string.IsNullOrEmpty(uniqueId))
            return;
        if (!TrackerMappingStore.TryGetKnown(uniqueId, out var mapping))
            mapping = TrackerMapping.Unplaced(uniqueId);
        if (!string.IsNullOrEmpty(model))
            mapping.Model = model;
        mapping.CustomName = string.IsNullOrWhiteSpace(name) ? null : name!.Trim();
        Keep(mapping);
    }

    internal static void GiveUp(string uniqueId)
    {
        if (TrackerMappingStore.TryGetKnown(uniqueId, out var mapping))
            Unseat(mapping);
    }

    public static void Forget(string uniqueId) => TrackerMappingStore.Remove(uniqueId);

    private static TrackerSeat Sit(ref TrackerMapping mapping, BodyNode to, TrackerMapping? had)
    {
        var family = TrackerFamilies.Of(mapping.UniqueID);
        bool points = TrackerFamilies.SendsBodyPoints(family);
        float own = Away(mapping, to, anySide: points);
        float theirs = float.PositiveInfinity;
        if (!points && had is { NeedsCalibration: false } seated && SameThing(mapping, seated))
            theirs = Away(seated, to, anySide: false);

        mapping.Node = to;
        if (float.IsInfinity(own) && float.IsInfinity(theirs))
        {
            mapping.NeedsCalibration = true;
            return TrackerSeat.NeedsCalibration;
        }
        mapping.NeedsCalibration = false;
        if (theirs < own)
        {
            var from = had!.Value;
            mapping.PositionOffset = from.PositionOffset;
            mapping.RotationOffset = from.RotationOffset;
            mapping.HasFit = true;
            mapping.FitPosition = from.FitPosition;
            mapping.FitRotation = from.FitRotation;
            mapping.CalibratedUtcTicks = from.CalibratedUtcTicks;
            return TrackerSeat.TakenOver;
        }
        var joint = TrackerBody.TryJoint(to, out var measured)
            ? measured
            : new TrackerFit.Joint { Node = to, Position = TrackerBody.Where(to), Rotation = floatQ.Identity };
        TrackerFit.Offsets(joint, mapping.FitPosition, mapping.FitRotation, out mapping.PositionOffset, out mapping.RotationOffset);
        return TrackerSeat.Fitted;
    }

    // metres from where it was measured to that place, infinity past Reach or when the other side was nearer. left and
    // right are closer together than Reach, so distance alone cant tell them apart
    private static float Away(in TrackerMapping mapping, BodyNode node, bool anySide)
    {
        if (!mapping.HasFit)
            return float.PositiveInfinity;
        float away = float3.Distance(mapping.FitPosition, TrackerBody.Where(node));
        if (!(away <= TrackerBody.Reach))
            return float.PositiveInfinity;
        var mirror = TrackerBody.Mirror(node);
        if (!anySide && mirror != BodyNode.NONE && float3.Distance(mapping.FitPosition, TrackerBody.Where(mirror)) < away)
            return float.PositiveInfinity;
        return away;
    }

    private static bool SameThing(in TrackerMapping a, in TrackerMapping b)
        => TrackerFamilies.Of(a.UniqueID) == TrackerFamilies.Of(b.UniqueID)
           && (string.IsNullOrEmpty(a.Model) || string.IsNullOrEmpty(b.Model) || string.Equals(a.Model, b.Model, StringComparison.Ordinal));

    private static void Unseat(TrackerMapping mapping)
    {
        mapping.Node = BodyNode.NONE;
        mapping.Placed = false;
        mapping.NeedsCalibration = false;
        Keep(mapping);
    }

    private static void Keep(in TrackerMapping mapping)
    {
        TrackerMappingStore.Set(mapping);
        if (TrackerMappingStore.FindDevice(mapping.UniqueID) is { } device)
            TrackerMappingStore.Apply(device, mapping);
    }

    private static List<TrackerMapping> Known()
    {
        var known = new List<TrackerMapping>();
        TrackerMappingStore.GetKnown(known);
        return known;
    }
}
