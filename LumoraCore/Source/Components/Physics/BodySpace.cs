// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// the simulating machine writes the pose relative to the chosen space and every machine turns it into a local pose
// against its own parent, so a parent that lags on another screen never drags the body. the local pose is only
// synced when this starts or ends - xlinka
internal sealed class BodySpace
{
    [Flags]
    public enum Parts
    {
        None = 0,
        Position = 1,
        Rotation = 2,
        Scale = 4,
    }

    private readonly RigidBody _body;
    private Slot? _space;
    private float3 _position;
    private floatQ _rotation = floatQ.Identity;
    private float3 _scale = float3.One;
    private bool _known;

    // local pose as last written here, any other value means another writer moved the slot
    private float3 _ownPosition;
    private floatQ _ownRotation;
    private float3 _ownScale;
    private bool _own;

    // world pose after that write, needed once more when the space goes away
    private float3 _atPosition;
    private floatQ _atRotation;
    private float3 _atScale;

    // moved by hand on a machine that doesnt simulate it, left alone until the simulating one sends a new pose
    private bool _yields;
    private double _yieldsUntil;
    private ulong _heard;

    public BodySpace(RigidBody body) => _body = body;

    public bool Active => _space is { IsDestroyed: false } && _known;

    public Slot? Space => Active ? _space : null;

    public Parts With => (Parts)_body.SpaceNowParts.Value;

    private Slot Slot => _body.Slot;

    // the chosen space when it would lead back to this body, null when its fine or not set
    public static Slot? Refused(RigidBody body)
        => body.SimulationSpace.Target is { IsDestroyed: false } space && LeadsBack(space, body) ? space : null;

    private static Parts Asked(RigidBody body)
        => (body.SpacePosition.Value ? Parts.Position : Parts.None) | (body.SpaceRotation.Value ? Parts.Rotation : Parts.None)
            | (body.SpaceScale.Value ? Parts.Scale : Parts.None);

    // simulated, asleep or not. a normal grab parents it to the hand so that doesnt count
    private static bool Runs(RigidBody body)
        => !body.IsDestroyed && body.Enabled.Value && !body.IsKinematic.Value && body.Slot is { IsDestroyed: false, IsActive: true } slot
            && !slot.LocalPosition.IsDriven && !slot.LocalRotation.IsDriven
            && slot.GetComponent<Grabbable>() is not { IsDestroyed: false, IsGrabbed: true, HeldWithPhysics.Value: false };

    private Slot? Wanted(out Parts parts)
    {
        parts = Asked(_body);
        var space = _body.SimulationSpace.Target;
        if (space == null || space.IsDestroyed || parts == Parts.None || !Runs(_body) || LeadsBack(space, _body))
            return null;
        return space;
    }

    // walks up from the space through parents and other bodies spaces. true when it gets to this
    // body, which would then follow itself
    private static bool LeadsBack(Slot space, RigidBody self)
    {
        int steps = 0;
        for (var at = space; at != null && steps < 1024; steps++)
        {
            if (ReferenceEquals(at, self.Slot))
                return true;
            if (at.GetComponent<RigidBody>() is { IsDestroyed: false } body && Asked(body) != Parts.None
                && body.SimulationSpace.Target is { IsDestroyed: false } next)
            {
                // that body still follows its parent for parts its space doesnt cover, and for everything once it stops
                if (at.Parent is { } above && (ReferenceEquals(above, self.Slot) || above.IsDescendantOf(self.Slot)))
                    return true;
                at = next;
                continue;
            }
            at = at.Parent;
        }
        return steps >= 1024;
    }

    // true when it moved anything
    public bool Settle()
    {
        if (_body.IsDestroyed || Slot is not { IsDestroyed: false })
            return false;
        bool moved = Follow();
        if (!_body.IsSimulationOwner)
            return moved;
        var wanted = Wanted(out var parts);
        var held = _body.SpaceNow.Target;
        if (ReferenceEquals(wanted, held) && (wanted == null ? _body.SpaceNow.Value.IsNull : parts == With))
            return moved;
        if (!MayWrite)
            return moved;
        if (wanted != null)
            Enter(wanted, parts);
        else
            Leave();
        _body.RunApplyChanges();
        return true;
    }

    private bool MayWrite => _body.World is { } world
        && (world.IsAuthority || world.DataModelPermissions?.SocialLock != true || ReferenceEquals(_body.SimulatingUser.Target, world.LocalUser) || _body.IsLocalElement
            || Slot.GrabSurface?.CurrentHolder is User holder && ReferenceEquals(holder, world.LocalUser));

