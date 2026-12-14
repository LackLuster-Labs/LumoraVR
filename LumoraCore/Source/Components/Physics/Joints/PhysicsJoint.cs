// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components;

// the joint frame is Anchor in this slots space with its up turned onto Axis. the connected frame is where that frame
// sat on the other body, a characters root, or in the world, when it was connected, so the bodies hold the pose they
// were linked in. a character only pulls, nothing pulls it back
// only the machine simulating every body it links solves it, see JointGraph and SimulationAuthority - xlinka
public abstract class PhysicsJoint : ImplementableComponent
{
    // empty links to the world
    public readonly SyncRef<RigidBody> ConnectedBody;

    // the pivot, in this slots space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Anchor;

    // hinge and twist axis, slide direction, in this slots space
    public readonly Sync<float3> Axis;

    // the joint frame as it sat in the connected bodys or characters space, world space without one. set on connecting
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> ConnectedAnchor;
    public readonly Sync<floatQ> ConnectedRotation;

    public readonly Sync<bool> CollideConnected;

    // a persons character as the other end, held to their root like a body only they move. a named body wins over it
    public readonly SyncRef<CharacterController> ConnectedCharacter;

    protected PhysicsJoint()
    {
        ConnectedBody = new SyncRef<RigidBody>(this);
        Anchor = new Sync<float3>(this, float3.Zero);
        Axis = new Sync<float3>(this, float3.Up);
        ConnectedAnchor = new Sync<float3>(this, float3.Zero);
        ConnectedRotation = new Sync<floatQ>(this, floatQ.Identity);
        CollideConnected = new Sync<bool>(this, false);
        ConnectedCharacter = new SyncRef<CharacterController>(this);
    }

    public RigidBody? Body => _body is { IsDestroyed: false } body ? body : RigidBody.Above(Slot);

    // the other body, null for the world
    public RigidBody? Connected
    {
        get
        {
            var other = ConnectedBody.Target;
            if (other == null || other.IsDestroyed || ReferenceEquals(other, Body))
                return null;
            return other;
        }
    }

    // the character at the other end, only while no body is named
    public CharacterController? Character
    {
        get
        {
            if (ConnectedBody.Value != RefID.Null)
                return null;
            var character = ConnectedCharacter.Target;
            return character is { IsDestroyed: false, Slot: not null } ? character : null;
        }
    }

    // what the connected frame is kept in, null for the world
    public Slot? OtherSlot => Connected?.Slot ?? Character?.Slot;

    // a body or character is named but gone, not here yet, or this joints own body. its connected frame means nothing
    // in the world
    public bool Dangling => ConnectedBody.Value != RefID.Null
        ? Connected == null
        : ConnectedCharacter.Value != RefID.Null && Character == null;

    // up turned onto Axis by the shortest arc, identity for a zero axis
    public floatQ AxisTurn => Arc(float3.Up, Axis.Value);

    // the joint frame in world space, carried by this slot
    public void JointPose(out float3 position, out floatQ rotation)
    {
        position = Slot.LocalPointToGlobal(Anchor.Value);
        rotation = (Slot.GlobalRotation * AxisTurn).Normalized;
    }

    public void ConnectedPose(out float3 position, out floatQ rotation)
    {
        if (OtherSlot is { } other)
        {
            position = other.LocalPointToGlobal(ConnectedAnchor.Value);
            rotation = (other.GlobalRotation * ConnectedRotation.Value).Normalized;
            return;
        }
        if (Dangling)
        {
            JointPose(out position, out rotation);
            return;
        }
        position = ConnectedAnchor.Value;
        rotation = ConnectedRotation.Value.Normalized;
    }

    // the joint frame against where it belongs, in the connected frame. identity and zero at the pose it was linked in
    public void Relative(out float3 offset, out floatQ turn)
    {
        JointPose(out var position, out var rotation);
        ConnectedPose(out var home, out var homeRotation);
        var back = homeRotation.Inverse;
        offset = back * (position - home);
        turn = (back * rotation).Normalized;
    }

    // degrees about the axis, counter-clockwise looking down it, -180 to 180
    public float Angle
    {
        get
        {
            Relative(out _, out var turn);
            return TwistDegrees(turn);
        }
    }

    // metres along the axis from where it was linked
    public float Slide
    {
        get
        {
            Relative(out var offset, out _);
            return offset.y;
        }
    }

