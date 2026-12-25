// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Streams;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
[DefaultUpdateOrder(-10000)]
public class StreamedTransform : Component
{
    public readonly SyncRef<Float3ValueStream> PositionStream = null!;
    public readonly SyncRef<FloatQValueStream> RotationStream = null!;

    public User? User
    {
        get
        {
            var posTarget = PositionStream?.Target;
            if (posTarget != null) return posTarget.Owner;

            var rotTarget = RotationStream?.Target;
            if (rotTarget != null) return rotTarget.Owner;

            return null;
        }
    }

    private int _rootStructure = -1;
    private bool _isRoot;
    private Float3ValueStream? _rootScale;

    // scaling about the feet moves the root metres, sent apart the size lands on the wrong position and watchers see
    // the body jump -xlinka
    private Float3ValueStream? RootScale(User user)
    {
        // the driver can start updating before the body component turns up
        if (_rootStructure != Slot.StructureEpoch)
        {
            _rootStructure = Slot.StructureEpoch;
            _isRoot = Slot.GetComponent<UserRoot>() != null;
        }
        if (!_isRoot)
            return null;
        if (_rootScale == null || _rootScale.Owner != user)
            _rootScale = user.GetRootScaleStream();
        return _rootScale;
    }

    // on watchers any other write holds till the owner resends, the owner echoes accepted outside writes with its own
    // timestamp - xlinka
    private bool _driving;
    private bool _echoPosition;
    private bool _echoRotation;
    private bool _echoScale;

    // AN OWNER'S OWN WRITE IS ONE MORE SAMPLE
    // held until a newer sample, an owner moving itself by field every frame (a script driving its own body) cleared the
    // samples on every delta, so watchers saw it hop between the write shown at once and the stream played late, 14% of
    // frames stuck and 7% doubled. it goes in with the stream's samples at the owner's time and plays on the same clock,
    // a teleport written that way still steps where the stream would. LUMORA_WRITE_SAMPLES=0 holds them like any write
    // -xlinka
    private static readonly bool OwnerWritesPlay = System.Environment.GetEnvironmentVariable("LUMORA_WRITE_SAMPLES") != "0";
    // a write landing between the update and the late update shows its moment a frame early, the late update puts the
    // played value back
    private bool _playedOver;
    // the owner time a new parent came in at. every kept sample is a place under the old parent, a seat taken or left
    // has to clear them and hold, played on they'd glide the body across from the old space for the whole lag
    private double _reparentedAt = double.NaN;