    private void Enter(Slot space, Parts parts)
    {
        var position = Slot.GlobalPosition;
        var rotation = Slot.GlobalRotation;
        var scale = Slot.GlobalScale;
        using (_body.World?.DataModelPermissions?.EnterSystemBypass())
        {
            _body.SpaceNow.Target = space;
            _body.SpaceNowParts.Value = (int)parts;
            Watch(space);
            Take(position, rotation, scale);
        }
        Own();
    }

    // ends the space. keeps the world pose and syncs it as a normal local pose
    private void Leave()
    {
        var position = _own ? _atPosition : Slot.GlobalPosition;
        var rotation = _own ? _atRotation : Slot.GlobalRotation;
        bool sized = (With & Parts.Scale) != 0;
        var scale = _own && sized ? _atScale : Slot.GlobalScale;
        using (_body.World?.DataModelPermissions?.EnterSystemBypass())
        {
            _body.SpaceNow.Target = null!;
            Watch(null);
            _own = _known = false;
            var parent = Slot.Parent;
            Slot.LocalPosition.ForceSet(parent != null ? parent.GlobalPointToLocal(position) : position);
            Slot.LocalRotation.ForceSet(parent != null ? (parent.GlobalRotation.Inverse * rotation).Normalized : rotation);
            if (sized)
                Slot.LocalScale.ForceSet(parent != null ? Over(scale, parent.GlobalScale) : scale);
        }
    }

    // turns the world pose into a pose in the space and syncs that
    private void Take(in float3 position, in floatQ rotation, in float3 scale)
    {
        _position = From(Parts.Position) is { } place ? place.GlobalPointToLocal(position) : position;
        _rotation = From(Parts.Rotation) is { } turn ? (turn.GlobalRotation.Inverse * rotation).Normalized : rotation;
        _scale = From(Parts.Scale) is { } size ? Over(scale, size.GlobalScale) : scale;
        _known = true;
        _atPosition = position;
        _atRotation = rotation;
        _atScale = scale;
        if (!MayWrite)
            return;
        Send(_body.PositionInSpace, _position);
        Send(_body.RotationInSpace, _rotation);
        if ((With & Parts.Scale) != 0)
            Send(_body.ScaleInSpace, _scale);
    }

    private static void Send<T>(Sync<T> field, T value)
    {
        if (!field.SetSimulatedValue(value))
            field.Value = value;
    }

    private Slot? From(Parts part) => (With & part) != 0 ? _space : Slot.Parent;

    private static float3 Over(in float3 a, in float3 b) => new(b.x == 0f ? a.x : a.x / b.x, b.y == 0f ? a.y : a.y / b.y, b.z == 0f ? a.z : a.z / b.z);

    private static float3 Times(in float3 a, in float3 b) => new(a.x * b.x, a.y * b.y, a.z * b.z);

    // works the local pose out from the space, never synced
    private bool Follow()
    {
        var space = _body.SpaceNow.Target;
        if (space is null or { IsDestroyed: true })
        {
            if (_space != null)
            {
                Watch(null);
                _known = false;
                // the simulating machine still needs the last pose, Leave uses it next
                if (!_body.IsSimulationOwner)
                    _own = false;
                _body.RunApplyChanges();
            }
            return false;
        }
        ulong heard = _body.PositionInSpace.Version + _body.RotationInSpace.Version + _body.ScaleInSpace.Version;
        bool news = heard != _heard;
        _heard = heard;
        bool fresh = !ReferenceEquals(space, _space);
        if (fresh)
        {
            Watch(space);
            _own = false;
            _yields = false;
        }
        if (!_body.IsSimulationOwner || fresh)
            Read();
        if (fresh)
            _body.RunApplyChanges();
        if (!_known)
            return false;

        if (_own && PutElsewhere())
        {
            if (_body.IsSimulationOwner)
            {
                Take(Slot.GlobalPosition, Slot.GlobalRotation, Slot.GlobalScale);
                Own();
                return true;
            }
            if (!news)
            {
                _yields = true;
                _yieldsUntil = (_body.World?.Time.TotalTime ?? 0d) + 1.5;
                Own();
                return false;
            }
        }
        if (_yields)
        {
            if (!news && (_body.World?.Time.TotalTime ?? 0d) < _yieldsUntil)
                return false;
            _yields = false;
        }
        return Place();
    }

    private void Read()
    {
        _position = _body.PositionInSpace.Value;
        _rotation = _body.RotationInSpace.Value;
        _scale = _body.ScaleInSpace.Value;
        _known = _rotation.x * _rotation.x + _rotation.y * _rotation.y + _rotation.z * _rotation.z + _rotation.w * _rotation.w > 0.5f;
    }

