// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

// touch uses pointer IDs 900/901 separately from laser state
// depth is negative before the face and positive through it with separate press/release thresholds
// rearm only after returning in front of the previous surface - xlinka
[DefaultUpdateOrder(100)]
[ComponentCategory("Interaction/Touch")]
public sealed class CanvasTouchSource : Component
{
    public const int PointerIdBase = 900;

    // metres along the finger from the face
    public const float DefaultPressDepth = 0.005f;
    public const float DefaultReleaseDepth = 0.002f;
    public const float DefaultHoverDistance = 0.03f;
    public const float DefaultMaxDepth = 0.06f;
    // pointer ray starts this far in front of the contact aimed straight back, the shape Canvas.UpdatePointer needs
    public const float PointerLift = 0.5f;
    // a pressed tip leaving the hover band in one frame still counts as a withdrawal, release + key fires
    // while its finger line crosses the face within this reach. only a tip that left the face sideways cancels
    public const float WithdrawReach = 0.25f;

    public readonly SyncRef<User> Owner;
    public readonly Sync<Chirality> Hand;
    // this hand's controller node. surfaces under it, or held by a grabber under it, are never touched by this hand
    public readonly SyncRef<Slot> HandRoot;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> PressDepth;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ReleaseDepth;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HoverDistance;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDepth;

    private static readonly List<CanvasTouchSource> Live = new();
    private readonly List<IInteractionTarget> _scan = new();

    private FingertipProbe? _probe;
    private double _nextProbeSearch;
    private const double ProbeSearchInterval = 0.5;

    private ITouchSurface? _surface;
    private bool _pressed;
    private bool _armed = true;
    private float3 _disarmPoint;
    private float3 _disarmNormal;
    private bool _disarmPlaneValid;
    private float3 _lastTip;
    private bool _hasLastTip;

    public CanvasTouchSource()
    {
        Owner = new SyncRef<User>(this);
        Hand = new Sync<Chirality>(this, Chirality.None);
        HandRoot = new SyncRef<Slot>(this);
        PressDepth = new Sync<float>(this, DefaultPressDepth);
        ReleaseDepth = new Sync<float>(this, DefaultReleaseDepth);
        HoverDistance = new Sync<float>(this, DefaultHoverDistance);
        MaxDepth = new Sync<float>(this, DefaultMaxDepth);
    }

    public static int PointerIdFor(Chirality side) => PointerIdBase + (side == Chirality.Left ? 0 : 1);

    // None for ids outside the band
    public static Chirality SideOf(int pointerId) => pointerId switch
    {
        PointerIdBase => Chirality.Left,
        PointerIdBase + 1 => Chirality.Right,
        _ => Chirality.None,
    };

    public int PointerId => PointerIdFor(Hand.Value);

    public ITouchSurface? CurrentSurface => _surface;
    public bool IsPressed => _pressed;
    public bool IsArmed => _armed;

    // stays disarmed till each tip clears. keyboard calls this on pickup and putdown, a grab isnt a keypress
    public static void DisarmAll(World? world)
    {
        for (int i = 0; i < Live.Count; i++)
        {
            var source = Live[i];
            if (world == null || ReferenceEquals(source.World, world))
                source.Disarm();
        }
    }

    internal static bool FingerIsOn(Chirality side)
    {
        for (int i = 0; i < Live.Count; i++)
        {
            var source = Live[i];
            if (source.Hand.Value == side && !source.IsDestroyed && (source._pressed || source._probe is { IsDestroyed: false, IsContacting: true }))
                return true;
        }
        return false;
    }

    public void Disarm()
    {
        Release();
        _armed = false;
    }

