// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Components.Gizmos;

// NO collision shapes, handles sit inside what they edit so a first-hit ray only returns the bloody object
// own ray test against an oriented box in local space, that carries the rigs distance scaling -xlinka
public abstract class TransformHandle : Component, IGrabbable, ILaserPointerTarget, ILaserPreferredTarget
{
    // the gizmo's target, not the gizmo
    public readonly SyncRef<Slot> TargetSlot;

    // orients the axes. the gizmo root, its rotation already follows the target in local space mode and stays
    // identity in global mode
    public readonly SyncRef<Slot> AxisReference;

    // in AxisReference space
    public readonly Sync<float3> LocalAxis;

    // synced cos only the building peer has the shape and other peers aim at it too
    public readonly Sync<float3> PickCenter;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> PickSize;

    private Grabber? _grabber;
    private InteractionBeam? _laser;
    private SlotTransformUndoBatch? _poseUndo;
    private bool _toolDrag;
    private IGizmoDragHost? _owningGizmo;

    // drag on something the beam hangs off and this handles own write moves the hand and reads back as hand motion,
    // ffs
    // while riding the ray has this handles moves taken out, other movers like stick turn and desktop look stay in -xlinka
    private bool _rayRides;
    private float3 _carryOffset;
    private floatQ _carryRotation = floatQ.Identity;
    private float _carryScale = 1f;

    // writes go through UserRoot cos the roots pose travels on a stream
    private UserRoot? _ownRoot;
    private Slot? _dragParent;

    protected float3 DragPoint(float3 point) => _dragParent?.GlobalPointToLocal(point) ?? point;
    protected float3 DragCenter => DragPoint(CenterWorld);
    protected float3 DragAxis => (_dragParent?.GlobalRotation.Inverse * AxisWorld ?? AxisWorld).Normalized;
    protected floatQ DragRotation(Slot target) => _dragParent?.GlobalRotationToLocal(target.GlobalRotation) ?? target.GlobalRotation;

    protected void ReadDragRay(ref float3 origin, ref float3 direction)
    {
        if (_dragParent == null)
            return;
        origin = _dragParent.GlobalPointToLocal(origin);
        direction = _dragParent.GlobalDirectionToLocal(direction).Normalized;
    }

    // what this drag moves and the gizmo riding it, drawn where the frame put them while it lasts, see RenderInPlace
    private readonly System.Collections.Generic.List<Slot> _inPlace = new(2);

    // a beam drag on an axis or a plane isnt rigid with the hand, the latch cant carry it and a glide leaves the gizmo
    // behind the beam. your own body moved by a gizmo rides with the view instead, see ViewBlend -xlinka
    private void HoldInPlace(Slot target)
    {
        LetGoInPlace();
        if (_ownRoot == null)
            _inPlace.Add(target);
        if ((OwningGizmo as Component)?.Slot is { IsDestroyed: false } gizmo)
            _inPlace.Add(gizmo);
        foreach (var slot in _inPlace)
            RenderInPlace.Add(slot);
    }

    private void LetGoInPlace()
    {
        foreach (var slot in _inPlace)
            RenderInPlace.Remove(slot);
        _inPlace.Clear();
    }

    // whether the drag writes the target's position or rotation, the two a worn avatar takes from its wearer
    protected virtual bool PosesTarget => false;

    protected IGizmoDragHost? OwningGizmo
    {
        get
        {
            if (_owningGizmo is { IsDestroyed: false })
                return _owningGizmo;
            // interfaces are outside GetComponent's constraint, annoyingly, so walk the list once and cache
            _owningGizmo = null;
            var host = AxisReference.Target;
            if (host == null)
                return null;
            foreach (var component in host.Components)
            {
                if (component is IGizmoDragHost { IsDestroyed: false } found)
                {
                    _owningGizmo = found;
                    break;
                }
            }
            return _owningGizmo;
        }
    }

    public event Action<IGrabbable>? OnLocalGrabbed;
    public event Action<IGrabbable>? OnLocalReleased;