    // SPRINGS. a spring is set by how many times a second it would swing and a damping ratio, 0 swings on, 1 settles
    // with no overshoot. the strength that takes is worked out from what the ends weigh, so the same numbers feel
    // the same on a pebble and a car
    // an old save kept newtons per metre instead. the first update the joint runs after that it turns into the
    // frequency and ratio that strength had for the bodies it links, and the old numbers are cleared. until the
    // masses are known (a body missing, a named body not here yet) the old numbers keep working as they did -xlinka

    // kilograms a spring moves along a line. a kinematic body, a character and the world give nothing. with no end
    // moving every body counts, so one switched dynamic later feels as it did. 0 = no mass known
    public float MovingMass()
    {
        var body = Body;
        var other = Connected;
        float give = Give(body, true) + Give(other, true);
        if (!(give > 0f))
            give = Give(body, false) + Give(other, false);
        return give > 0f ? 1f / give : 0f;
    }

    private static float Give(RigidBody? body, bool movingOnly)
    {
        if (body == null || body.IsDestroyed || (movingOnly && body.IsKinematic.Value))
            return 0f;
        float mass = body.Mass.Value;
        return mass > 0f && float.IsFinite(mass) ? 1f / mass : 0f;
    }

    private const float Tau = MathF.PI * 2f;

    // an old strength in newtons per metre (newton metres per radian) on a mass (kilogram square metres) as Hz
    public static float FrequencyOf(float stiffness, float mass)
        => stiffness > 0f && mass > 0f && float.IsFinite(stiffness) ? MathF.Sqrt(stiffness / mass) / Tau : 0f;

    public static float RatioOf(float stiffness, float damping, float mass)
        => stiffness > 0f && mass > 0f && damping > 0f && float.IsFinite(damping) ? damping / (2f * MathF.Sqrt(stiffness * mass)) : 0f;

    // what the engine side pushes with for a frequency and ratio on that mass
    public static void Gains(float frequency, float ratio, float mass, out float stiffness, out float damping)
    {
        if (!(frequency > 0f) || !(mass > 0f) || !float.IsFinite(frequency) || !float.IsFinite(mass))
        {
            stiffness = damping = 0f;
            return;
        }
        float omega = Tau * frequency;
        stiffness = mass * omega * omega;
        damping = 2f * MathF.Max(0f, float.IsFinite(ratio) ? ratio : 0f) * mass * omega;
    }

    // a local write, not a load or another machine's change arriving
    protected static bool WrittenHere(IChangeable member) => member is SyncElement { IsLoading: false, IsInInitPhase: false };

    // turns an old save's spring into frequency and ratio once the masses are known, only where the joint runs
    protected virtual void ConvertOldSprings() { }

    public static float TwistDegrees(floatQ turn)
    {
        if (turn.w < 0f)
            turn = new floatQ(-turn.x, -turn.y, -turn.z, -turn.w);
        return 2f * MathF.Atan2(turn.y, turn.w) * (180f / MathF.PI);
    }

    public static floatQ Arc(float3 from, float3 to)
    {
        var a = from.Normalized;
        var b = to.Normalized;
        if (a.LengthSquared < 0.5f || b.LengthSquared < 0.5f)
            return floatQ.Identity;
        float dot = float3.Dot(a, b);
        if (dot > 0.999999f)
            return floatQ.Identity;
        if (dot < -0.999999f)
        {
            // opposite, half a turn about any axis square to it
            var side = MathF.Abs(a.x) < 0.9f ? float3.Cross(a, float3.Right) : float3.Cross(a, float3.Forward);
            side = side.Normalized;
            return new floatQ(side.x, side.y, side.z, 0f);
        }
        var cross = float3.Cross(a, b);
        return new floatQ(cross.x, cross.y, cross.z, 1f + dot).Normalized;
    }

    // takes the bodies as they are now as the pose the joint holds
    public void Connect()
    {
        if (IsDestroyed || Slot == null)
            return;
        JointPose(out var position, out var rotation);
        if (OtherSlot is { } other)
        {
            ConnectedAnchor.Value = other.GlobalPointToLocal(position);
            ConnectedRotation.Value = (other.GlobalRotation.Inverse * rotation).Normalized;
        }
        else
        {
            ConnectedAnchor.Value = position;
            ConnectedRotation.Value = rotation;
        }
        OnConnected();
    }

    protected virtual void OnConnected() { }

    public override void OnAttach()
    {
        base.OnAttach();
        Connect();
    }

