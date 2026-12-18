// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Script;
using AudioListener = Lumora.Core.Components.Audio.AudioListener;
using AudioOutput = Lumora.Core.Components.Audio.AudioOutput;
using AvatarVoiceOutput = Lumora.Core.Components.Audio.AvatarVoiceOutput;
using AvatarVoiceSource = Lumora.Core.Components.Audio.AvatarVoiceSource;
using AudioMixGroup = Lumora.Core.Audio.AudioMixGroup;
using OpusStream = Lumora.Core.Networking.Streams.OpusStream;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class UserRoot : Component
{
    public enum UserNode
    {
        None,
        Root,
        Head,
        Body,
        LeftHand,
        RightHand,
        LeftFoot,
        RightFoot,
        Hips,
        Feet,
        GroundProjectedHead,
        View
    }

    // USER REFERENCE
    public readonly SyncRef<User> TargetUser = null!;
    public readonly SyncRef<Slot> TrackingSpaceRoot = new();

    public Slot TrackingSpaceSlot => TrackingSpaceRoot.Target is { IsDestroyed: false } space
        ? space : Slot.FindChild("Tracking Space", recursive: false) ?? Slot;

    // AvatarRenderSettings registers on equip, clears on unequip. empty = engine default clip planes
    public readonly SyncRef<Avatar.IRenderSettingsSource> RenderSettings = new();

    public Avatar.IRenderSettingsSource? ActiveRenderSettings
        => RenderSettings.Target is { IsDestroyed: false } source ? source : null;

    // only the users machine writes, all peers read. root moves headset eyes, nothing on a screen
    // headset keeps the head, a view that ignores head turn is unwearable -xlinka
    public readonly SyncRef<Slot> ViewOverride = new();
    public readonly SyncRef<Slot> RootOverride = new();

    public Slot? ActiveViewOverride => ViewOverride.Target is { IsDestroyed: false } view ? view : null;

    public Slot? ActiveRootOverride => RootOverride.Target is { IsDestroyed: false } space ? space : null;

    // TRACKING SPACE OFFSET
    // base, the avatars request, plus seated lift, kept apart. slot only written as base + lift so nothing stacks
    // a value written by something else becomes the base. only own machine lifts, slot replicates with the body -xlinka
    private Slot? _offsetSpace;
    private float3 _offsetBase;
    private float3 _offsetWritten;
    private float _appliedLift;

    // seated lift part of the offset, tracking-space metres, synced. anything reading the head against the tracking
    // space like a quadrupeds crouch adds it back
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> SeatedLift = new();

    public void SetAvatarTrackingOffset(float3 offset)
    {
        var space = TrackingSpaceSlot;
        if (space != Slot)
            WriteTrackingOffset(space, offset, _appliedLift);
    }

    public void SetSeatedLift(float lift)
    {
        var space = TrackingSpaceSlot;
        if (space == Slot)
            return;
        if (!float.IsFinite(lift) || lift < 0f)
            lift = 0f;
        if (ReferenceEquals(space, _offsetSpace) && lift == _appliedLift && space.LocalPosition.Value == _offsetWritten)
            return;
        // engine placement of the users own body, same bypass as walking. the host mints the root and the ownership
        // link lags a moment on join
        using (World?.DataModelPermissions?.EnterSystemBypass())
            WriteTrackingOffset(space, null, lift);
    }

    private void WriteTrackingOffset(Slot space, float3? offset, float lift)
    {
        float3 current = space.LocalPosition.Value;
        if (!ReferenceEquals(space, _offsetSpace))
        {
            // a space we haven't written yet carries none of our lift
            _offsetSpace = space;
            _offsetBase = current;
        }
        else if (current != _offsetWritten)
        {
            _offsetBase = current;
        }
        if (offset.HasValue)
            _offsetBase = offset.Value;
        _appliedLift = lift;
        _offsetWritten = _offsetBase + float3.Up * lift;
        if (current != _offsetWritten)
            space.LocalPosition.Value = _offsetWritten;
        if (IsLocalUserRoot && SeatedLift.Value != lift)
            SeatedLift.Value = lift;
    }

    private bool _isRegistered = false;

    public User ActiveUser => (TargetUser?.Target) ?? null!;

    public bool IsLocalUserRoot => TargetUser?.Target != null && TargetUser.Target == World?.LocalUser;

    // CACHED BODY NODES
    private Slot _cachedHeadSlot = null!;
    private Slot _cachedBodySlot = null!;
    private Slot _cachedLeftHandSlot = null!;
    private Slot _cachedRightHandSlot = null!;
    private Slot _cachedLeftFootSlot = null!;
    private Slot _cachedRightFootSlot = null!;

    // BODY NODE ACCESSORS - xlinka

    public Slot HeadSlot => GetBodyNodeSlot(ref _cachedHeadSlot, Input.BodyNode.Head)
                            ?? FallbackChildLookup(ref _cachedHeadSlot, ref _headMiss, "Head");

    // scripts query this every frame, and each lookup walks the whole body and avatar
    private int _menuSearchedAt = -1;
    private UI.ContextMenuSystem? _menu;

    internal UI.ContextMenuSystem? ContextMenu
    {
        get
        {
            int structure = Slot.StructureEpoch;
            if (structure != _menuSearchedAt)
            {
                _menu = UI.ContextMenuSystem.Of(Slot);
                _menuSearchedAt = structure;
            }
            return _menu;
        }
    }

    public Slot LeftHandSlot => GetBodyNodeSlot(ref _cachedLeftHandSlot, Input.BodyNode.LeftHand)
                                ?? FallbackChildLookup(ref _cachedLeftHandSlot, ref _leftHandMiss, "LeftHand");

    public Slot RightHandSlot => GetBodyNodeSlot(ref _cachedRightHandSlot, Input.BodyNode.RightHand)
                                 ?? FallbackChildLookup(ref _cachedRightHandSlot, ref _rightHandMiss, "RightHand");

    public Slot LeftFootSlot => GetBodyNodeSlot(ref _cachedLeftFootSlot, Input.BodyNode.LeftFoot)
                                ?? FallbackChildLookup(ref _cachedLeftFootSlot, ref _leftFootMiss, "LeftFoot");

    public Slot RightFootSlot => GetBodyNodeSlot(ref _cachedRightFootSlot, Input.BodyNode.RightFoot)
                                 ?? FallbackChildLookup(ref _cachedRightFootSlot, ref _rightFootMiss, "RightFoot");

    // the avatar torso isn't a tracked device, so still a string lookup
    public Slot BodySlot
    {
        get
        {
            if ((_cachedBodySlot == null || _cachedBodySlot.IsDestroyed) && !IsDestroyed)
            {
                _cachedBodySlot = Slot.FindChild("Avatar", recursive: false)?.FindChild("Body", recursive: false)!;
            }
            return _cachedBodySlot!;
        }
    }

    private Slot GetBodyNodeSlot(ref Slot cache, Input.BodyNode node)
    {
        if (IsDestroyed)
            return null!;

        var resolved = PositionerSlot(node);

        if (cache != null && !cache.IsDestroyed)
        {
            // cache the positioners Slot not NodeRoot, that child double-applies desktop head height, lovely
            if (resolved == null || ReferenceEquals(cache, resolved))
                return cache;
        }

        // not every body node is device-tracked, hands are AvatarSockets under the controller positioners. try the
        // registered object slots before giving up
        if (resolved == null)
        {
            resolved = SocketSlot(node);
        }

        if (resolved != null)
            cache = resolved;
        return resolved!;
    }

    // plain loops, body node accessors run several times a frame per user and a capturing predicate is two
    // allocations per call
    private Slot? PositionerSlot(Input.BodyNode node)
    {
        foreach (var positioner in GetComponentsOfType<TrackedDeviceDriver>())
        {
            if (!positioner.IsDestroyed && positioner.PreferredNode.Value == node)
                return positioner.Slot;
        }
        return null;
    }

    private Slot? SocketSlot(Input.BodyNode node)
    {
        foreach (var socket in GetComponentsOfType<Avatar.AvatarSocket>())
        {
            if (!socket.IsDestroyed && socket.Node.Value == node)
                return socket.Slot;
        }
        return null;
    }

    private struct LookupMiss
    {
        public int Structure;
        public double At;
    }

    private LookupMiss _headMiss = new() { Structure = -1 };
    private LookupMiss _leftHandMiss = new() { Structure = -1 };
    private LookupMiss _rightHandMiss = new() { Structure = -1 };
    private LookupMiss _leftFootMiss = new() { Structure = -1 };
    private LookupMiss _rightFootMiss = new() { Structure = -1 };

    private Slot FallbackChildLookup(ref Slot cache, ref LookupMiss miss, string name)
    {
        if (cache != null && !cache.IsDestroyed)
            return cache;
        if (IsDestroyed)
            return null!;

        int structure = Slot.StructureEpoch;
        double now = World?.Time.TotalTime ?? 0.0;
        if (miss.Structure == structure && now >= miss.At && now - miss.At < 1.0)
            return null!;

        cache = (Slot.FindChild("Tracking Space", recursive: false)?.FindChild(name, recursive: false) ??
                 Slot.FindChild(name, recursive: false) ??
                 Slot.FindChild("Avatar", recursive: false)?.FindChild(name, recursive: false))!;
        miss = cache == null ? new LookupMiss { Structure = structure, At = now } : new LookupMiss { Structure = -1 };
        return cache!;
    }

    // AUDIO
    // replicated, excluding a listener from an output only works if every peer has the same ear position
    // built here not in the avatar assembler, head slot only resolves once body nodes exist which is after it ran -xlinka
    private AudioListener _primaryListener = null!;

    public AudioListener PrimaryListener
        => _primaryListener != null && !_primaryListener.IsDestroyed ? _primaryListener : null!;

    public AudioOutput? VoiceOutput => _voiceOutput is { IsDestroyed: false } ? _voiceOutput : null;

    private void EnsurePrimaryListener()
    {
        if (_primaryListener != null && !_primaryListener.IsDestroyed)
            return;
        if (IsDestroyed || World == null)
            return;

        var head = HeadSlot;
        var user = ActiveUser;
        if (head == null || head.IsDestroyed || user == null)
            return;

        // a saved world or already replicated scaffold brings its own, a second ear on the same head mixes the world twice
        var existing = head.GetComponent<AudioListener>();
        if (existing != null)
        {
            _primaryListener = existing;
            if (World.IsAuthority && existing.ActiveUser.Target != user)
            {
                using (EnterScaffoldScope())
                    existing.ActiveUser.Target = user;
            }
            return;
        }

        // the scaffold is authority-built and this is part of it, a client attaching its own would mint one listener
        // per peer on the same head
        if (!World.IsAuthority)
            return;

        using (EnterScaffoldScope())
        {
            var listener = head.AttachComponent<AudioListener>();
            listener.ActiveUser.Target = user;
            _primaryListener = listener;
        }
    }

    // ear and voice go past the gate, a Social or Event freeze otherwise leaves every guest body deaf and silent
    // opened per actual write so a finished body costs nothing. only for a root the authority made -xlinka
    private IDisposable? EnterScaffoldScope()
        => World is { IsAuthority: true } world && ReferenceID.IsAuthorityID ? world.DataModelPermissions?.EnterSystemBypass() : null;

    // VOICE
    // only a streams owner may create it so a remote voice stream lands a frame or two after the root
    // scaffold is the authoritys, it fills the ref when the stream arrives -xlinka
    public const string VoiceStreamName = "Voice";

    private const int VoicePriority = 200;

    private UserAudioStream _voiceStream = null!;
    private AudioOutput _voiceOutput = null!;
    private AvatarVoiceOutput _voiceOutputManager = null!;
    private bool _voiceWired;

    public UserAudioStream VoiceStream
        => _voiceStream != null && !_voiceStream.IsDestroyed ? _voiceStream : null!;

    private void EnsureVoiceOutput()
    {
        if (IsDestroyed || World == null)
            return;

        if (_voiceWired)
        {
            if (_voiceStream != null && !_voiceStream.IsDestroyed
                && _voiceOutput != null && !_voiceOutput.IsDestroyed)
            {
                return;
            }
            _voiceWired = false;
        }

        var user = ActiveUser;
        var head = HeadSlot;
        if (user == null || head == null || head.IsDestroyed)
            return;

        // own group, inside the bodys every pose message would carry it and the body could never be sent less often
        var stream = user.IsLocal
            ? user.GetStreamOrAdd<OpusStream>(VoiceStreamName, s => s.Group = VoiceStreamName)
            : user.GetStream<OpusStream>(s => s.Name == VoiceStreamName);

        if (_voiceStream == null || _voiceStream.IsDestroyed)
            _voiceStream = Slot.GetComponent<UserAudioStream>()!;
        if (_voiceOutput == null || _voiceOutput.IsDestroyed)
            _voiceOutput = head.GetComponent<AudioOutput>()!;

        bool authority = World.IsAuthority;

        if (_voiceStream == null || _voiceStream.IsDestroyed)
        {
            if (!authority)
                return;
            using (EnterScaffoldScope())
                _voiceStream = Slot.AttachComponent<UserAudioStream>();
        }

        if (_voiceOutput == null || _voiceOutput.IsDestroyed)
        {
            if (!authority)
                return;
            using (EnterScaffoldScope())
            {
                _voiceOutput = head.AttachComponent<AudioOutput>();
                ConfigureVoiceOutput(_voiceOutput);
            }
        }

        if (_voiceOutputManager == null || _voiceOutputManager.IsDestroyed)
            _voiceOutputManager = head.GetComponent<AvatarVoiceOutput>()!;

        if (!authority)
            return;

        if (stream != null && _voiceStream.Stream.Target != stream)
        {
            using (EnterScaffoldScope())
                _voiceStream.Stream.Target = stream;
        }

        if (_voiceOutput.Source.Target != _voiceStream)
        {
            using (EnterScaffoldScope())
                _voiceOutput.Source.Target = _voiceStream;
        }

        // voice source published on the root registry so a mouth visualiser or level meter finds it without guessing
        // a slot name
        var info = GetRegisteredComponent<AvatarVoiceSource>();
        if (info == null || info.Source.Target != _voiceStream)
        {
            using (EnterScaffoldScope())
            {
                info ??= Slot.AttachComponent<AvatarVoiceSource>();
                info.Source.Target = _voiceStream;
            }
        }

        if (_voiceOutputManager == null || _voiceOutputManager.IsDestroyed || _voiceOutputManager.AudioOutput.Target != _voiceOutput)
        {
            using (EnterScaffoldScope())
            {
                if (_voiceOutputManager == null || _voiceOutputManager.IsDestroyed)
                    _voiceOutputManager = head.AttachComponent<AvatarVoiceOutput>();
                if (_voiceOutputManager.AudioOutput.Target != _voiceOutput)
                    _voiceOutputManager.BindTo(_voiceOutput);
            }
        }

        // remote stream arrives after the root so the walk repeats until wired, then two null checks a frame
        _voiceWired = stream != null && _voiceStream.Stream.Target == stream;
    }

    private static void ConfigureVoiceOutput(AudioOutput output)
    {
        output.MixGroup.Value = AudioMixGroup.Voice;
        // VR head speed pitch-shifts a voice audibly. manager drives this too
        // but the attach value applies until drive links are granted
        output.DopplerLevel.Value = 0f;
        output.Priority.Value = VoicePriority;
    }

    // POSITION ACCESSORS

    public float3 HeadPosition
    {
        get => HeadSlot?.GlobalPosition ?? Slot.GlobalPosition;
        set
        {
            if (HeadSlot != null)
            {
                var offset = value - HeadPosition;
                Slot.GlobalPosition += offset;
            }
        }
    }

    public floatQ HeadRotation
    {
        get => HeadSlot?.GlobalRotation ?? Slot.GlobalRotation;
        set
        {
            if (HeadSlot != null)
            {
                HeadSlot.GlobalRotation = value;
            }
        }
    }

    // BODY POINTS
    // setting one moves the whole rig by the offset, never a body slot, tracking and IK rewrite those every frame -xlinka

    // a standing head is over the toes not the heels, so the floor point and estimated hips sit this far behind it
    private const float HeadAheadOfFeet = 0.1f;

    // estimated hips height, fraction of the way from feet to head
    private const float HipsUpFeetToHead = 0.6f;

    // between the feet, tracked feet, else avatar foot bones, else the floor under the head
    public float3 FeetPosition
    {
        get
        {
            if (TrackedPart(Input.BodyNode.LeftFoot) is { } left && TrackedPart(Input.BodyNode.RightFoot) is { } right)
                return (left.GlobalPosition + right.GlobalPosition) * 0.5f;
            var rig = WornRig();
            if (WornBone(rig, Input.BodyNode.LeftFoot) is { } leftBone && WornBone(rig, Input.BodyNode.RightFoot) is { } rightBone)
                return (leftBone.GlobalPosition + rightBone.GlobalPosition) * 0.5f;
            return Slot.LocalPointToGlobal(LocalGroundUnderHead() - LocalHeadFacing() * HeadAheadOfFeet);
        }
        set => ShiftBy(value - FeetPosition);
    }

    public floatQ FeetRotation
    {
        get
        {
            var facing = LocalHeadFacing();
            if (TrackedPart(Input.BodyNode.LeftFoot) is { } left && TrackedPart(Input.BodyNode.RightFoot) is { } right)
            {
                var along = Slot.GlobalDirectionToLocal(left.GlobalRotation * float3.Backward + right.GlobalRotation * float3.Backward);
                var flat = new float3(along.x, 0f, along.z);
                if (flat.LengthSquared > 1e-8f)
                {
                    flat = flat.Normalized;
                    return LevelRotation(float3.Dot(flat, facing) < 0f ? -flat : flat);
                }
            }
            return LevelRotation(facing);
        }
    }

    // hips tracker, else avatar hips bone, else most of the way from feet to head and a little behind
    public float3 HipsPosition
    {
        get
        {
            if (TrackedPart(Input.BodyNode.Hips) is { } tracked)
                return tracked.GlobalPosition;
            if (WornBone(WornRig(), Input.BodyNode.Hips) is { } bone)
                return bone.GlobalPosition;
            var feet = FeetPosition;
            return feet + (HeadPosition - feet) * HipsUpFeetToHead - Slot.LocalVectorToGlobal(LocalHeadFacing() * HeadAheadOfFeet);
        }
        set => ShiftBy(value - HipsPosition);
    }

    public floatQ HipsRotation
        => TrackedPart(Input.BodyNode.Hips) is { } tracked ? tracked.GlobalRotation : LevelHeadRotation;

    // under the head on the root's floor plane, so a rig tipped in a seat tips this too
    public float3 GroundProjectedHeadPosition
    {
        get => Slot.LocalPointToGlobal(LocalGroundUnderHead());
        set => ShiftBy(value - GroundProjectedHeadPosition);
    }

    // head rotation with the tilt removed, level with the root
    public floatQ LevelHeadRotation => LevelRotation(LocalHeadFacing());

    // head forward flattened onto the root floor, root space, unit length. looking nearly straight up or down, the
    // head's up gives the heading instead
    private float3 LocalHeadFacing()
    {
        var head = HeadSlot;
        if (head == null || head.IsDestroyed)
            return float3.Backward;
        var look = Slot.GlobalRotationToLocal(head.GlobalRotation);
        var forward = look * float3.Backward;
        var flat = new float3(forward.x, 0f, forward.z);
        if (flat.LengthSquared < 1e-4f)
        {
            var top = look * float3.Up;
            flat = forward.y < 0f ? new float3(top.x, 0f, top.z) : new float3(-top.x, 0f, -top.z);
        }
        return flat.LengthSquared < 1e-8f ? float3.Backward : flat.Normalized;
    }

    private float3 LocalGroundUnderHead()
    {
        var head = Slot.GlobalPointToLocal(HeadPosition);
        return new float3(head.x, 0f, head.z);
    }

    // yaw about root up only, maps forward -Z onto a root-space floor direction
    private floatQ LevelRotation(float3 localFacing)
    {
        float yaw = MathF.Atan2(-localFacing.x, -localFacing.z);
        return (Slot.GlobalRotation * floatQ.AxisAngle(float3.Up, yaw)).Normalized;
    }

    // slot of the tracker on that body part while it's tracking, else null
    private Slot? TrackedPart(Input.BodyNode node)
    {
        foreach (var positioner in GetComponentsOfType<TrackedDeviceDriver>())
        {
            if (positioner.IsDestroyed || !positioner.IsTracking.Value
                || (positioner.PreferredNode.Value ?? positioner.Node.Value) != node)
                continue;
            var part = positioner.NodeRoot.Target;
            return part is { IsDestroyed: false } ? part : positioner.Slot;
        }
        return null;
    }

    private Avatar.HumanoidRig? WornRig()
    {
        var rig = GetRegisteredComponent<Avatar.AvatarIK>(static ik => ik.IsEquipped)?.Rig.Target;
        return rig is { IsDestroyed: false } ? rig : null;
    }

    private static Slot? WornBone(Avatar.HumanoidRig? rig, Input.BodyNode node)
        => rig?.TryGetBone(node) is { IsDestroyed: false } bone ? bone : null;

    // user size in world space whatever the root hangs from, a carriers space or a seat can be scaled
    public float GlobalScale
    {
        get => Slot.GlobalScale.x;
        set
        {
            // a delta outruns the position stream by frames and lands on the old place, watchers saw the body jump -xlinka
            if (IsLocalUserRoot && RootIsStreamed())
                Slot.SetGlobalScaleSilently(float3.One * value);
            else
                Slot.GlobalScale = float3.One * value;
        }
    }

    private const float ScaleSettleSeconds = 0.5f;
    private bool _scaleFieldKnown;
    private float3 _scaleOnField;
    private float3 _scaleLast;
    private float _scaleStill;

    // once the size stops changing the field catches up, for whoever reads it before any sample like a late joiner -xlinka
    private void SettleScaleField(float delta)
    {
        var now = Slot.LocalScale.Value;
        if (!_scaleFieldKnown)
        {
            _scaleFieldKnown = true;
            _scaleOnField = _scaleLast = now;
            return;
        }
        if (now == _scaleOnField)
        {
            _scaleLast = now;
            return;
        }
        if (now != _scaleLast)
        {
            _scaleLast = now;
            _scaleStill = 0f;
            return;
        }
        _scaleStill += delta;
        if (_scaleStill < ScaleSettleSeconds)
            return;
        _scaleOnField = now;
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        Slot.LocalScale.Value = now;
    }

    private StreamedTransform _rootStreamDriver = null!;

    // a StreamedTransform on the root slot is the transport so write turns silently or the rotation goes out on
    // stream and delta a frame apart. re-checks until found, its attached during the avatar build, then caches -xlinka
    private bool RootIsStreamed()
    {
        if (_rootStreamDriver == null || _rootStreamDriver.IsDestroyed)
            _rootStreamDriver = Slot?.GetComponent<StreamedTransform>()!;
        return _rootStreamDriver != null && !_rootStreamDriver.IsDestroyed;
    }

    private void WriteRootRotation(floatQ rotation)
    {
        if (RootIsStreamed())
            Slot.SetGlobalRotationSilently(rotation);
        else
            Slot.GlobalRotation = rotation;
    }

    private void WriteRootPosition(float3 position)
    {
        if (RootIsStreamed())
            Slot.SetGlobalPositionSilently(position);
        else
            Slot.GlobalPosition = position;
    }

    // under 0.01 mm the pivot correction is float noise, applying it would put a transform write and hook update on
    // the root every frame of mouse look
    private const float PivotCorrectionSq = 1e-10f;

    // moves the whole rig by an offset, same write path as its own movement
    public void ShiftBy(float3 offset)
    {
        if (Slot == null || offset.LengthSquared <= PivotCorrectionSq)
            return;
        WriteRootPosition(Slot.GlobalPosition + offset);
    }

    public void TurnBy(floatQ delta)
    {
        if (Slot == null)
            return;
        WriteRootRotation((delta * Slot.GlobalRotation).Normalized);
    }

    private float _scaleFrom;
    private float _scaleTarget;
    private float _scaleSeconds;
    private float _scaleElapsed;
    private bool _scaling;

    public void ScaleTo(float scale, float seconds)
    {
        if (!IsLocalUserRoot || Slot == null || !float.IsFinite(scale) || !float.IsFinite(seconds))
            return;
        var locomotion = Slot.GetComponent<LocomotionController>();
        scale = locomotion != null ? locomotion.ClampUserScale(scale)
            : World?.DataModelPermissions?.ClampScale(ActiveUser, scale) ?? scale;
        _scaleFrom = GlobalScale;
        _scaleTarget = scale;
        _scaleSeconds = MathF.Max(seconds, 0f);
        _scaleElapsed = 0f;
        _scaling = true;
        StepScale(0f);
    }

    private void StepScale(float delta)
    {
        if (Slot == null || Slot.IsDestroyed)
        {
            _scaling = false;
            return;
        }
        _scaleElapsed += delta;
        float t = _scaleSeconds <= 0f ? 1f : MathF.Min(_scaleElapsed / _scaleSeconds, 1f);
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
        var feet = FeetPosition;
        GlobalScale = t >= 1f ? _scaleTarget : _scaleFrom + (_scaleTarget - _scaleFrom) * t;
        var offset = feet - FeetPosition;
        if (offset.LengthSquared > PivotCorrectionSq)
            WriteRootPosition(Slot.GlobalPosition + offset);
        if (t >= 1f)
            _scaling = false;
    }

    public void RotateAroundHead(floatQ deltaRotation)
    {
        if (Slot == null)
            return;

        // resolve once, desktop look hits this every frame the mouse moves and HeadSlot is a registry walk. no head
        // yet while the rig builds pivots on the root, same as a plain rotation write
        var head = HeadSlot;
        var pivot = head != null ? head.GlobalPosition : Slot.GlobalPosition;

        WriteRootRotation((deltaRotation * Slot.GlobalRotation).Normalized);

        var offset = pivot - (head != null ? head.GlobalPosition : Slot.GlobalPosition);
        if (offset.LengthSquared > PivotCorrectionSq)
            WriteRootPosition(Slot.GlobalPosition + offset);
    }

    public void RotateYawAroundHead(float yawRadians)
    {
        if (System.Math.Abs(yawRadians) < 0.000001f)
            return;

        RotateAroundHead(floatQ.AxisAngle(PersonUp, yawRadians));
    }

    // turns the whole rig about a world point, same write path as its own movement
    public void TurnAbout(floatQ deltaRotation, float3 pivot)
    {
        if (Slot == null)
            return;
        var from = Slot.GlobalPosition;
        WriteRootRotation((deltaRotation * Slot.GlobalRotation).Normalized);
        ShiftBy(pivot + deltaRotation * (from - pivot) - from);
    }

    // user's up against gravity, world up when there's no walking body
    public float3 PersonUp
    {
        get
        {
            if (_character is not { IsDestroyed: false })
                _character = Slot?.GetComponent<CharacterController>();
            return _character?.Up ?? float3.Up;
        }
    }

    // rotation from world up onto PersonUp
    public floatQ PersonFrame
    {
        get
        {
            if (_character is not { IsDestroyed: false })
                _character = Slot?.GetComponent<CharacterController>();
            return _character?.UpFrame ?? floatQ.Identity;
        }
    }

    private CharacterController? _character;

    public bool ReceivedFirstPositionalData
    {
        get
        {
            if (HeadSlot != null)
            {
                var headPos = HeadSlot.LocalPosition.Value;
                var headRot = HeadSlot.LocalRotation.Value;
                if (headPos != float3.Zero || headRot != floatQ.Identity)
                    return true;
            }

            var headPositioner = HeadSlot?.GetComponent<TrackedDeviceDriver>();
            if (headPositioner != null)
                return headPositioner.IsTracking.Value;

            // desktop with no tracked head device counts as tracked
            if (ActiveUser != null && Engine.Current?.InputInterface != null)
            {
                var headDevice = Engine.Current.InputInterface.HeadDevice;
                return headDevice == null || !headDevice.IsTracked;
            }

            return false;
        }
    }

    // INITIALIZATION

    // called by UserSpawnPoint after attaching the component
    public void Initialize(User user)
    {
        if (user == null)
        {
            LumoraLogger.Error("UserRoot: Cannot initialize with null user");
            return;
        }

        TargetUser.Target = user;

        if (World?.IsAuthority == true)
        {
            // engine step not an edit, the social freeze refuses writes to anything the writer doesnt own -xlinka
            using (World.DataModelPermissions?.EnterSystemBypass())
                user.Root = this;
            LumoraLogger.Debug($"User: Registered UserRoot for authority user '{user.UserName.Value}'");
        }

        LumoraLogger.Debug($"UserRoot: Initialized for user '{user.UserName.Value}' (RefID: {user.ReferenceID})");
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Slot?.RegisterUserRoot(this);
        // a bodys scale and parent take no drives, world content copying a value onto a root would otherwise shrink a
        // visitor or hang them off furniture every bloody frame -xlinka
        if (Slot != null)
        {
            Slot.LocalScale.MarkNonDrivable();
            Slot.ParentSlotRef.MarkNonDrivable();
            // the host holds the role's size range too, otherwise a modified client writes any scale
            // it likes to its own root and the host passes it on to everyone -xlinka
            Slot.LocalScale.CheckInboundValues(ScaleWithinRole);
        }
        // host refuses remote writes aiming this unless from this root's own user. clearing is always allowed -xlinka
        ViewOverride.CheckRemoteSets(SentByOwnUser);
        RootOverride.CheckRemoteSets(SentByOwnUser);
    }

    private bool SentByOwnUser(User? sender, RefID _, Slot? __)
        => sender != null && ReferenceEquals(sender, TargetUser?.Target);

    private Networking.Sync.MessageValidity ScaleWithinRole(System.IO.BinaryReader reader)
    {
        var local = Networking.Sync.SyncCoder.Decode<float3>(reader);
        var user = ActiveUser;
        var permissions = World?.DataModelPermissions;
        if (user == null || permissions == null || !permissions.TryGetScaleBounds(user, out float min, out float max))
            return Networking.Sync.MessageValidity.Valid;
        float parent = Slot?.Parent?.GlobalScale.x ?? 1f;
        return InRange(local.x * parent, min, max) && InRange(local.y * parent, min, max) && InRange(local.z * parent, min, max)
            ? Networking.Sync.MessageValidity.Valid
            : Networking.Sync.MessageValidity.Conflict;
    }

    private static bool InRange(float scale, float min, float max)
        => float.IsFinite(scale) && (min <= 0f || scale >= min * 0.999f) && (max <= 0f || scale <= max * 1.001f);

    private readonly HashSet<Component> _registeredComponents = new();
    private readonly Dictionary<Type, IList> _perTypeComponents = new();

    internal void RegisterComponent(Component component)
    {
        if (component == null || !_registeredComponents.Add(component))
            return;

        var type = component.GetType();
        foreach (var kvp in _perTypeComponents)
        {
            if (kvp.Key.IsAssignableFrom(type))
                kvp.Value.Add(component);
        }
    }

    internal void UnregisterComponent(Component component)
    {
        if (component == null || !_registeredComponents.Remove(component))
            return;

        var type = component.GetType();
        foreach (var kvp in _perTypeComponents)
        {
            if (kvp.Key.IsAssignableFrom(type))
                kvp.Value.Remove(component);
        }
    }

    private List<T> GetComponentsOfType<T>() where T : class
    {
        if (_perTypeComponents.TryGetValue(typeof(T), out var existing))
            return (List<T>)existing;

        var list = new List<T>();
        foreach (var c in _registeredComponents)
        {
            if (c is T match)
                list.Add(match);
        }
        _perTypeComponents[typeof(T)] = list;
        return list;
    }

    public T GetRegisteredComponent<T>(Predicate<T> filter = null!) where T : class
    {
        foreach (var item in GetComponentsOfType<T>())
        {
            if (item is Component c && c.IsDestroyed) continue;
            if (filter == null || filter(item))
                return item;
        }
        return null!;
    }

    public void GetRegisteredComponents<T>(List<T> output, Predicate<T> filter = null!) where T : class
    {
        foreach (var item in GetComponentsOfType<T>())
        {
            if (item is Component c && c.IsDestroyed) continue;
            if (filter == null || filter(item))
                output.Add(item);
        }
    }

    public List<T> GetRegisteredComponents<T>(Predicate<T> filter = null!) where T : class
    {
        var list = new List<T>();
        GetRegisteredComponents(list, filter);
        return list;
    }

    public void ForeachRegisteredComponent<T>(Action<T> action) where T : class
    {
        foreach (var item in GetComponentsOfType<T>())
        {
            if (item is Component c && c.IsDestroyed) continue;
            action(item);
        }
    }

    public override void OnChanges()
    {
        base.OnChanges();

        if (TargetUser.Target == World?.LocalUser && !_isRegistered)
        {
            World.LocalUser.Root = this;
            _isRegistered = true;
            LumoraLogger.Debug($"UserRoot: Registered as Root for local user '{TargetUser.Target?.UserName?.Value}'");
        }

        if (TargetUser.Target != World?.LocalUser && _isRegistered)
        {
            if (World?.LocalUser?.Root == this)
            {
                World.LocalUser.Root = null!;
            }
            _isRegistered = false;
        }
    }

    public float3 GetGlobalPosition(UserNode node)
    {
        return node switch
        {
            UserNode.None => float3.Zero,
            UserNode.Root => Slot.GlobalPosition,
            UserNode.Head => HeadPosition,
            UserNode.View => ActiveViewOverride?.GlobalPosition ?? HeadPosition,
            UserNode.Body => BodySlot?.GlobalPosition ?? HipsPosition,
            UserNode.LeftHand => LeftHandSlot?.GlobalPosition ?? Slot.GlobalPosition,
            UserNode.RightHand => RightHandSlot?.GlobalPosition ?? Slot.GlobalPosition,
            UserNode.LeftFoot => LeftFootSlot?.GlobalPosition ?? Slot.GlobalPosition,
            UserNode.RightFoot => RightFootSlot?.GlobalPosition ?? Slot.GlobalPosition,
            UserNode.Hips => HipsPosition,
            UserNode.Feet => FeetPosition,
            UserNode.GroundProjectedHead => GroundProjectedHeadPosition,
            _ => throw new ArgumentException($"Invalid UserNode: {node}")
        };
    }

    public floatQ GetGlobalRotation(UserNode node)
    {
        return node switch
        {
            UserNode.None => floatQ.Identity,
            UserNode.Root => Slot.GlobalRotation,
            UserNode.Head => HeadRotation,
            UserNode.View => ActiveViewOverride?.GlobalRotation ?? HeadRotation,
            UserNode.Body => BodySlot?.GlobalRotation ?? HipsRotation,
            UserNode.LeftHand => LeftHandSlot?.GlobalRotation ?? Slot.GlobalRotation,
            UserNode.RightHand => RightHandSlot?.GlobalRotation ?? Slot.GlobalRotation,
            UserNode.LeftFoot => LeftFootSlot?.GlobalRotation ?? Slot.GlobalRotation,
            UserNode.RightFoot => RightFootSlot?.GlobalRotation ?? Slot.GlobalRotation,
            UserNode.Hips => HipsRotation,
            UserNode.Feet => FeetRotation,
            UserNode.GroundProjectedHead => LevelHeadRotation,
            _ => throw new ArgumentException($"Invalid UserNode: {node}")
        };
    }

    // flattened for locomotion
    public float3 HeadFacingDirection
    {
        get
        {
            floatQ headRot = HeadSlot?.GlobalRotation ?? Slot.GlobalRotation;
            // godot forward is -Z, float3.Backward, cheers. align the locomotion basis to it
            float3 forward = headRot * float3.Backward;
            float3 up = PersonUp;
            forward -= up * float3.Dot(forward, up);
            return forward.LengthSquared < 1e-6f ? PersonFrame * float3.Backward : forward.Normalized;
        }
    }

    public floatQ HeadFacingRotation
    {
        get
        {
            if (HeadSlot != null)
                return HeadSlot.GlobalRotation;
            return Slot.GlobalRotation;
        }
    }

    // moves the ROOT so the node lands on the point, see BODY POINTS for why not the node
    public void SetGlobalPosition(UserNode node, float3 position)
    {
        if (Slot == null || node == UserNode.None)
            return;
        if (node == UserNode.Root)
            WriteRootPosition(position);
        else
            ShiftBy(position - GetGlobalPosition(node));
    }

    // rotates the root, every other body node is rewritten each frame by its driver, tracking or IK
    // pinning the nodes position across the turn stops the rig swinging - xlinka
    public void SetGlobalRotation(UserNode node, floatQ rotation)
    {
        if (Slot == null || node == UserNode.None)
            return;

        var current = GetGlobalRotation(node);
        var delta = (rotation * current.Inverse).Normalized;

        var pivot = GetGlobalPosition(node);
        WriteRootRotation((delta * Slot.GlobalRotation).Normalized);
        var moved = pivot - GetGlobalPosition(node);
        if (moved.LengthSquared > PivotCorrectionSq)
            WriteRootPosition(Slot.GlobalPosition + moved);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        EnsurePrimaryListener();
        // after the ear, the voice output excludes it and that list is filled once
        EnsureVoiceOutput();

        Slot.SetLocallyHidden(ActiveUser?.IsBlockedByMe == true);

        _awayLook.Tick(this);
        _voicePresence.Tick(this);

        if (_scaling)
            StepScale(delta);
        if (IsLocalUserRoot)
            SettleScaleField(delta);

        // userspace's pointer rig reads its devices from the focused world's space, lift included
        if (IsLocalUserRoot && World is { IsUserspace: false })
            SetSeatedLift(Input.SeatedMode.Lift);

        // a position nothing can stand at, a consented user can type one in, only the owners machine acts and the
        // body is rebuilt and lands back at spawn
        // never userspace's pointer rig, it mirrors the focused root so it ends up out there too and binning it takes
        // every dash click with it -xlinka
        if (IsLocalUserRoot && World is { IsUserspace: false } && !CanStand(Slot.GlobalPosition, Slot.GlobalRotation))
        {
            LumoraLogger.Warn($"UserRoot: root at {Slot.GlobalPosition}, nowhere to stand; building it again");
            using var gone = World?.DataModelPermissions?.EnterSystemBypass();
            Slot.Destroy();
            return;
        }

        // every peer, remote roots included, through throwing setters. a denial throws every bloody frame so bypass
        // the gate -xlinka
        var scale = Slot.Scale;
        if (scale.x <= 0 || scale.y <= 0 || scale.z <= 0 ||
            float.IsNaN(scale.x) || float.IsNaN(scale.y) || float.IsNaN(scale.z) ||
            float.IsInfinity(scale.x) || float.IsInfinity(scale.y) || float.IsInfinity(scale.z))
        {
            LumoraLogger.Warn($"UserRoot: Invalid scale detected ({scale}), resetting to (1,1,1)");
            using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
            Slot.LocalScale.Value = float3.One;
        }

        // uniform in world space not local, a root under a squashed space keeps its own shape
        var size = Slot.GlobalScale;
        if (System.Math.Abs(size.x - size.y) > 0.0001f || System.Math.Abs(size.y - size.z) > 0.0001f)
        {
            var avgScale = (size.x + size.y + size.z) / 3f;
            using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
            Slot.GlobalScale = float3.One * avgScale;
        }

        // a root already outside its roles range, a role changed or a size from before, the host pulls back in
        if (World is { IsAuthority: true } && !IsLocalUserRoot && ActiveUser is { } owner
            && World.DataModelPermissions is { } rights && rights.TryGetScaleBounds(owner, out _, out _))
        {
            float now = Slot.GlobalScale.x;
            float held = rights.ClampScale(owner, now);
            if (held != now && float.IsFinite(held))
            {
                using var bypass = rights.EnterSystemBypass();
                Slot.GlobalScale = float3.One * held;
            }
        }
    }

    private const float FarthestStanding = 100000f;

    internal static bool CanStand(in float3 at, in floatQ turn)
        => float.IsFinite(at.x) && float.IsFinite(at.y) && float.IsFinite(at.z)
            && MathF.Abs(at.x) <= FarthestStanding && MathF.Abs(at.y) <= FarthestStanding && MathF.Abs(at.z) <= FarthestStanding
            && float.IsFinite(turn.x) && float.IsFinite(turn.y) && float.IsFinite(turn.z) && float.IsFinite(turn.w);

    public override void OnDestroy()
    {
        LumoraLogger.Debug($"UserRoot: Destroying UserRoot for user '{ActiveUser?.UserName.Value ?? "Unknown"}'");

        Slot?.UnregisterUserRootHierarchy(this);

        // world disposal disposes users before slots/components so the Root setter is invalid by then
        if (World?.IsDisposed != true && _isRegistered && World?.LocalUser?.Root == this)
        {
            World.LocalUser.Root = null!;
        }
        _isRegistered = false;

        _primaryListener = null!;
        _voiceStream = null!;
        _voiceOutput = null!;
        _voiceWired = false;
        _cachedHeadSlot = null!;
        _cachedBodySlot = null!;
        _cachedLeftHandSlot = null!;
        _cachedRightHandSlot = null!;
        _cachedLeftFootSlot = null!;
        _cachedRightFootSlot = null!;

        // a part that outlives the root, an avatar left in the world, goes back to its own materials
        _awayLook.Clear();
        _voicePresence.Clear();

        base.OnDestroy();
    }

    // see AwayLook, plain local state, not a member
    private readonly AwayLook _awayLook = new();

    // see VoicePresence, plain local state like the away look
    private readonly VoicePresence _voicePresence = new();

    internal VoicePresence VoicePresence => _voicePresence;
}
