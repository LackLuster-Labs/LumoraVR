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

    // on watchers an owner write holds until a sample newer than it arrives, any other write holds till the owner resends
    // the owner echoes accepted outside writes with its own timestamp - xlinka
    private bool _driving;
    private bool _echoPosition;
    private bool _echoRotation;
    private bool _echoScale;

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.LocalPosition.OnValueChange += PositionWritten;
        Slot.LocalRotation.OnValueChange += RotationWritten;
        Slot.LocalScale.OnValueChange += ScaleWritten;
    }

    public override void OnDestroy()
    {
        if (Slot is { } slot)
        {
            slot.LocalPosition.OnValueChange -= PositionWritten;
            slot.LocalRotation.OnValueChange -= RotationWritten;
            slot.LocalScale.OnValueChange -= ScaleWritten;
        }
        base.OnDestroy();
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
            ApplyRemoteStreams();
        }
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
        }
        finally
        {
            _driving = false;
        }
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