    // a change made on this machine reconnects at the pose it sees. a change arriving from another machine or a load
    // carries its own connected frame, so only the machine making the change writes one
    protected override void OnSyncMemberChanged(IChangeable member)
    {
        base.OnSyncMemberChanged(member);
        bool other = ReferenceEquals(member, ConnectedBody) || ReferenceEquals(member, ConnectedCharacter);
        if ((other || ReferenceEquals(member, Anchor) || ReferenceEquals(member, Axis))
            && member is SyncElement { IsLoading: false, IsInInitPhase: false, IsDriven: false })
            Connect();
        if (other && IsStarted)
            Relink();
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        Relink();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Relink();
        RunApplyChanges();
    }

    private RigidBody? _body;
    private RigidBody? _linkedA;
    private RigidBody? _linkedB;
    private CharacterController? _linkedCharacter;
    private bool _live;

    // set by the hook while a body it needs has no engine body yet, checked again every frame till it has
    public bool HookWaiting { get; set; }

    // true where this machine simulates every body it links. only there is it solved
    public bool IsLive => _live;

    public override void OnAwake()
    {
        base.OnAwake();
        Slot.ActiveChanged += OnActiveChanged;
    }

    public override void OnStart()
    {
        base.OnStart();
        _body = RigidBody.Above(Slot);
        Relink();
    }

    public override void OnDestroy()
    {
        if (Slot != null)
            Slot.ActiveChanged -= OnActiveChanged;
        JointGraph.Unlink(this, _linkedA, _linkedB);
        if (_linkedCharacter != null)
            JointGraph.Untie(this, _linkedA);
        _linkedA = _linkedB = null;
        _linkedCharacter = null;
        base.OnDestroy();
    }

    private void OnActiveChanged(Slot _)
    {
        Relink();
        RunApplyChanges();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        var body = RigidBody.Above(Slot);
        bool moved = !ReferenceEquals(body, _body);
        _body = body;
        var other = Connected;
        var character = Character;
        if (moved || !ReferenceEquals(other, _linkedB) || !ReferenceEquals(body, _linkedA)
            || !ReferenceEquals(body != null && other == null ? character : null, _linkedCharacter))
            Relink();
        bool live = WorksHere(body, other, character);
        // one machine runs a joint at a time, so only it turns an old spring over
        if (live)
            ConvertOldSprings();
        // the hook moves its stand-in for the character to where their root is now, every frame
        if (live != _live || moved || HookWaiting || (live && character != null))
        {
            _live = live;
            RunApplyChanges();
        }
    }

    private bool WorksHere(RigidBody? body, RigidBody? other, CharacterController? character)
    {
        if (body == null || !Enabled.Value || !Slot.IsActive || Dangling)
            return false;
        if (!body.Enabled.Value || !body.Slot.IsActive || !body.IsSimulationOwner)
            return false;
        if (other == null && character != null)
            return character.Enabled.Value && character.Slot.IsActive;
        return other == null || (other.Enabled.Value && other.Slot.IsActive && other.IsSimulationOwner);
    }

    // the hook asks before building, so a change seen before the next frame isnt missed
    public bool WorksHereNow()
    {
        _live = WorksHere(Body, Connected, Character);
        return _live;
    }

    private void Relink()
    {
        RigidBody? a = null, b = null;
        CharacterController? character = null;
        if (!IsDestroyed && Enabled.Value && Slot != null && Slot.IsActive)
        {
            a = Body;
            b = a != null ? Connected : null;
            character = a != null && b == null ? Character : null;
        }
        if (ReferenceEquals(a, _linkedA) && ReferenceEquals(b, _linkedB) && ReferenceEquals(character, _linkedCharacter))
            return;
        JointGraph.Unlink(this, _linkedA, _linkedB);
        if (_linkedCharacter != null)
            JointGraph.Untie(this, _linkedA);
        _linkedA = a;
        _linkedB = b;
        _linkedCharacter = character;
        JointGraph.Link(this, a, b);
        if (character != null)
            JointGraph.Tie(this, a);
    }

    // the person whose character this joint holds body to, they simulate it so it follows them with no wait
    public User? Rider(RigidBody body)
        => ReferenceEquals(body, _linkedA) && _linkedCharacter is { IsDestroyed: false, Slot: { } root } ? root.ActiveUser : null;

    public bool Links(RigidBody body) => ReferenceEquals(body, _linkedA) ? _linkedB != null : ReferenceEquals(body, _linkedB);

    public RigidBody? OtherEnd(RigidBody body) => ReferenceEquals(body, _linkedA) ? _linkedB : ReferenceEquals(body, _linkedB) ? _linkedA : null;
}
