// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Input;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public class TrackerSlotManager : Component
{
    private readonly Dictionary<string, Slot> _trackerSlots = new();
    private bool _hooked;
    private readonly List<ITracker> _scratch = new();

    // dear god the runtime lists tracker roles nobody wears, only build a slot and its streams once its actually
    // tracked -xlinka
    private readonly List<ITracker> _waiting = new();

    // refit offsets from the saved T-pose tracker position after avatar or height changes settle - xlinka
    private const double FitSettle = 0.25;
    private Slot? _fitAvatar;
    private float _fitScale;
    private long _fitGeneration = -1;
    private Slot? _waitAvatar;
    private float _waitScale;
    private long _waitGeneration = -1;
    private double _waitSince = -1;
    private readonly Dictionary<string, TrackerMapping> _fitted = new(StringComparer.Ordinal);
    private readonly List<TrackerMapping> _stored = new();
    private readonly List<TrackerFit.Joint> _joints = new();
    private readonly List<ITracker> _devices = new();

    // what calibration just measured on the live T-pose, exact for that avatar at that size so it beats a refit
    private readonly Dictionary<string, TrackerMapping> _measured = new(StringComparer.Ordinal);
    private Slot? _measuredAvatar;
    private float _measuredScale;
    private long _measuredGeneration = -1;

    public override void OnStart()
    {
        base.OnStart();
        TryHook();
    }

    // joiners root can start before its user is set so the hook waits
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_hooked)
            TryHook();
        for (int i = _waiting.Count - 1; i >= 0; i--)
        {
            var tracker = _waiting[i];
            if (tracker == null)
                _waiting.RemoveAt(i);
            else if (tracker.IsTracking)
            {
                _waiting.RemoveAt(i);
                EnsureSlot(tracker);
            }
        }
        if (_hooked)
            FollowBody();
    }

    internal void NoteCalibrated(Slot avatar, List<TrackerMapping> written)
    {
        _measured.Clear();
        for (int i = 0; i < written.Count; i++)
            _measured[written[i].UniqueID] = written[i];
        _measuredAvatar = avatar;
        _measuredScale = ScaleOf(avatar);
        _measuredGeneration = TrackerMappingStore.Generation;
    }

    private void FollowBody()
    {
        var world = World;
        if (world == null || world.Focus != World.WorldFocus.Focused || TrackerCalibration.FindActive(world) != null)
            return;

        var avatar = Slot?.ActiveUserRoot?.GetRegisteredComponent<AvatarEquipManager>()?.CurrentAvatar.Target;
        if (avatar != null && avatar.IsDestroyed)
            avatar = null;
        float scale = ScaleOf(avatar);
        long generation = TrackerMappingStore.Generation;

        if (!Same(avatar, scale, generation, _fitAvatar, _fitScale, _fitGeneration))
        {
            // offsets for the old body stay on till the new one has stopped changing, a size fit lands a few frames
            // after the equip
            double now = world.Time.TotalTime;
            if (_waitSince < 0 || !Same(avatar, scale, generation, _waitAvatar, _waitScale, _waitGeneration))
            {
                _waitAvatar = avatar;
                _waitScale = scale;
                _waitGeneration = generation;
                _waitSince = now;
                return;
            }
            if (now - _waitSince < FitSettle)
                return;
            if (!Refit(avatar, scale, generation))
            {
                _waitSince = now;
                return;
            }
        }

        Enforce();
    }

    private bool Refit(Slot? avatar, float scale, long generation)
    {
        _fitted.Clear();
        _stored.Clear();
        TrackerMappingStore.GetAll(_stored);

        bool wanted = false;
        for (int i = 0; i < _stored.Count && !wanted; i++)
            wanted = Fits(_stored[i]);

        var userRoot = Slot;
        var rig = TrackerFit.HumanoidOf(avatar);
        if (wanted && rig != null && userRoot != null)
        {
            bool exact = ReferenceEquals(avatar, _measuredAvatar) && generation == _measuredGeneration
                && MathF.Abs(scale - _measuredScale) <= MathF.Max(scale, _measuredScale) * 1e-3f;
            bool measured = TrackerFit.MeasureTPose(userRoot, rig, avatar!, _joints, out _, out _);
            // a body still loading has no bones yet, try again shortly rather than leave it on the old offsets
            if (!measured && !exact)
                return false;

            for (int i = 0; i < _stored.Count; i++)
            {
                var mapping = _stored[i];
                if (!Fits(mapping))
                    continue;
                if (exact && _measured.TryGetValue(mapping.UniqueID, out var live) && live.Node == mapping.Node)
                {
                    mapping.PositionOffset = live.PositionOffset;
                    mapping.RotationOffset = live.RotationOffset;
                    _fitted[mapping.UniqueID] = mapping;
                    continue;
                }
                if (!measured || !TryJoint(mapping.Node, out var joint))
                    continue;
                TrackerFit.Offsets(joint, mapping.FitPosition, mapping.FitRotation, out var position, out var rotation);
                mapping.PositionOffset = position;
                // a knee or elbow keeps the facing calibration gave it, that came off how the person stood not the body
                if (!TrackerFit.Steers(mapping.Node))
                    mapping.RotationOffset = rotation;
                _fitted[mapping.UniqueID] = mapping;
            }
        }

        _fitAvatar = avatar;
        _fitScale = scale;
        _fitGeneration = generation;
        _waitSince = -1;
        if (!ReferenceEquals(avatar, _measuredAvatar))
            _measured.Clear();

        // a device fitted to the last body and not to this one goes back to what calibration stored
        var input = Engine.Current?.InputInterface;
        if (input != null)
        {
            _devices.Clear();
            input.GetDevices(_devices);
            for (int i = 0; i < _devices.Count; i++)
            {
                if (!_fitted.ContainsKey(_devices[i].UniqueID ?? string.Empty))
                    TrackerMappingStore.TryApply(_devices[i]);
            }
            _devices.Clear();
        }

        if (wanted)
            LumoraLogger.Debug($"TrackerSlotManager: fitted {_fitted.Count} tracker(s) to '{avatar?.SlotName.Value}' at {scale:F3}");
        return true;
    }

    private static bool Fits(in TrackerMapping mapping)
        => mapping.Enabled && mapping.HasFit && TrackerRoles.IsMappable(mapping.Node);

    private bool TryJoint(BodyNode node, out TrackerFit.Joint joint)
    {
        for (int i = 0; i < _joints.Count; i++)
        {
            if (_joints[i].Node == node)
            {
                joint = _joints[i];
                return true;
            }
        }
        joint = default;
        return false;
    }

    // reconnects and SetEnabled put the stored offsets back on, those are for whichever body calibrated
    private void Enforce()
    {
        if (_fitted.Count == 0)
            return;
        var input = Engine.Current?.InputInterface;
        if (input == null)
            return;

        _devices.Clear();
        input.GetDevices(_devices);
        for (int i = 0; i < _devices.Count; i++)
        {
            var device = _devices[i];
            if (!_fitted.TryGetValue(device.UniqueID ?? string.Empty, out var fit))
                continue;
            if (device.CorrespondingBodyNode == fit.Node && device.BodyNodePositionOffset == fit.PositionOffset
                && device.BodyNodeRotationOffset == fit.RotationOffset)
                continue;
            TrackerMappingStore.Apply(device, fit);
        }
        _devices.Clear();
    }

    private float ScaleOf(Slot? avatar)
    {
        var root = Slot;
        if (avatar == null || avatar.IsDestroyed || root == null || root.IsDestroyed)
            return 0f;
        float person = MathF.Abs(root.GlobalScale.x);
        float scale = MathF.Abs(avatar.GlobalScale.x) / (person > 1e-6f ? person : 1f);
        return float.IsFinite(scale) ? scale : 0f;
    }

    private static bool Same(Slot? avatar, float scale, long generation, Slot? otherAvatar, float otherScale, long otherGeneration)
        => ReferenceEquals(avatar, otherAvatar) && generation == otherGeneration
            && MathF.Abs(scale - otherScale) <= MathF.Max(scale, otherScale) * 1e-3f;

    private void TryHook()
    {
        // both users unknown reads as a match ffs and would build slots under another users root
        if (World?.LocalUser == null || !IsUnderLocalUser)
            return;

        var input = Engine.Current?.InputInterface;
        if (input == null)
            return;

        input.InputDeviceAdded += OnInputDeviceAdded;
        _hooked = true;

        _scratch.Clear();
        input.GetDevices(_scratch);
        for (int i = 0; i < _scratch.Count; i++)
            EnsureSlot(_scratch[i]);
        _scratch.Clear();
    }

    public override void OnDestroy()
    {
        if (_hooked)
        {
            var input = Engine.Current?.InputInterface;
            if (input != null)
                input.InputDeviceAdded -= OnInputDeviceAdded;
            _hooked = false;
        }

        base.OnDestroy();
    }

    private void OnInputDeviceAdded(IInputDevice device)
    {
        if (device is not ITracker tracker)
            return;

        var world = World;
        if (world == null || world.IsDisposed)
            return;

        // devices register from whatever random thread saw the hardware
        // building a slot is a data model write so queue it onto the world thread
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                EnsureSlot(tracker);
        });
    }

    private void EnsureSlot(ITracker tracker)
    {
        if (tracker == null || string.IsNullOrEmpty(tracker.PublicID))
            return;

        var userRoot = Slot;
        if (userRoot == null || userRoot.IsDestroyed)
            return;

        if (_trackerSlots.TryGetValue(tracker.PublicID, out var existing)
            && existing != null && !existing.IsDestroyed)
            return;

        if (!tracker.IsTracking)
        {
            if (!_waiting.Contains(tracker))
                _waiting.Add(tracker);
            return;
        }

        // on the host this is its own body, minted in the authority byte, so build it in the host rig scope
        using var hostRig = World?.EnterHostRigScope(userRoot);

        // PublicID, never UniqueID. the raw id is a device identity and slot names are readable by anything that
        // walks the hierarchy
        var slot = userRoot.AddSlot(tracker.PublicID);

        var positioner = slot.AttachComponent<TrackedDevicePositioner>();
        // bound to THIS device not by body node so two trackers can share a role and an unmapped tracker still
        // follows something real
        positioner.DeviceIndex.Value = tracker.DeviceIndex;

        // per-tracker streams keyed by public id not body node, calibration can change the node and the stream mustnt
        // move
        // without a stream this is local only and every peer sees frozen fucking legs -xlinka
        var user = World?.LocalUser;
        if (user != null)
        {
            var stream = slot.AttachComponent<TransformStreamDriver>();
            // every sync tick like the head and hands, otherwise a stream made after the user went live keeps period
            // 0 and never sends
            stream.PositionStream.Target =
                user.GetStreamOrAdd<Lumora.Core.Networking.Streams.Float3ValueStream>(tracker.PublicID + ".Pos", s => s.SetUpdatePeriod(1, 0));
            stream.RotationStream.Target =
                user.GetStreamOrAdd<Lumora.Core.Networking.Streams.FloatQValueStream>(tracker.PublicID + ".Rot", s => s.SetUpdatePeriod(1, 0));
        }

        _trackerSlots[tracker.PublicID] = slot;
        LumoraLogger.Debug(
            $"TrackerSlotManager: built slot for tracker {tracker.PublicID} " +
            $"(suggested {tracker.SuggestedRole}, mapped {tracker.CorrespondingBodyNode})");
    }
}