    public override void OnStart()
    {
        base.OnStart();
        BindOwnerFromHierarchy();
        if (!Live.Contains(this))
            Live.Add(this);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!ShouldRun())
        {
            Release();
            return;
        }
        UpdateTouch();
    }

    public override void OnDisabled() => Release();

    public override void OnDestroy()
    {
        Release();
        Live.Remove(this);
        base.OnDestroy();
    }

    private bool ShouldRun()
    {
        var world = World;
        if (world == null || world.Focus == World.WorldFocus.Background)
            return false;
        // desktop has no tip, locomotion parks the controller slots at fixed offsets and one inside a panel would type forever
        if (Engine.Current?.InputInterface?.IsVRActive != true)
            return false;

        var owner = Owner.Target;
        if (owner == null || owner.IsDestroyed)
        {
            BindOwnerFromHierarchy();
            owner = Owner.Target;
        }
        return owner != null && !owner.IsDestroyed && owner == world.LocalUser;
    }

    public void UpdateTouch()
    {
        var world = World;
        if (world == null || !TryResolveTip(out float3 tip, out float3 direction))
        {
            Release();
            _hasLastTip = false;
            return;
        }

        float3 previousTip = _lastTip;
        bool hadPreviousTip = _hasLastTip;
        _lastTip = tip;
        _hasLastTip = true;

        // the simple menu on a hand is the persons own size, in room metres a small one never gets a finger deep enough
        float own = world.IsUserspace && UI.QuickStand.LocalInstance is { IsUp: true } ? UI.PanelPlacement.UserspaceScale() : 1f;
        float maxDepth = MathF.Max(MaxDepth.Value, 0.001f) * own;
        float hover = MathF.Max(HoverDistance.Value, 0f) * own;
        float3 origin = tip - direction * maxDepth;
        float length = maxDepth + hover;

        ITouchSurface? best = null;
        TouchSurfaceHit bestHit = default;
        // a graph's cards from its view, only the ones near the fingertip, the rest from the world's list
        _scan.Clear();
        _scan.AddRange(world.LiveLooseInteractionTargets());
        Scripting.ScriptGraphView.GatherBeam(world, origin, direction, length, 0f, _scan);
        var targets = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_scan);
        for (int i = 0; i < targets.Length; i++)
        {
            if (targets[i] is not ITouchSurface surface || !surface.AcceptsPhysicalTouch)
                continue;
            if (targets[i] is not Component component || component.IsDestroyed || !component.Enabled.Value)
                continue;
            var slot = component.Slot;
            if (slot == null || slot.IsDestroyed || !slot.IsActive || IsOwnOrHeld(slot))
                continue;
            if (!surface.TryTouchProject(in origin, in direction, length, out var hit))
                continue;
            // into the face only, a ray from behind a single-sided panel is a hand reaching through, not a press
            if (float3.Dot(direction, hit.Normal) >= 0f)
                continue;
            if (best == null || hit.Distance < bestHit.Distance)
            {
                best = surface;
                bestHit = hit;
            }
        }

        if (best == null)
        {
            if (_pressed && _surface != null && !IsGone(_surface)
                && _surface.TryTouchProject(in origin, in direction, maxDepth + WithdrawReach * own, out var withdrawHit)
                && float3.Dot(direction, withdrawHit.Normal) < 0f)
            {
                _surface.UpdateTouchPointer(PointerId, in withdrawHit, false, Owner.Target);
                _pressed = false;
            }
            Release();
            UpdateArming(tip, own);
            return;
        }

        float depth = maxDepth - bestHit.Distance;
        float releaseDepth = ReleaseDepth.Value * own;
        if (!ReferenceEquals(best, _surface))
        {
            Release();
            float previousDepth = hadPreviousTip
                ? -float3.Dot(previousTip - bestHit.Point, bestHit.Normal)
                : depth;
            if (depth >= releaseDepth && previousDepth >= releaseDepth)
                _armed = false;
        }

        bool pressed = _pressed ? depth > releaseDepth : depth >= PressDepth.Value * own;
        if (!_armed)
        {
            if (depth < releaseDepth)
                _armed = true;
            else
                pressed = false;
        }

        best.UpdateTouchPointer(PointerId, in bestHit, pressed, Owner.Target);
        _surface = best;
        _pressed = pressed;
        _disarmPoint = bestHit.Point;
        _disarmNormal = bestHit.Normal;
        _disarmPlaneValid = true;
    }

    // nothing under the tip, a disarmed hand re-arms once back in front of the face it was last on
    // sliding off a key sideways stays inside that plane so it stays disarmed
    private void UpdateArming(in float3 tip, float own)
    {
        if (_armed)
            return;
        if (!_disarmPlaneValid)
        {
            _armed = true;
            return;
        }
        float depth = -float3.Dot(tip - _disarmPoint, _disarmNormal);
        if (depth < ReleaseDepth.Value * own)
            _armed = true;
    }

    // ClearTouchPointer, never a pressed=false update, so dragging sideways off a key cancels like a mouse sliding
    // off a button
    // a straight withdraw still types, that path goes through UpdateTouchPointer
    public void Release()
    {
        var surface = _surface;
        bool wasPressed = _pressed;
        _surface = null;
        _pressed = false;
        if (surface == null || IsGone(surface))
            return;
        surface.ClearTouchPointer(PointerId, Owner.Target);
        if (wasPressed)
            _armed = false;
    }

    private static bool IsGone(ITouchSurface surface)
        => surface is Component component && (component.IsDestroyed || component.Slot == null || component.Slot.IsDestroyed);

    // avatar fingertip via this hand's probe, else the tracked index tip, else the controller aiming down its -Z
    private bool TryResolveTip(out float3 tip, out float3 direction)
    {
        var probe = ResolveProbe();
        if (probe != null)
        {
            tip = probe.TipPosition;
            direction = probe.TipDirection;
            float probeLength = direction.Length;
            if (probeLength > 1e-4f)
            {
                direction /= probeLength;
                return true;
            }
        }

        var input = Engine.Current?.InputInterface;
        var side = Hand.Value;
        if (input != null && side != Chirality.None)
        {
            var tipNode = input.GetBodyNode(FingerType.Index.ComposeFinger(FingerSegmentType.Tip, side));
            var distalNode = input.GetBodyNode(FingerType.Index.ComposeFinger(FingerSegmentType.Distal, side));
            if (tipNode != null && tipNode.IsTracking && distalNode != null && distalNode.IsTracking)
            {
                tip = tipNode.Position;
                direction = tip - distalNode.Position;
                float length = direction.Length;
                if (length > 1e-4f)
                {
                    direction /= length;
                    return true;
                }
            }
        }

        var root = HandRoot.Target ?? Slot?.Parent ?? Slot;
        if (root != null && !root.IsDestroyed)
        {
            tip = root.GlobalPosition;
            direction = root.Backward;
            float length = direction.Length;
            if (length > 1e-4f)
            {
                direction /= length;
                return true;
            }
        }

        tip = float3.Zero;
        direction = float3.Backward;
        return false;
    }

    private FingertipProbe? ResolveProbe()
    {
        if (_probe != null && !_probe.IsDestroyed)
            return _probe;
        _probe = null;

        double now = World?.Time.TotalTime ?? 0.0;
        if (now < _nextProbeSearch)
            return null;
        _nextProbeSearch = now + ProbeSearchInterval;

        var scope = HandRoot.Target ?? Slot?.Parent ?? Slot;
        if (scope == null || scope.IsDestroyed)
            return null;
        var probe = scope.GetComponentInChildren<FingertipProbe>(p => p.Hand.Value == Hand.Value || p.Hand.Value == Chirality.None);
        _probe = probe != null && !probe.IsDestroyed ? probe : null;
        return _probe;
    }

    // panels on or held by this hand, the tip sits inside them during a hold and a wrist panel cant be poked by its own wrist
    private bool IsOwnOrHeld(Slot surfaceSlot)
    {
        var root = HandRoot.Target ?? Slot?.Parent ?? Slot;
        if (root == null || root.IsDestroyed)
            return false;
        if (ReferenceEquals(surfaceSlot, root) || surfaceSlot.IsDescendantOf(root) )
            return true;

        for (var current = surfaceSlot; current != null; current = current.Parent)
        {
            var grabbable = current.GetComponent<Grabbable>();
            if (grabbable == null || !grabbable.IsGrabbed)
                continue;
            var grabberSlot = grabbable.Grabber?.Slot;
            if (grabberSlot != null && (ReferenceEquals(grabberSlot, root) || grabberSlot.IsDescendantOf(root)))
                return true;
        }
        return false;
    }

    public void BindOwnerFromHierarchy()
    {
        if (Owner.Target != null && !Owner.Target.IsDestroyed)
            return;
        var user = Slot?.ActiveUserRoot?.ActiveUser;
        // only the wearer binds it. every viewer wrote the same user into someone elses body each frame, refused on
        // a sealed one -xlinka
        if (user != null && ReferenceEquals(user, World?.LocalUser) && Owner.IsWriteAllowedQuietly())
            Owner.Target = user;
    }
}