    protected TransformHandle()
    {
        TargetSlot = new SyncRef<Slot>(this);
        AxisReference = new SyncRef<Slot>(this);
        LocalAxis = new Sync<float3>(this, float3.Up);
        PickCenter = new Sync<float3>(this, float3.Zero);
        PickSize = new Sync<float3>(this, float3.Zero);
    }

    public void SetPickBox(in float3 center, in float3 size)
    {
        PickCenter.Value = center;
        PickSize.Value = size;
    }

    // IGrabbable but never stolen, never dropped into receivers, never two-hand scaled. a handle is a control not an object
    public bool IsGrabbed => _grabber != null;
    public bool Scalable => false;
    public bool Droppable => false;
    public bool HandGrabOnly => false;
    public int GrabPriority => 10000;
    public Grabber? Grabber => _grabber;
    public bool CanBeStolen => false;

    public int InteractionTargetPriority => 10000;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser) => new InteractionDescription
    {
        Name = Slot?.SlotName.Value,
        Cursor = LaserCursor.Grab,
        ForceActivate = false,
    };

    // with a DevTip a handle is reachable through whatever it annotates. it only exists while its gizmo is up and its
    // mode group shows
    // and its whole job is editing the object its buried in so that object must never occlude it -xlinka
    public bool PreferLaserHit(InteractionBeam laser) => DevToolItem.CanManipulateGizmos(laser) && TargetIsEditable;

    protected bool TargetIsEditable
        => TargetSlot.Target is { IsDestroyed: false } target && !GizmoHelper.InAnotherPerson(target);

    // runs in the handle slots local space so the transform carries the rigs distance scaling
    // hit point goes back to world space, thats what the laser sorts hits on
    public virtual bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection,
        float maxDistance, out LaserPointerHit hit)
    {
        hit = default;
        var slot = Slot;
        // hidden while another handle is held, nothing on this screen to aim at
        if (slot == null || slot.IsDestroyed || slot.IsLocallyHidden || !DevToolItem.CanManipulateGizmos(laser) || !TargetIsEditable)
            return false;

        var size = PickSize.Value;
        if (size.x <= 0f || size.y <= 0f || size.z <= 0f)
            return false;

        var localOrigin = slot.GlobalPointToLocal(rayOrigin);
        var localDirection = slot.GlobalDirectionToLocal(rayDirection);
        if (localDirection.LengthSquared < 1e-12f)
            return false;

        var half = size * 0.5f;
        var center = PickCenter.Value;
        if (!RayBox(localOrigin, localDirection, center - half, center + half, out float localParam))
            return false;

        var point = slot.LocalPointToGlobal(localOrigin + localDirection * localParam);
        float distance = (point - rayOrigin).Length;
        if (distance > maxDistance)
            return false;

        hit = new LaserPointerHit(distance, point);
        return true;
    }

    // the drag session reads the laser ray itself every frame, no pointer state to route
    public void UpdateLaserPointer(InteractionBeam laser, int pointerId, in float3 rayOrigin,
        in float3 rayDirection, bool isPressed)
    {
    }

    public void ClearLaserPointer(InteractionBeam laser, int pointerId)
    {
    }

    // a ray starting inside the box hits at parameter 0, which is what a hand already through a handle should get
    protected internal static bool RayBox(in float3 origin, in float3 direction, in float3 min, in float3 max, out float param)
    {
        param = 0f;
        float near = 0f;
        float far = float.PositiveInfinity;
        if (!Slab(origin.x, direction.x, min.x, max.x, ref near, ref far)) return false;
        if (!Slab(origin.y, direction.y, min.y, max.y, ref near, ref far)) return false;
        if (!Slab(origin.z, direction.z, min.z, max.z, ref near, ref far)) return false;
        param = near;
        return true;
    }

    private static bool Slab(float origin, float direction, float min, float max, ref float near, ref float far)
    {
        if (MathF.Abs(direction) < 1e-9f)
            return origin >= min && origin <= max; // parallel to this pair of faces, in or out, no crossing

        float inverse = 1f / direction;
        float enter = (min - origin) * inverse;
        float exit = (max - origin) * inverse;
        if (enter > exit)
            (enter, exit) = (exit, enter);
        if (enter > near) near = enter;
        if (exit < far) far = exit;
        return near <= far;
    }

    protected float3 AxisWorld
    {
        get
        {
            var axis = LocalAxis.Value;
            if (axis.LengthSquared < 1e-10f)
                axis = float3.Up;
            var rotation = AxisReference.Target?.GlobalRotation ?? floatQ.Identity;
            return (rotation * axis).Normalized;
        }
    }

    protected float3 CenterWorld => AxisReference.Target?.GlobalPosition ?? Slot.GlobalPosition;

    public bool IsDragging => _grabber != null || _toolDrag;

    public bool CanGrab(Grabber grabber)
        => _grabber == null && !_toolDrag && grabber != null && TargetIsEditable
           && DevToolItem.CanManipulateGizmos(ResolveLaser(grabber));

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        if (!CanGrab(grabber))
            return this;

        _grabber = grabber;
        _laser = ResolveLaser(grabber);
        OwningGizmo?.NotifyHandleDrag(true);
        var target = TargetSlot.Target!;
        BeginCarry(target, _laser);
        HoldInPlace(target);
        OpenUndo(target);
        if (_laser != null)
            BeginDrag(target, _laser.RayOrigin, _laser.RayDirection);
        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        if (!ReferenceEquals(_grabber, grabber))
            return;
        _grabber = null;
        _laser = null;
        LetGoInPlace();
        OwningGizmo?.NotifyHandleDrag(false);
        // the whole drag is ONE undo step, grip down -> grip up
        CloseUndo();
        EndDrag();
        _dragParent = null;
        if (!suppressEvents)
            OnLocalReleased?.Invoke(this);
    }

    // tool-primary drag, the equipped tools trigger/click drives the handle directly with no grabber
    // same session state and undo as a grip-grab so the two paths can never double-book a handle -xlinka

    public bool BeginToolDrag(InteractionBeam laser)
    {
        if (IsDragging || !DevToolItem.CanManipulateGizmos(laser) || !TargetIsEditable)
            return false;
        if (TargetSlot.Target is not { IsDestroyed: false } target)
            return false;

        _toolDrag = true;
        _laser = laser;
        OwningGizmo?.NotifyHandleDrag(true);
        BeginCarry(target, laser);
        HoldInPlace(target);
        OpenUndo(target);
        BeginDrag(target, laser.RayOrigin, laser.RayDirection);
        OnLocalGrabbed?.Invoke(this);
        return true;
    }

    public void EndToolDrag()
    {
        if (!_toolDrag)
            return;
        _toolDrag = false;
        _laser = null;
        LetGoInPlace();
        OwningGizmo?.NotifyHandleDrag(false);
        CloseUndo();
        EndDrag();
        _dragParent = null;
        OnLocalReleased?.Invoke(this);
    }

    // UNDO: a handle editing something other than the targets pose like collider radius or light range supplies its
    // own record
    // both ends are virtual so a subclass never gets stuck with a pose batch it didnt open, grip-grab and
    // tool-primary share one pair
    protected virtual void OpenUndo(Slot target)
    {
        BeginRect(target);
        _poseUndo = _rect != null ? null : SlotTransformUndoBatch.Begin(_ownRoot?.Slot ?? target, DragDescription);
    }

    protected virtual void CloseUndo()
    {
        if (_rect is { IsDestroyed: false } rect)
        {
            var moved = new RectMoveUndoBatch(rect, _rectMin, _rectMax, DragDescription);
            _rect = null;
            _rectCanvas = null;
            if (moved.Moved)
                InspectorUndo.Record(this, moved);
            return;
        }
        _rect = null;
        _rectCanvas = null;
        InspectorUndo.Record(this, _poseUndo?.Commit());
        _poseUndo = null;
    }

    public override void OnUpdate(float delta)
    {
        if (!IsDragging)
            return;

        var target = TargetSlot.Target;
        if (target == null || target.IsDestroyed || _laser == null || !DevToolItem.CanManipulateGizmos(_laser)
            || GizmoHelper.InAnotherPerson(target)
            || (_dragParent != null && (_dragParent.IsDestroyed || !ReferenceEquals(target.Parent, _dragParent))))
        {
            // go through the owning session's release so the undo batch still commits
            if (_grabber != null)
                _grabber.Release(this);
            else
                EndToolDrag();
            return;
        }

        if (!_rayRides)
        {
            UpdateDrag(target, _laser.RayOrigin, _laser.RayDirection);
            return;
        }

        var position = target.GlobalPosition;
        var rotation = target.GlobalRotation;
        float scale = UniformScale(target);
        UpdateDrag(target, Uncarried(_laser.RayOrigin), (_carryRotation.Inverse * _laser.RayDirection).Normalized);
        Carry(position, rotation, scale, target.GlobalPosition, target.GlobalRotation, UniformScale(target));
    }

    private void BeginCarry(Slot target, InteractionBeam? laser)
    {
        _ownRoot = target.GetComponent<UserRoot>() is { IsLocalUserRoot: true } root ? root
            : PosesTarget ? WornBy(target) : null;
        // local drags follow the parent, not the target being edited - xlinka
        _dragParent = _ownRoot == null && PosesTarget && OwningGizmo is SlotGizmo gizmo && gizmo.IsLocalSpace.Value
            ? target.Parent : null;
        var moved = _ownRoot?.Slot ?? target;
        _rayRides = laser?.Slot is { } source && source.IsDescendantOf(moved);
        _carryOffset = float3.Zero;
        _carryRotation = floatQ.Identity;
        _carryScale = 1f;
    }

    // the worn avatar and its holding slot are posed from tracking every frame so a pose written to either moves the
    // gizmo and leaves the body, brilliant
    // moving the worn avatar means moving the user so the user root takes the edit about the same pivot -xlinka
    private static UserRoot? WornBy(Slot target)
    {
        var root = target.World?.LocalUser?.Root;
        if (root is not { IsDestroyed: false } || root.Slot is not { } body || !target.IsDescendantOf(body))
            return null;
        var equip = root.GetRegisteredComponent<Avatar.AvatarEquipManager>();
        if (equip?.Slot is not { } holder)
            return null;
        if (ReferenceEquals(target, holder))
            return root;
        var worn = equip.EquippedAvatar;
        return worn != null && (ReferenceEquals(worn, target) || (worn.IsDescendantOf(target) && target.IsDescendantOf(holder)))
            ? root : null;
    }

    // folds this frame's write into the running total of whatever rode the target from the old pose to the new
    private void Carry(in float3 fromPosition, in floatQ fromRotation, float fromScale,
        in float3 toPosition, in floatQ toRotation, float toScale)
    {
        if (fromScale <= 0f || toScale <= 0f)
            return;
        var turn = (toRotation * fromRotation.Inverse).Normalized;
        float grow = toScale / fromScale;
        _carryOffset = turn * _carryOffset * grow + (toPosition - turn * fromPosition * grow);
        _carryRotation = (turn * _carryRotation).Normalized;
        _carryScale *= grow;
    }

    // a point on the hand like the ray origin or a grabber, where it would be if this drag hadnt moved what carries it
    protected float3 Uncarried(in float3 point)
        => _rayRides ? _carryRotation.Inverse * (point - _carryOffset) * (1f / _carryScale) : point;

    private static float UniformScale(Slot slot)
    {
        var scale = slot.GlobalScale;
        return (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f;
    }

    // a canvas element moves by its rect, the slot stays where it is so the move is measured from the grab
    private Helio.UI.RectTransform? _rect;
    private Helio.UI.Canvas? _rectCanvas;
    private float3 _rectFrom;
    private float2 _rectMin, _rectMax;

    private void BeginRect(Slot target)
    {
        _rect = null;
        _rectCanvas = null;
        if (this is not (TranslateHandle or PlaneTranslateHandle or FreeTranslateHandle) || _ownRoot != null
            || !RectBounds.IsChild(target, out var rect, out var canvas))
            return;
        _rect = rect;
        _rectCanvas = canvas;
        _rectFrom = target.GlobalPosition;
        _rectMin = rect.OffsetMin.Value;
        _rectMax = rect.OffsetMax.Value;
    }

    private bool MoveRect(in float3 position)
    {
        if (_rect is not { IsDestroyed: false } rect || _rectCanvas is not { IsDestroyed: false } canvas)
            return false;
        var global = _dragParent?.LocalPointToGlobal(position) ?? position;
        var by = RectBounds.ToCanvas(canvas, global - _rectFrom);
        if (!float.IsFinite(by.x) || !float.IsFinite(by.y))
            return true;
        rect.OffsetMin.Value = _rectMin + by;
        rect.OffsetMax.Value = _rectMax + by;
        return true;
    }

    protected void MoveTarget(Slot target, in float3 position)
    {
        if (MoveRect(position))
            return;
        if (_ownRoot is not { IsDestroyed: false } root)
            target.GlobalPosition = _dragParent?.LocalPointToGlobal(position) ?? position;
        else if (ReferenceEquals(root.Slot, target))
            root.SetGlobalPosition(UserRoot.UserNode.Root, position);
        else
            root.ShiftBy(position - target.GlobalPosition);
    }

    // about the target's own origin, which is where the gizmo sits
    protected void TurnTarget(Slot target, in floatQ rotation)
    {
        if (_ownRoot is not { IsDestroyed: false } root)
        {
            target.GlobalRotation = _dragParent?.LocalRotationToGlobal(rotation) ?? rotation;
            return;
        }
        if (ReferenceEquals(root.Slot, target))
        {
            root.SetGlobalRotation(UserRoot.UserNode.Root, rotation);
            return;
        }
        var pivot = target.GlobalPosition;
        root.TurnBy((rotation * target.GlobalRotation.Inverse).Normalized);
        root.ShiftBy(pivot - target.GlobalPosition);
    }

    public override void OnDestroy()
    {
        _grabber?.Release(this);
        EndToolDrag();
        LetGoInPlace();
        base.OnDestroy();
    }

    protected Grabber? ActiveGrabber => _grabber;

    protected abstract Localization.LocaleText DragDescription { get; }
    protected abstract void BeginDrag(Slot target, float3 rayOrigin, float3 rayDirection);
    protected abstract void UpdateDrag(Slot target, float3 rayOrigin, float3 rayDirection);
    protected virtual void EndDrag() { }

    // the dragging hands laser. grabber is on/under the hand rig so HandTool is an ancestor or found by matching
    // Grabber across the users hands
    private static InteractionBeam? ResolveLaser(Grabber grabber)
    {
        var hand = grabber.Slot?.GetComponentInParent<HandTool>(includeSelf: true);
        if (hand != null && ReferenceEquals(hand.Grabber, grabber))
            return hand.Laser;

        var userRoot = grabber.OwningUser?.Root?.Slot;
        if (userRoot == null)
            return null;
        foreach (var candidate in OwnParts.Components<HandTool>(userRoot))
        {
            if (ReferenceEquals(candidate.Grabber, grabber))
                return candidate.Laser;
        }
        return null;
    }

    // NaN when the ray runs near parallel to the line, caller skips that frame
    protected static float ClosestLineParam(float3 lineOrigin, float3 lineDir, float3 rayOrigin, float3 rayDirection)
    {
        var w0 = rayOrigin - lineOrigin;
        float b = float3.Dot(rayDirection, lineDir);
        float d = float3.Dot(rayDirection, w0);
        float e = float3.Dot(lineDir, w0);
        float denom = 1f - b * b; // both dirs normalized
        if (MathF.Abs(denom) < 1e-5f)
            return float.NaN;
        return (e - b * d) / denom;
    }

    // false when parallel or behind the ray origin
    protected static bool RayPlane(float3 rayOrigin, float3 rayDirection, float3 planeOrigin, float3 planeNormal, out float3 hit)
    {
        hit = default;
        float denom = float3.Dot(rayDirection, planeNormal);
        if (MathF.Abs(denom) < 1e-5f)
            return false;
        float t = float3.Dot(planeOrigin - rayOrigin, planeNormal) / denom;
        if (t < 0f)
            return false;
        hit = rayOrigin + rayDirection * t;
        return true;
    }
}