    private bool Place()
    {
        var parent = Slot.Parent;
        var position = From(Parts.Position)?.LocalPointToGlobal(_position) ?? _position;
        var rotation = (From(Parts.Rotation) is { } turn ? turn.GlobalRotation * _rotation : _rotation).Normalized;
        _atPosition = position;
        _atRotation = rotation;
        var localPosition = (With & Parts.Position) == 0 ? _position : parent != null ? parent.GlobalPointToLocal(position) : position;
        var localRotation = (With & Parts.Rotation) == 0 ? _rotation : parent != null ? (parent.GlobalRotation.Inverse * rotation).Normalized : rotation;
        bool moved = false;
        if (!(float.IsFinite(localPosition.x) && float.IsFinite(localPosition.y) && float.IsFinite(localPosition.z) && float.IsFinite(localRotation.w)))
            return false;
        // converting through the parent and back isnt exact, writing the tiny differences makes a still body jitter
        if (Apart(localPosition, Slot.LocalPosition.Value))
        {
            Slot.LocalPosition.SetDrivenValueLocal(localPosition);
            moved = true;
        }
        if (Apart(localRotation, Slot.LocalRotation.Value))
        {
            Slot.LocalRotation.SetDrivenValueLocal(localRotation);
            moved = true;
        }
        if ((With & Parts.Scale) != 0 && _space != null)
        {
            var scale = Times(_space.GlobalScale, _scale);
            _atScale = scale;
            var localScale = parent != null ? Over(scale, parent.GlobalScale) : scale;
            if (Apart(localScale, Slot.LocalScale.Value))
            {
                Slot.LocalScale.SetDrivenValueLocal(localScale);
                moved = true;
            }
        }
        Own();
        return moved;
    }

    private static bool Apart(in float3 a, in float3 b)
    {
        float most = MathF.Max(MathF.Abs(a.x - b.x), MathF.Max(MathF.Abs(a.y - b.y), MathF.Abs(a.z - b.z)));
        float size = MathF.Max(1f, MathF.Max(MathF.Abs(a.x), MathF.Max(MathF.Abs(a.y), MathF.Abs(a.z))));
        return most > size * 5e-7f;
    }

    private static bool Apart(in floatQ a, in floatQ b)
    {
        float sign = floatQ.Dot(a, b) < 0f ? -1f : 1f;
        return MathF.Max(MathF.Max(MathF.Abs(a.x - b.x * sign), MathF.Abs(a.y - b.y * sign)), MathF.Max(MathF.Abs(a.z - b.z * sign), MathF.Abs(a.w - b.w * sign))) > 5e-7f;
    }

    private void Own()
    {
        _own = true;
        _ownPosition = Slot.LocalPosition.Value;
        _ownRotation = Slot.LocalRotation.Value;
        _ownScale = Slot.LocalScale.Value;
    }

    private bool PutElsewhere()
        => Slot.LocalPosition.Value != _ownPosition || Slot.LocalRotation.Value != _ownRotation
            || ((With & Parts.Scale) != 0 && Slot.LocalScale.Value != _ownScale);

    public void Write(in float3 position, in floatQ rotation)
    {
        if (_own && PutElsewhere())
            return;
        Take(position, rotation, Slot.GlobalScale);
        Place();
    }

    // when the space moves the hook has to carry its stored pose along
    private void Watch(Slot? space)
    {
        if (ReferenceEquals(space, _space))
            return;
        if (_space != null)
            _space.WorldTransformChanged -= OnSpaceMoved;
        _space = space;
        if (space != null)
            space.WorldTransformChanged += OnSpaceMoved;
    }

    private void OnSpaceMoved(Slot _)
    {
        Settle();
        _body.TellSpaceMoved();
    }

    // the parent moved, parts of the pose that dont follow it stay put
    public void OnOwnMoved()
    {
        Settle();
        if (Active && (With & (Parts.Position | Parts.Rotation)) != (Parts.Position | Parts.Rotation))
            _body.TellSpaceMoved();
    }

    public void Gone() => Watch(null);

    public RigidBody.SpaceMark Mark() => new(From(Parts.Position), From(Parts.Rotation));

    // settled right before and right after the bodies are stepped. a body can follow
    // another one, so repeat until nothing moves
    private bool _listed;

    public void List(World world)
    {
        if (_listed)
            return;
        _listed = true;
        (world.Physics.Spaces ??= new List<BodySpace>()).Add(this);
    }

    internal static void SettleAll(List<BodySpace> bodies)
    {
        for (int i = bodies.Count - 1; i >= 0; i--)
        {
            var one = bodies[i];
            if (!one._body.IsDestroyed && (one._space != null || !one._body.SimulationSpace.Value.IsNull || !one._body.SpaceNow.Value.IsNull))
                continue;
            one._listed = false;
            bodies.RemoveAt(i);
        }
        for (int pass = 0; pass < 4; pass++)
        {
            bool moved = false;
            for (int i = 0; i < bodies.Count; i++)
                moved |= bodies[i].Settle();
            if (!moved)
                return;
        }
    }
}