    // SEAT HANDOVERS DON'T JUMP OR STOP
    // a seated body rides the seat's delta as it lands, a walking one plays its stream about 100 ms later. sitting on a
    // moving seat jumped the body 15 cm forward and standing froze it 12 frames while the late clock caught up. the
    // streams start over at the owner's time of the new parent and play on from there, easing back onto the clock, and
    // what's left of the jump is carried and let go over CarrySeconds. a move past CarryMost still lands at once, like a
    // far seat or a stand-up spot. a body thinned to a few samples a second, far off or out of view, still crawls for a
    // tenth of a second on standing, nothing newer than the stand has come in yet. LUMORA_SEAT_HANDOVER=0 holds like
    // before -xlinka
    private static readonly bool SeatHandover = System.Environment.GetEnvironmentVariable("LUMORA_SEAT_HANDOVER") != "0";
    private const float CarryMost = 0.5f;
    private const double CarrySeconds = 0.4;
    // world place shown last frame, what a handover starts its carry from
    private float3 _shownAt;
    private bool _shown;
    private bool _carryPending;
    private float3 _carryFrom;
    private float3 _carry;
    private double _carryAt;

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.LocalPosition.OnValueChange += PositionWritten;
        Slot.LocalRotation.OnValueChange += RotationWritten;
        Slot.LocalScale.OnValueChange += ScaleWritten;
        Slot.OnParentChanged += Reparented;
    }

    public override void OnDestroy()
    {
        if (Slot is { } slot)
        {
            slot.LocalPosition.OnValueChange -= PositionWritten;
            slot.LocalRotation.OnValueChange -= RotationWritten;
            slot.LocalScale.OnValueChange -= ScaleWritten;
            slot.OnParentChanged -= Reparented;
        }
        base.OnDestroy();
    }

    private void Reparented(Slot slot, Slot from, Slot to)
    {
        if (!OwnerWritesPlay || _driving || User is not { IsLocal: false } user)
            return;
        byte author = RefIDConstants.RESERVED_BYTE;
        double time = 0;
        bool fromWire = World?.Session?.Sync is { } sync && sync.ApplyingWrite(out author, out time);
        if (!fromWire && !slot.ParentSlotRef.IsSyncDirty)
            return;
        double ownerTime = fromWire && author == user.ReferenceID.GetUserByte() && time > 0 ? time : double.NaN;
        if (SeatHandover && !double.IsNaN(ownerTime) && Handover(user, ownerTime))
            return;
        _reparentedAt = ownerTime;
        PositionStream?.Target?.HoldWritten(Slot.LocalPosition.Value, ownerTime);
        RotationStream?.Target?.HoldWritten(Slot.LocalRotation.Value, ownerTime);
        RootScale(user)?.HoldWritten(Slot.LocalScale.Value, ownerTime);
    }

    // SYNC THREAD. a place, turn or size written in the same batch lands as the same moment and replaces what the
    // stream started over with, whichever of them the batch applies first
    private bool Handover(User user, double ownerTime)
    {
        var position = PositionStream?.Target;
        var rotation = RotationStream?.Target;
        if (position == null || !position.RestartAt(Slot.LocalPosition.Value, ownerTime))
            return false;
        position.PlayFrom(ownerTime);
        if (rotation != null)
        {
            if (rotation.RestartAt(Slot.LocalRotation.Value, ownerTime))
                rotation.PlayFrom(ownerTime);
            else
                rotation.HoldWritten(Slot.LocalRotation.Value, ownerTime);
        }
        if (RootScale(user) is { } scale)
        {
            if (scale.RestartAt(Slot.LocalScale.Value, ownerTime))
                scale.PlayFrom(ownerTime);
            else
                scale.HoldWritten(Slot.LocalScale.Value, ownerTime);
        }
        _reparentedAt = double.NaN;
        _carryPending = _shown;
        _carryFrom = _shownAt;
        _playedOver = true;
        return true;
    }

    private void PositionWritten(IField<float3> field)
    {
        if (!_driving && Written(PositionStream?.Target, Slot.LocalPosition.Value, Slot.LocalPosition.IsSyncDirty))
            _echoPosition = true;
    }

    private void RotationWritten(IField<floatQ> field)
    {
        if (!_driving && Written(RotationStream?.Target, Slot.LocalRotation.Value, Slot.LocalRotation.IsSyncDirty))
            _echoRotation = true;
    }

    private void ScaleWritten(IField<float3> field)
    {
        if (!_driving && User is { } user && Written(RootScale(user), Slot.LocalScale.Value, Slot.LocalScale.IsSyncDirty))
            _echoScale = true;
    }

    // true on the owner when the write came from anyone else and goes back out as ours
    private bool Written<T>(ValueStream<T>? stream, T value, bool dirty)
    {
        var owner = stream?.Owner;
        if (stream == null || owner == null)
            return false;
        byte author = RefIDConstants.RESERVED_BYTE;
        double time = 0;
        bool fromWire = World?.Session?.Sync is { } sync && sync.ApplyingWrite(out author, out time);
        byte ownerByte = owner.ReferenceID.GetUserByte();
        if (stream.IsLocal)
            return fromWire && author != ownerByte;
        if (fromWire && OwnerWritesPlay && author == ownerByte && time > 0 && time != _reparentedAt
            && stream.KeepWritten(value, time))
        {
            _playedOver = true;
            return false;
        }
        if (fromWire)
            stream.HoldWritten(value, author == ownerByte && time > 0 ? time : double.NaN);
        else if (dirty)
            stream.HoldWritten(value, double.NaN);
        return false;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var currentUser = User;
        if (currentUser == null)
            return;

        if (currentUser.IsLocal)
        {
            UpdateLocalStreams();
        }
        else
        {
            _playedOver = false;
            ApplyRemoteStreams();
        }
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (!_playedOver)
            return;
        _playedOver = false;
        if (User is { IsLocal: false })
            ApplyRemoteStreams();
    }

    private void UpdateLocalStreams()
    {
        var positionStream = PositionStream?.Target;
        var rotationStream = RotationStream?.Target;

        if (positionStream != null && positionStream.IsLocal)
        {
            var position = Slot.LocalPosition.Value;
            positionStream.Value = position;
        }

        if (rotationStream != null && rotationStream.IsLocal)
        {
            var rotation = Slot.LocalRotation.Value;
            rotationStream.Value = rotation;
        }

        if (User is { } user && RootScale(user) is { } scaleStream)
            scaleStream.Value = Slot.LocalScale.Value;

        if (_echoPosition)
        {
            _echoPosition = false;
            Slot.LocalPosition.InvalidateSyncElement();
        }
        if (_echoRotation)
        {
            _echoRotation = false;
            Slot.LocalRotation.InvalidateSyncElement();
        }
        if (_echoScale)
        {
            _echoScale = false;
            Slot.LocalScale.InvalidateSyncElement();
        }
    }

    private void ApplyRemoteStreams()
    {
        _driving = true;
        try
        {
            ApplyRemoteStreamValues();
            if (SeatHandover)
                CarryOver();
        }
        finally
        {
            _driving = false;
        }
    }

    private void CarryOver()
    {
        double now = World?.TotalTime ?? 0.0;
        if (_carryPending)
        {
            _carryPending = false;
            var off = _carryFrom - Slot.GlobalPosition;
            float length = off.Length;
            _carry = length > 1e-4f && length <= CarryMost ? off : float3.Zero;
            _carryAt = now;
        }
        if (_carry.LengthSquared > 0f)
        {
            double left = 1.0 - (now - _carryAt) / CarrySeconds;
            if (left > 0.0)
            {
                // the same write the stream just made, the observer's own gate would refuse it
                using var bypass = World?.DataModelPermissions?.EnterSystemBypass();
                Slot.SetGlobalPositionSilently(Slot.GlobalPosition + _carry * (float)left);
            }
            else
            {
                _carry = float3.Zero;
            }
        }
        _shownAt = Slot.GlobalPosition;
        _shown = true;
    }

    // metres a second at a size of one, scaled with the body. a root sample further from the one before than this,
    // and several times the step before it, is a teleport, see Float3ValueStream.Jumps - xlinka
    private const float JumpSpeed = 30f;

    private void ApplyRemoteStreamValues()
    {
        var positionStream = PositionStream?.Target;
        var rotationStream = RotationStream?.Target;
        if (positionStream != null && User is { } owner)
        {
            var bodyScale = RootScale(owner);
            if (_isRoot)
            {
                positionStream.JumpSpeed = JumpSpeed * System.MathF.Max(System.MathF.Abs(Slot.LocalScale.Value.x), 1e-3f);
                if (rotationStream != null)
                    rotationStream.StepsWithBody = true;
                if (bodyScale != null)
                    bodyScale.StepsWithBody = true;
            }
        }

        // remote streamed pose, the writes actor resolves to the observer so GuestRole denies it and the avatar
        // freezes solid. the host validated the stream upstream so bypass the per-actor gate - xlinka
        using var bypass = World?.DataModelPermissions?.EnterSystemBypass();

        // non-finite position, skip ONLY the position, dont return, that skips the rotation below and stalls the
        // remote avatars facing on one glitched sample, ffs -xlinka
        if (positionStream != null && positionStream.HasValidData)
        {
            var position = positionStream.Value;
            // skip while a local write is still waiting to go out like a consented user moving them, the stream would
            // put the old position back over it and theyd never move -xlinka
            if (!Slot.LocalPosition.IsSyncDirty && float.IsFinite(position.x) && float.IsFinite(position.y) && float.IsFinite(position.z))
                Slot.LocalPosition.SetValueSilently(position, change: true);
        }

        if (User is { } user && RootScale(user) is { HasValidData: true } scaleStream && !Slot.LocalScale.IsSyncDirty)
        {
            var scale = scaleStream.Value;
            if (scale != Slot.LocalScale.Value && scale.x > 0f && scale.y > 0f && scale.z > 0f)
                Slot.LocalScale.SetValueSilently(scale, change: true);
        }

        if (rotationStream != null && rotationStream.HasValidData && !Slot.LocalRotation.IsSyncDirty)
        {
            var rotation = rotationStream.Value;

            if (!float.IsFinite(rotation.x) || !float.IsFinite(rotation.y) ||
                !float.IsFinite(rotation.z) || !float.IsFinite(rotation.w))
                return;

            float lengthSq = rotation.x * rotation.x + rotation.y * rotation.y +
                             rotation.z * rotation.z + rotation.w * rotation.w;
            if (lengthSq < 0.0001f)
                return;

            Slot.LocalRotation.SetValueSilently(rotation, change: true);
        }
    }
}
