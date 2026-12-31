// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Math;
using Lumora.Core.Physics;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Users")]
[DefaultUpdateOrder(-900)]
public sealed class InteractionBeam : Component
{
    public enum HoldReference { Hand, View, Panel }

    // free camera carries from the eye, panel focus carries on a plane parallel to the view -xlinka
    public HoldReference HoldSpace
    {
        get
        {
            var input = Engine.Current?.InputInterface;
            // a menu takes the pointer but doesn't change the camera's carry distance units -xlinka
            if (_role == Role.Userspace || input?.DesktopExternalCameraAim != true)
                return HoldReference.Hand;
            return input!.DesktopViewOnPanel ? HoldReference.Panel
                : input.DesktopFreeCamera ? HoldReference.View : HoldReference.Hand;
        }
    }

    public float MeasureHoldDistance(float3 point)
    {
        var input = Engine.Current?.InputInterface;
        var space = HoldSpace;
        if (space == HoldReference.Hand || input == null)
            return float3.Distance(RayOrigin, point);
        var offset = point - input.DesktopCameraPosition;
        return space == HoldReference.Panel
            ? float3.Dot(offset, input.DesktopCameraRotation * float3.Backward) : offset.Length;
    }

    public float3 GetHoldPoint(float distance)
    {
        return TryGetViewHoldPoint(distance, out var point)
            ? point : RayOrigin + RayDirection.Normalized * distance;
    }

    private bool TryGetViewHoldPoint(float distance, out float3 point)
    {
        point = default;
        var input = Engine.Current?.InputInterface;
        var space = HoldSpace;
        if (input == null || space == HoldReference.Hand
            || !input.TryGetDesktopViewRay(float2.Zero, out var origin, out var direction))
            return false;
        if (input.CursorFree && input.DesktopCursorRayValid)
        {
            origin = input.DesktopCursorRayOrigin;
            direction = input.DesktopCursorRayDirection.Normalized;
        }
        float along = distance;
        if (space == HoldReference.Panel)
        {
            var normal = input.DesktopCameraRotation * float3.Backward;
            float denominator = float3.Dot(direction, normal);
            if (denominator <= 0.0001f)
                return false;
            along = (distance - float3.Dot(origin - input.DesktopCameraPosition, normal)) / denominator;
        }
        point = origin + direction * MathF.Max(along, 0f);
        return true;
    }

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance = new();

    // drawn beam length on a miss, separate from the MaxDistance reach
    private const float BeamIdleLength = 8f;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BeamRadius = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BeamStartOffset = new();
    public readonly Sync<Chirality> ControllerSide = new();
    public readonly Sync<colorHDR> IdleColor = new();
    public readonly Sync<colorHDR> HoverColor = new();
    public readonly Sync<float> DepthHoldRatio = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DefaultHoverRadius = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> EdgeHoldAngle = new();
    public readonly Sync<float> VisualSmoothing = new();
    public readonly Sync<float> SmoothSpeed = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("SmoothModulateStartAngle")]
    public readonly Sync<float> SteadyStartAngle = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("SmoothModulateEndAngle")]
    public readonly Sync<float> SteadyEndAngle = new();
    public readonly Sync<float> SmoothModulateExponent = new();
    [OldName("SmoothModulateMultiplier")]
    public readonly Sync<float> SteadyStrength = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> CursorSize = new();
    public readonly Sync<bool> ShowDesktopBeam = new();
    public readonly Sync<bool> ShowDirectCursor = new();

    private readonly List<TargetHit> _hitBuffer = new(64);
    private readonly List<IInteractionTarget> _scanBuffer = new();
    // targets come flat from the world registry each frame, no tree recursion -xlinka
    // physics ray skips this hand's own rig, rebuilt per cast. rest of the user's body is filtered after the cast so
    // the other hand's cargo stays hittable -xlinka
    private readonly List<Slot> _rayExclude = new(4);
    private Slot? _beamSlot;
    private Slot? _pointSlot;
    private Slot? _cursorSlot;
    private Slot? _cursorRootSlot;
    private Slot? _directCursorSlot;
    private Slot? _directLineSlot;
    private CurvedBeamMesh? _beamMesh;
    private UnlitOverlayMaterial? _beamMaterial;
    private UnlitOverlayMaterial? _cursorMaterial;
    private UnlitOverlayMaterial? _directCursorMaterial;
    private UnlitOverlayMaterial? _directLineMaterial;
    private SegmentMesh? _directLineMesh;
    private MeshRenderer? _beamRenderer;
    private MeshRenderer? _cursorRenderer;
    private QuadMesh? _vrCursorMesh;
    private ReticleMesh? _desktopCursorMesh;
    private MeshRenderer? _directCursorRenderer;
    private MeshRenderer? _directLineRenderer;
    private Slot? _ignoreRoot;
    private IInteractionTarget? _currentTarget;
    private RayTarget? _currentRayTarget;
    private ILaserPointerTarget? _currentPointerTarget;
    private Slot? _currentHitSlot;
    private float3 _currentHitPoint;
    private Helio.UI.Canvas? _restingCanvas;
    private float3 _restingPoint;
    private float _currentHitDistance;
    private bool _prevSecondaryState;
    private float3 _smoothedHitPoint;
    private bool _hasSmoothedHitPoint;
    private bool _toolPrimaryPressed;
    private bool _toolBlocksPointerActions;
    private bool _allowHeldCardScroll;
    private readonly TouchpadScroll _touchpadScroll = new();
    private float3 _rayOrigin;
    private float3 _rayDirection = float3.Backward;
    private float3 _castOrigin;
    private float3 _castDirection = float3.Backward;
    // aim smoother state lives in LOCAL USER ROOT space on purpose, walking turning and scaling move the root and
    // must not read as aim error
    // only aim relative to the body gets damped -xlinka
    private float? _raySmoothSpeed;
    private float3 _smoothedRayOriginLocal;
    private float3 _smoothedRayDirectionLocal = float3.Backward;
    private bool _hasSmoothedRay;
    // bare pointer steadying (see StepPointerSmoothing), direction in local user root space for the same reason
    private float3 _pointerDirectionLocal = float3.Backward;
    private bool _hasPointerSmoothing;
    private bool _pointerSmoothed;
    private float3 _smoothedRayOrigin;
    private float3 _smoothedRayDirection = float3.Backward;
    private long _lastRefreshFrame = long.MinValue;
    private float _laserVisibleLerp;
    private float3 _aimPoint;
    private bool _hasAimPoint;
    private float _lastCastDistance;
    private bool _externalAim;
    private float3 _visualActualPoint;
    private float3 _visualDirection;
    private bool _hasVisualDirection;
    private color _currentStartColor = color.Transparent;
    private color _currentEndColor = color.Transparent;
    private float _lastDirectHitDistance;
    private float2 _laserTextureOffset;
    private ILaserHitClassifier? _hitClassifier;
    private bool _currentHitPreferred;
    // last real beam contact on the current target, in the hit slot's space so it moves with the object
    // edge hold measures from here, a held press keeps this depth
    private Slot? _anchorSlot;
    private float3 _anchorLocal;
    private bool _hasAnchor;
    // pointer target the press went down on, kept until release, plus the aim at press (local user root space) so a
    // press that has travelled reads as a drag
    private ILaserPointerTarget? _pressTarget;
    private bool _pressWasDown;
    private float3 _pressDirectionLocal = float3.Backward;
    private readonly LaserTooltip _tooltip = new();

    private const float LaserTimeoutSeconds = 2f;
    private const float LaserFadeRate = 6f;
    private const float TriggerActivationStrength = 0.1f;
    private const float ShowToOthersDelay = 0.25f;
    private const float DesktopActivityWindow = 2f;
    // remote peers hide a beam not yet shown to others with this. MeshRenderer has no local hide, a view range this
    // short draws nothing without touching a replicated field
    private const float RemoteHiddenViewDistance = 0.001f;

    // owner writes it, replicated
    public readonly Sync<bool> ShowToOthers = new();

    private float _laserTimeout;
    private bool _laserActive;
    private float _showOthersActivation;
    private float _desktopActivity;
    private float? _holdDistance;
    private float _holdReachPast;
    private bool _holdSeesPanels;
    private bool _toolEquipped;
    private bool _toolUsesLaser;
    private bool _contextMenuOpen;

    public bool LaserActive => _laserActive;
    public bool LaserVisible => _laserVisibleLerp > 0f;
    public float LaserLerp => _laserVisibleLerp;
    public float LocalLaserTimeout => _laserTimeout;
    public float? HoldDistance => _holdDistance;
    // world point the beam was last drawn to, the cursor sits here
    public float3 BeamEndPoint => _pointSlot?.GlobalPosition ?? _aimPoint;

    public void ResetLaserTimeout() => _laserTimeout = LaserTimeoutSeconds;

    public void ClearLaserTimeout() => _laserTimeout = -1f;

    // pushed per frame, the beam is lazy and an equip can land before it exists
    public void SetHandState(bool toolEquipped, bool toolUsesLaser, bool contextMenuOpen)
    {
        _toolEquipped = toolEquipped;
        _toolUsesLaser = toolUsesLaser;
        _contextMenuOpen = contextMenuOpen;
    }

    // carry distance in HoldSpace, null when nothing is held. beam, cursor and holder share the point unless EndsPastLoad
    // reachPast lets a carried card still hit a panel just past it
    // seesPanels casts on to panels behind the load, the field a card goes on usually sits behind it -xlinka, IShamelesSI
    public void SetHoldDistance(float? distance, float reachPast = 0f, bool seesPanels = false)
    {
        _holdDistance = distance.HasValue && distance.Value > 0f && !float.IsNaN(distance.Value) ? distance : null;
        _holdReachPast = _holdDistance.HasValue && reachPast > 0f && !float.IsNaN(reachPast) ? reachPast : 0f;
        _holdSeesPanels = _holdDistance.HasValue && seesPanels;
    }

    private bool EndsPastLoad => _holdSeesPanels && !_externalAim && _currentTarget != null;

    // a beam stretching the other hands load bends onto the spot it took, the load turns and resizes about the other
    // hand so that spot wanders off the straight beam. local to the slot it hit, only drawn while holding -xlinka
    private Slot? _holdMarkSpace;
    private float3 _holdMarkLocal;

    public void SetHoldMark(Slot? space, float3 localPoint)
    {
        _holdMarkSpace = space;
        _holdMarkLocal = localPoint;
    }

    private float3 HoldMarkOr(float3 endPoint)
    {
        if (!_holdDistance.HasValue || _holdMarkSpace == null || _holdMarkSpace.IsRemoved)
            return endPoint;
        var mark = _holdMarkSpace.LocalPointToGlobal(_holdMarkLocal);
        return float.IsFinite(mark.x) && float.IsFinite(mark.y) && float.IsFinite(mark.z) ? mark : endPoint;
    }

    public IInteractionTarget? CurrentTarget => _currentTarget;
    public RayTarget? CurrentRayTarget => _currentRayTarget;
    public ILaserPointerTarget? CurrentPointerTarget => _currentPointerTarget;
    public Slot? CurrentHitSlot => _currentHitSlot;
    public float3 CurrentHitPoint => _currentHitPoint;
    public float CurrentHitDistance => _currentHitDistance;

    // MaxDistance = world metres at unit scale -xlinka
    private float Reach()
    {
        float scale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
        return MathF.Max(MaxDistance.Value, 0.01f) * (float.IsFinite(scale) && scale > 1f ? scale : 1f);
    }

    // drawn laser scales with the user. its frame stays at world scale 1 for the aim maths, so width, caps and the
    // cursor's close-up floor take the size here
    // or a mm-wide beam is a pole on a small user and a hair on a big one -xlinka
    private float VisualScale()
    {
        float scale = Slot?.ActiveUserRoot?.GlobalScale ?? 1f;
        return float.IsFinite(scale) && scale > 1e-4f ? scale : 1f;
    }

    // nearest panel on the beam, past a carried load too. a click while carrying offers the load to the field under
    // the beam, which usually sits behind it -xlinka
    public Helio.UI.Canvas? NearestPanelOnBeam()
    {
        var world = World;
        if (world == null)
            return null;
        float reach = Reach();
        var targets = new List<IInteractionTarget>(world.LiveLooseInteractionTargets());
        Scripting.ScriptGraphView.GatherBeam(world, _castOrigin, _castDirection, reach, 0f, targets);
        Helio.UI.Canvas? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (var target in targets)
        {
            if (target is not Helio.UI.Canvas canvas || !canvas.Enabled.Value || canvas.IsDestroyed)
                continue;
            var slot = canvas.Slot;
            if (slot == null || !slot.IsActive || IsSlotOnThisHierarchy(slot) || IsCarriedCard(slot) || ClassifyHit(canvas, slot) == BeamHitKind.Ignore)
                continue;
            if (canvas.TryGetLaserPointerHit(this, _castOrigin, _castDirection, reach, out var hit) && hit.Distance < nearestDistance)
            {
                nearest = canvas;
                nearestDistance = hit.Distance;
            }
        }
        return nearest;
    }

    // Prefer hit, can be behind or inside solid geometry. check this when reasoning about physical contact
    public bool CurrentHitPreferred => _currentHitPreferred;
    public float3 RayOrigin => _rayOrigin;
    public float3 RayDirection => _rayDirection;
    public bool IsActive => _currentTarget != null;

    // beam end this frame, the hit when hovering else the far end of the aim ray
    // desktop hand-aim points the hand here so the beam follows the view aim not the parked head -xlinka
    public float3 AimPoint => _aimPoint;
    public bool HasAimPoint => _hasAimPoint;

    // the casts ray. same as RayOrigin/RayDirection except under an external desktop camera, cast is the cameras and
    // the exposed ray is re-anchored at the hand
    // use this one for the aim point on a surface -xlinka
    public float3 CastOrigin => _castOrigin;
    public float3 CastDirection => _castDirection;

    public float3 SmoothedRayOrigin => _pointerSmoothed ? _smoothedRayOrigin : _rayOrigin;
    public float3 SmoothedRayDirection => _pointerSmoothed ? _smoothedRayDirection : _rayDirection;

    public event Action<IInteractionTarget?>? TargetChanged;
    public event Action<IInteractionTarget, float3>? Activated;

    private readonly struct TargetHit
    {
        public readonly IInteractionTarget Target;
        public readonly Slot Slot;
        public readonly float Distance;
        public readonly float3 HitPoint;
        // Prefer class, collected past the blocking distance and beats every ordinary hit on the ray
        public readonly bool Preferred;
        // hit came off a hover sphere (aim aid), not real geometry. CentreDepth = target centre's distance down the
        // ray, CentreMiss = how far the ray passes from it
        public readonly bool Sphere;
        public readonly float CentreDepth;
        public readonly float CentreMiss;

        public TargetHit(IInteractionTarget target, Slot slot, float distance, float3 hitPoint, bool preferred,
            bool sphere = false, float centreDepth = 0f, float centreMiss = 0f)
        {
            Target = target;
            Slot = slot;
            Distance = distance;
            HitPoint = hitPoint;
            Preferred = preferred;
            Sphere = sphere;
            CentreDepth = centreDepth;
            CentreMiss = centreMiss;
        }
    }

    public override void OnInit()
    {
        base.OnInit();
        MaxDistance.Value = 512f;
        BeamRadius.Value = 0.003f;
        BeamStartOffset.Value = 0.020f;
        ControllerSide.Value = Chirality.Right;
        IdleColor.Value = new colorHDR(0.30f, 0.85f, 1.00f, 0.55f);
        HoverColor.Value = new colorHDR(1.00f, 1.00f, 1.00f, 0.85f);
        DepthHoldRatio.Value = 0.005f;
        DefaultHoverRadius.Value = 0.05f;
        EdgeHoldAngle.Value = 0.3f;
        VisualSmoothing.Value = 12f;
        // armed only while a tool carries on this laser. SmoothSpeed = exponential rate in 1/s -xlinka
        SmoothSpeed.Value = 12f;
        SteadyStartAngle.Value = 2f;
        SteadyEndAngle.Value = 45f;
        SmoothModulateExponent.Value = 0.75f;
        SteadyStrength.Value = 8f;
        CursorSize.Value = 0.018f;
        ShowDesktopBeam.Value = false;
        ShowDirectCursor.Value = true;
    }

    public override void OnStart()
    {
        base.OnStart();
        // joining owner cant be confirmed till the User<->UserRoot link lands so wait, dont throw into startup retry - xlinka
        try
        {
            BuildBeamVisual();
        }
        catch (UnauthorizedAccessException)
        {
            _awaitingBeam = true;
        }
        LumoraLogger.Debug($"InteractionBeam: Started on '{Slot.SlotName.Value}' side={ControllerSide.Value}");
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_awaitingBeam)
            TryFinishBeam();
        RefreshNow(delta);
    }

    public override void OnDestroy()
    {
        ClearCurrentTarget();
        base.OnDestroy();
    }

    public void SetIgnoreRoot(Slot? root)
    {
        _ignoreRoot = root;
    }

    // pushed from the hand, a beam isnt always under one (userspace pointer) and only the hand tracks modal menus
    public void SetHitClassifier(ILaserHitClassifier? classifier)
    {
        _hitClassifier = classifier;
    }

    public void SetToolState(bool primaryPressed, bool blockPointerActions, bool allowHeldCardScroll = false)
    {
        _toolPrimaryPressed = primaryPressed;
        _toolBlocksPointerActions = blockPointerActions;
        _allowHeldCardScroll = allowHeldCardScroll;
        HeldCardScrollActive = false;
    }

    public bool ToolPrimaryPressed => _toolPrimaryPressed;
    internal bool HeldCardScrollActive { get; private set; }

    // context menu open freezes the camera, so the mouse deflects the ray off head-forward instead. yaw, pitch in
    // radians. the laser cursor stays the only cursor -xlinka
    private float2 _desktopAimOffset;

    public void SetDesktopAimOffset(in float2 yawPitch)
    {
        _desktopAimOffset = yawPitch;
    }

    // while set only hits under this slot count and world colliders don't block. set while the context menu is open
    // so the laser can only touch the menu -xlinka
    private Slot? _exclusiveRoot;

    public void SetExclusiveRoot(Slot? root)
    {
        _exclusiveRoot = root;
    }

    // dormant = no cast, visuals pulled offscreen. the userspace dash pointer toggles it with the dash so a closed
    // dash leaves no stray cursor and no raycasts -xlinka
    private bool _dormant;

    public void SetDormant(bool dormant)
    {
        _dormant = dormant;
        if (dormant)
            _touchpadScroll.Reset();
    }

    // desktop userspace pointer with the dash open holds the cursor whether it hits or not
    public bool ClaimsDesktop { get; set; }

    public enum Role
    {
        World,
        Userspace,
    }

    private Role _role = Role.World;
    // yielded this frame = the other space had the hand, hover dropped. clamp = beam draw distance instead (world
    // role only), -1 for none
    private bool _yielded;
    private float _yieldClamp = -1f;
    // cast result before a yield dropped it
    private bool _rawHitFound;

    public Role LaserRole => _role;
    public bool YieldedToOtherSpace => _yielded;
    public float YieldClamp => _yieldClamp;
    public bool RawHitFound => _rawHitFound;
    public float BeamLength => _lastDirectHitDistance;

    public void SetRole(Role role)
    {
        _role = role;
    }

    public void ArmRaySmoothing(bool armed, float? speedOverride = null)
    {
        if (!armed)
        {
            _raySmoothSpeed = null;
            _hasSmoothedRay = false;
            return;
        }

        float speed = speedOverride ?? SmoothSpeed.Value;
        _raySmoothSpeed = speed > 0f ? speed : null;
        if (_raySmoothSpeed == null)
        {
            _hasSmoothedRay = false;
        }
    }

    // geometry only no re-cast, hover hit slot and hit distance stay
    // call right before writing the holder pose so beam and load stay together -xlinka
    public void RefreshHeldAim(float delta)
    {
        if (_dormant || _beamSlot == null || IsRemoteUserLaser())
        {
            return;
        }

        float3 origin;
        float3 direction;
        float3 endPoint;
        float cursorDistance;

        if (_externalAim && _hasAimPoint)
        {
            // re-aim from the hand at the casts point, cursor size keeps CAST distance, reticle measures from the eye - xlinka
            if (_holdDistance is float held)
                _aimPoint = TryGetViewHoldPoint(held, out var viewPoint) ? viewPoint
                    : _castOrigin + _castDirection * AlongRayAtHandReach(_castOrigin, _castDirection, held);
            AnchorRayAtHand(_aimPoint, delta, advance: true);
            origin = _rayOrigin;
            direction = _rayDirection;
            // visible beam ends at the camera's grip point when the view holds the carry -xlinka
            if (_holdDistance is float externalHold)
            {
                endPoint = TryGetViewHoldPoint(externalHold, out var viewEnd) ? viewEnd : origin + direction * externalHold;
                cursorDistance = (endPoint - (Engine.Current?.InputInterface?.DesktopCameraPosition ?? origin)).Length;
            }
            else
            {
                endPoint = _currentTarget != null
                    ? _aimPoint
                    : origin + direction * (_aimPoint - origin).Length;
                cursorDistance = MathF.Max(_lastCastDistance, 0f);
            }
        }
        else
        {
            ResolveRayPose(out origin, out direction);
            ApplyRaySmoothing(ref origin, ref direction, delta, advance: true);
            _rayOrigin = origin;
            _rayDirection = direction;

            if (_holdDistance is float hold && !EndsPastLoad)
            {
                endPoint = origin + direction * hold;
                cursorDistance = hold;
            }
            else
            {
                // hovered, end stays on the surface. nothing hovered, same distance as the cast down the new ray
                cursorDistance = MathF.Max(_lastDirectHitDistance, 0f);
                endPoint = _currentTarget != null
                    ? _currentHitPoint
                    : origin + direction * cursorDistance;
            }
        }

        float3 visualOrigin = origin;
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive && Slot != null)
        {
            visualOrigin = Slot.GlobalPosition;
        }

        float3 visualDir = endPoint - visualOrigin;
        float visualLen = visualDir.Length;
        visualDir = visualLen > 0.0001f ? visualDir / visualLen : direction;

        // zero delta, beam visual smoothing already stepped during the cast this frame
        PositionBeam(visualOrigin, visualDir, visualLen, HoldMarkOr(endPoint), 0f);
        // cursor scale uses ORIGIN-to-cursor distance, not hand-to-cursor like the beam, or the reticle changes size
        // between this pass and the cast on desktop (ray off the head, beam off the hand) -xlinka
        OrientCursor(cursorDistance);
    }

    private void ApplyRaySmoothing(ref float3 origin, ref float3 direction, float delta, bool advance)
    {
        if (_raySmoothSpeed is not float baseSpeed)
        {
            _hasSmoothedRay = false;
            return;
        }

        var space = Slot?.ActiveUserRoot?.Slot;
        float3 rawOrigin = space != null ? space.GlobalPointToLocal(origin) : origin;
        float3 rawDirection = space != null ? space.GlobalDirectionToLocal(direction) : direction;
        float rawLength = rawDirection.Length;
        if (rawLength <= 0.0001f)
        {
            _hasSmoothedRay = false;
            return;
        }
        rawDirection /= rawLength;

        if (!_hasSmoothedRay)
        {
            _smoothedRayOriginLocal = rawOrigin;
            _smoothedRayDirectionLocal = rawDirection;
            _hasSmoothedRay = true;
            return;
        }

        if (advance)
        {
            float angle = float3.Angle(_smoothedRayDirectionLocal, rawDirection) * (180f / MathF.PI);
            float start = SteadyStartAngle.Value;
            float end = SteadyEndAngle.Value;
            float x = end > start
                ? System.Math.Clamp((angle - start) / (end - start), 0f, 1f)
                : (angle > start ? 1f : 0f);
            x = MathF.Pow(x, MathF.Max(SmoothModulateExponent.Value, 0.0001f));
            if (float.IsNaN(x) || float.IsInfinity(x))
            {
                x = 0f;
            }

            float multiplier = MathF.Max(SteadyStrength.Value, 1f);
            float speed = baseSpeed * (1f + (multiplier - 1f) * x);
            float t = System.Math.Clamp(1f - MathF.Exp(-speed * MathF.Max(delta, 0f)), 0f, 1f);

            _smoothedRayOriginLocal = float3.Lerp(_smoothedRayOriginLocal, rawOrigin, t);
            float3 blended = float3.Lerp(_smoothedRayDirectionLocal, rawDirection, t);
            // near-180 flip in one frame lerps to zero length, snap to the raw direction
            _smoothedRayDirectionLocal = blended.Length > 0.0001f ? blended.Normalized : rawDirection;
        }

        origin = space != null ? space.LocalPointToGlobal(_smoothedRayOriginLocal) : _smoothedRayOriginLocal;
        float3 outDirection = space != null
            ? space.LocalDirectionToGlobal(_smoothedRayDirectionLocal)
            : _smoothedRayDirectionLocal;
        direction = outDirection.Length > 0.0001f ? outDirection.Normalized : direction;
    }

    private void HideVisuals()
    {
        _laserVisibleLerp = 0f;
        if (_beamSlot != null) SetIfChanged(_beamSlot.ActiveSelf, false);
        if (_cursorSlot != null) SetIfChanged(_cursorSlot.ActiveSelf, false);
        if (_directCursorSlot != null) SetIfChanged(_directCursorSlot.ActiveSelf, false);
        if (_directLineSlot != null) SetIfChanged(_directLineSlot.ActiveSelf, false);
        if (_beamRenderer != null) SetIfChanged(_beamRenderer.Enabled, false);
        if (_cursorRenderer != null) SetIfChanged(_cursorRenderer.Enabled, false);
        if (_directCursorRenderer != null) SetIfChanged(_directCursorRenderer.Enabled, false);
        _tooltip.Hide();
    }

    public void RefreshNow(float delta)
    {
        long frame = Engine.Current?.FrameCount ?? -1;
        if (frame >= 0 && _lastRefreshFrame == frame)
        {
            return;
        }

        _lastRefreshFrame = frame;

        if (IsRemoteUserLaser())
        {
            _touchpadScroll.Reset();
            HideLocalCursor();
            ApplyRemoteBeamGate();
            return;
        }

        CastAndUpdate(delta);
    }

    // beam visibility fields replicate as the owner sees them so gate on a local renderer property, the view range - xlinka
    private void ApplyRemoteBeamGate()
    {
        if (_beamRenderer == null || _beamRenderer.IsDestroyed)
        {
            // replicated beam can land after OnStart, keep trying to adopt it
            TryAdoptNetworkedBeam();
            if (_beamRenderer == null || _beamRenderer.IsDestroyed)
                return;
        }
        float wanted = ShowToOthers.Value ? 0f : RemoteHiddenViewDistance;
        if (_beamRenderer.MaxViewDistance == wanted)
            return;
        _beamRenderer.MaxViewDistance = wanted;
        _beamRenderer.ViewDistanceFadeMargin = 0f;
        _beamRenderer.MarkChangeDirty();
    }

    private bool IsRemoteUserLaser()
    {
        var owningUser = Slot?.ActiveUser;
        var localUser = World?.LocalUser;
        return owningUser != null && localUser != null && !ReferenceEquals(owningUser, localUser);
    }

    // only the focused world's hand counts. the user's copy in a background world casts too and its distances must
    // not feed the focused hand
    private bool IsInFocusedWorld()
    {
        var focused = Engine.Current?.WorldManager?.FocusedWorld;
        return focused == null || ReferenceEquals(focused, World);
    }

    private void HideLocalCursor()
    {
        if (_cursorSlot != null) SetIfChanged(_cursorSlot.ActiveSelf, false);
        if (_directCursorSlot != null) SetIfChanged(_directCursorSlot.ActiveSelf, false);
        if (_directLineSlot != null) SetIfChanged(_directLineSlot.ActiveSelf, false);
        if (_cursorRenderer != null) SetIfChanged(_cursorRenderer.Enabled, false);
        if (_directCursorRenderer != null) SetIfChanged(_directCursorRenderer.Enabled, false);
    }

    private void BuildBeamVisual()
    {
        if (!TryAdoptNetworkedBeam() && !MayMintBeam())
        {
            _awaitingBeam = true;
            return;
        }
        _awaitingBeam = false;
        using (World?.EnterHostRigScope(Slot))
            BuildNetworkedBeam();
        BuildLocalCursorParts();
    }

    private bool _awaitingBeam;
    private int _beamWaitFrames;

    private bool MayMintBeam() => Slot != null && (Slot.IsUnderLocalUser || Slot.ActiveUserRoot == null);

    private void TryFinishBeam()
    {
        if (++_beamWaitFrames < 6)
            return;
        _beamWaitFrames = 0;
        if (Slot == null || Slot.IsDestroyed || (Slot.FindChild("InteractionLaserVisual") == null && !MayMintBeam()))
            return;
        try
        {
            BuildBeamVisual();
        }
        catch (UnauthorizedAccessException)
        {
            _awaitingBeam = true;
        }
    }

    // every peer runs this, only the owner mints. adopting must not touch values or it clobbers the owners
    // owner write not authorized yet = AddSlot throws and the startup retry heals it -xlinka
    private void BuildNetworkedBeam()
    {
        if (TryAdoptNetworkedBeam())
        {
            if (Slot?.ActiveUser is { } owner && ReferenceEquals(owner, World?.LocalUser))
                BandBeam();
            return;
        }

        _beamSlot = Slot.AddSlot("InteractionLaserVisual");
        BandBeam();

        _beamMesh = _beamSlot.AttachComponent<CurvedBeamMesh>();
        _beamMesh.Radius.Value = BeamRadius.Value * VisualScale();
        _beamMesh.Sides.Value = 6;
        _beamMesh.Segments.Value = 16;
        _beamMesh.Capped.Value = true;
        _beamMesh.StartPoint.Value = float3.Zero;
        _beamMesh.AimPoint.Value = float3.Backward * BeamIdleLength;
        _beamMesh.EndPoint.Value = float3.Backward * BeamIdleLength;
        _beamMesh.StartColor.Value = IdleColor.Value.ToLDR();
        _beamMesh.EndColor.Value = IdleColor.Value.ToLDR();

        var matSlot = _beamSlot.AddSlot("InteractionLaserMaterial");
        _beamMaterial = matSlot.AttachComponent<UnlitOverlayMaterial>();
        _beamMaterial.BaseColor.Value = colorHDR.White;
        _beamMaterial.HiddenColor.Value = new colorHDR(0.5f, 0.5f, 0.5f, 0.35f);
        _beamMaterial.UseVertexColor.Value = true;
        _beamMaterial.BlendMode.Value = BlendMode.Additive;
        _beamMaterial.Culling.Value = Culling.None;
        _beamMaterial.RenderQueue.Value = 4010;

        _beamRenderer = _beamSlot.AttachComponent<MeshRenderer>();
        _beamRenderer.Mesh.Target = _beamMesh;
        _beamRenderer.Material.Target = _beamMaterial;
        _beamRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
        _beamRenderer.SortingOrder.Value = 110;

        _pointSlot = _beamSlot.AddSlot("Point");
        _pointSlot.LocalPosition.Value = float3.Backward * BeamIdleLength;

        _beamSlot.ActiveSelf.Value = false;
    }

    private bool TryAdoptNetworkedBeam()
    {
        var existing = Slot?.FindChild("InteractionLaserVisual");
        if (existing == null)
            return false;
        _beamSlot = existing;
        _beamMesh = existing.GetComponent<CurvedBeamMesh>();
        _beamRenderer = existing.GetComponent<MeshRenderer>();
        _beamMaterial = existing.FindChild("InteractionLaserMaterial")?.GetComponent<UnlitOverlayMaterial>();
        _pointSlot = existing.FindChild("Point");
        return true;
    }

    private void BandBeam()
    {
        if (_beamSlot == null || _beamSlot.IsDestroyed || _beamSlot.GetComponent<RenderLayerOverride>() != null)
            return;
        _beamSlot.AttachComponent<RenderLayerOverride>().Layer.Value = RenderLayerOverride.PointerLayer;
    }

    // above the dash band. SortingOffset = RenderQueue + SortingOrder, same offsets UserspaceRenderBands lifts to
    // the queue has to fold to the top priority too or the hand menu and keyboard outrank the cursor unlifted
    // only this machine's cursors draw, a remote laser hides them -xlinka
    private const int CursorRenderQueue = UserspaceRenderBands.TopQueue;
    private const int DirectCursorRenderQueue = UserspaceRenderBands.TopQueue;
    private const int CursorSortingOrder = UserspaceRenderBands.Cursor - CursorRenderQueue;
    private const int DirectCursorSortingOrder = UserspaceRenderBands.DirectCursor - DirectCursorRenderQueue;

    // local parts dont arrive with an adopted beam, each peer builds its own and FindChild first keeps it idempotent
    // hit-testing and dash clicks use the ray pose never these slots -xlinka
    private void BuildLocalCursorParts()
    {
        if (_pointSlot == null || _beamSlot == null) return;

        _cursorSlot = _pointSlot.FindChild("Cursor");
        if (_cursorSlot == null)
        {
            _cursorSlot = _pointSlot.AddLocalSlot("Cursor");
            _cursorMaterial = _cursorSlot.AttachComponent<UnlitOverlayMaterial>();
            _cursorMaterial.BlendMode.Value = BlendMode.Additive;
            _cursorMaterial.BaseColor.Value = colorHDR.White;
            _cursorMaterial.HiddenColor.Value = new colorHDR(1f, 1f, 1f, 0.35f);
            _cursorMaterial.UseVertexColor.Value = true;
            _cursorMaterial.RenderQueue.Value = CursorRenderQueue;

            _cursorRootSlot = _cursorSlot.AddSlot("Image");
            var cursorMesh = _cursorRootSlot.AttachComponent<QuadMesh>();
            _vrCursorMesh = cursorMesh;
            cursorMesh.Size.Value = float2.One * CursorSize.Value;
            cursorMesh.DoubleSided.Value = true;
            cursorMesh.Color = color.White;

            _cursorRenderer = _cursorRootSlot.AttachComponent<MeshRenderer>();
            _cursorRenderer.Mesh.Target = cursorMesh;
            _cursorRenderer.Material.Target = _cursorMaterial;
            _cursorRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
            // SortingOffset = material RenderQueue + SortingOrder, uncapped. cursor band sits above the dash's ~20000 -xlinka
            _cursorRenderer.SortingOrder.Value = CursorSortingOrder;
        }
        else
        {
            _cursorMaterial = _cursorSlot.GetComponent<UnlitOverlayMaterial>();
            _cursorRootSlot = _cursorSlot.FindChild("Image");
            _cursorRenderer = _cursorRootSlot?.GetComponent<MeshRenderer>();
            _vrCursorMesh = _cursorRootSlot?.GetComponent<QuadMesh>();
        }

        _desktopCursorMesh = _cursorRootSlot?.GetOrAttachComponent<ReticleMesh>();

        _directCursorSlot = _beamSlot.FindChild("DirectCursor");
        if (_directCursorSlot == null)
        {
            _directCursorSlot = _beamSlot.AddLocalSlot("DirectCursor");
            _directCursorMaterial = _directCursorSlot.AttachComponent<UnlitOverlayMaterial>();
            _directCursorMaterial.BlendMode.Value = BlendMode.Additive;
            _directCursorMaterial.BaseColor.Value = new colorHDR(1f, 1f, 1f, 0.25f);
            _directCursorMaterial.HiddenColor.Value = new colorHDR(1f, 1f, 1f, 0.15f);
            _directCursorMaterial.UseVertexColor.Value = true;
            _directCursorMaterial.RenderQueue.Value = DirectCursorRenderQueue;

            var directCursorMesh = _directCursorSlot.AttachComponent<QuadMesh>();
            directCursorMesh.Size.Value = float2.One * (CursorSize.Value * 0.75f);
            directCursorMesh.DoubleSided.Value = true;
            directCursorMesh.Color = new color(1f, 1f, 1f, 0.25f);

            _directCursorRenderer = _directCursorSlot.AttachComponent<MeshRenderer>();
            _directCursorRenderer.Mesh.Target = directCursorMesh;
            _directCursorRenderer.Material.Target = _directCursorMaterial;
            _directCursorRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
            _directCursorRenderer.SortingOrder.Value = DirectCursorSortingOrder;
        }
        else
        {
            _directCursorMaterial = _directCursorSlot.GetComponent<UnlitOverlayMaterial>();
            _directCursorRenderer = _directCursorSlot.GetComponent<MeshRenderer>();
        }

        _directLineSlot = _beamSlot.FindChild("DirectLine");
        if (_directLineSlot == null)
        {
            _directLineSlot = _beamSlot.AddLocalSlot("DirectLine");
            _directLineMesh = _directLineSlot.AttachComponent<SegmentMesh>();
            _directLineMesh.Radius.Value = BeamRadius.Value * 0.75f * VisualScale();
            _directLineMesh.Sides.Value = 6;
            _directLineMesh.From.Value = float3.Backward * BeamIdleLength;
            _directLineMesh.To.Value = float3.Backward * BeamIdleLength;
            _directLineMesh.FromColor.Value = new color(1f, 1f, 1f, 0.18f);
            _directLineMesh.ToColor.Value = new color(1f, 1f, 1f, 0.18f);

            _directLineMaterial = _directLineSlot.AttachComponent<UnlitOverlayMaterial>();
            _directLineMaterial.BlendMode.Value = BlendMode.Additive;
            _directLineMaterial.BaseColor.Value = colorHDR.White;
            _directLineMaterial.HiddenColor.Value = new colorHDR(1f, 1f, 1f, 0.35f);
            _directLineMaterial.UseVertexColor.Value = true;
            _directLineMaterial.RenderQueue.Value = 4000;

            _directLineRenderer = _directLineSlot.AttachComponent<MeshRenderer>();
            _directLineRenderer.Mesh.Target = _directLineMesh;
            _directLineRenderer.Material.Target = _directLineMaterial;
            _directLineRenderer.ShadowCastMode.Value = ShadowCastMode.Off;
            _directLineRenderer.SortingOrder.Value = 100;
        }
        else
        {
            _directLineMesh = _directLineSlot.GetComponent<SegmentMesh>();
            _directLineMaterial = _directLineSlot.GetComponent<UnlitOverlayMaterial>();
            _directLineRenderer = _directLineSlot.GetComponent<MeshRenderer>();
        }

        SetIfChanged(_cursorSlot.ActiveSelf, false);
        SetIfChanged(_directCursorSlot.ActiveSelf, false);
        SetIfChanged(_directLineSlot.ActiveSelf, false);
    }

    private void CastAndUpdate(float delta)
    {
        if (_beamSlot == null || World?.RootSlot == null) return;

        if (_dormant)
        {
            if (_currentTarget != null) UpdatePointerTarget(null, _rayOrigin, _rayDirection, false);
            _currentTarget = null;
            _currentHitSlot = null;
            _colliderHitSlot = null;
            _currentHitPreferred = false;
            _hasAnchor = false;
            _anchorSlot = null;
            _pressTarget = null;
            _pressWasDown = false;
            _hasPointerSmoothing = false;
            _pointerSmoothed = false;
            _hasAimPoint = false;
            _yielded = false;
            _yieldClamp = -1f;
            _rawHitFound = false;
            _laserActive = false;
            ClearLaserTimeout();
            _showOthersActivation = 0f;
            _desktopActivity = 0f;
            SetIfChanged(ShowToOthers, false);
            HideVisuals();
            ApplyRenderBand(null, false);
            return;
        }

        float maxDist = Reach();
        // load bounds the cast, only panels between the hand and the load count
        bool holdingOnBeam = _holdDistance.HasValue;
        float castDist = holdingOnBeam ? MathF.Min(maxDist, _holdDistance!.Value + _holdReachPast) : maxDist;
        float carryEnd = castDist;
        if (_holdSeesPanels)
            castDist = maxDist;
        BuildRayExclude();
        _externalAim = UseExternalCameraAim(Engine.Current?.InputInterface);
        ResolveRayPose(out float3 origin, out float3 direction);
        // read only, RefreshHeldAim steps it, a second step doubles the rate and damping goes frame order dependent, shit
        // external camera = cast stays crosshair exact, smoothing moves to the hand ray - xlinka
        if (!_externalAim)
        {
            ApplyRaySmoothing(ref origin, ref direction, delta, advance: false);
        }
        _rayOrigin = origin;
        _rayDirection = direction;
        _castOrigin = origin;
        _castDirection = direction;
        // cast just past the carried point. third person keeps hand reach, free camera and panel focus place it from
        // the view so moving the cursor can't drag it around the hand -xlinka
        float heldAlong = 0f;
        if (_externalAim && holdingOnBeam && Slot != null)
        {
            // which side of the hand (as the view sees it) the load was picked up on, kept for the whole carry
            if (!_heldSideKnown)
            {
                _heldNear = _hasAimPoint
                    && float3.Dot(_aimPoint - origin, direction) < float3.Dot(Slot.GlobalPosition - origin, direction);
                _heldSideKnown = true;
            }
            heldAlong = TryGetViewHoldPoint(_holdDistance!.Value, out var viewPoint)
                ? MathF.Max(0f, float3.Dot(viewPoint - origin, direction))
                : AlongRayAtHandReach(origin, direction, _holdDistance!.Value);
            if (!_holdSeesPanels)
                castDist = MathF.Min(maxDist, heldAlong + _holdReachPast);
        }
        else
        {
            _heldSideKnown = false;
        }

        // THE POINTER RAY
        // target comes off the raw ray and holds, the steadied ray is only tested against it and never cast again - xlinka
        bool vrAim = Engine.Current?.InputInterface?.IsVRActive == true && !_externalAim;
        bool carrySmoothed = _raySmoothSpeed != null;
        StepPointerSmoothing(origin, direction, delta,
            damp: vrAim && !carrySmoothed && !holdingOnBeam && (_laserActive || _laserVisibleLerp > 0f),
            follow: vrAim && carrySmoothed);

        bool exclusive = _exclusiveRoot != null && !_exclusiveRoot.IsDestroyed;

        // one cast feeds both the blocking distance and the shape hit resolve, same ray same args, two casts double the
        // physics cost per hand per frame and each can re-issue up to RaycastSkipLimit times on filtered hits - xlinka
        _castHitValid = false;
        float blockingDistance = castDist;
        _colliderHitSlot = null;
        _colliderHitPoint = float3.Zero;
        _colliderHitNormal = float3.Zero;
        if (!exclusive && TryFindNearestColliderHitDistance(origin, direction, castDist, out float colliderHitDistance))
        {
            blockingDistance = colliderHitDistance;
        }

        _hitBuffer.Clear();
        CollectInteractionHits(World, origin, direction, castDist, blockingDistance, pointerTargetsOnly: holdingOnBeam);

        if (exclusive)
        {
            for (int i = _hitBuffer.Count - 1; i >= 0; i--)
            {
                var hitSlot = _hitBuffer[i].Slot;
                if (hitSlot == null || (hitSlot != _exclusiveRoot && !hitSlot.IsDescendantOf(_exclusiveRoot!)))
                {
                    _hitBuffer.RemoveAt(i);
                }
            }
        }

        if (_role == Role.Userspace)
            KeepDrawnOnTop();

        // direct panel hits beat ordinary hover spheres behind them, preferred editor spheres stay exempt - xlinka
        float panelDistance = float.PositiveInfinity;
        for (int i = 0; i < _hitBuffer.Count; i++)
        {
            if (_hitBuffer[i].Sphere || _hitBuffer[i].Target is not ILaserPointerTarget) continue;
            panelDistance = MathF.Min(panelDistance, _hitBuffer[i].Distance);
        }
        if (!float.IsPositiveInfinity(panelDistance))
        {
            float aim = MathF.Max(DefaultHoverRadius.Value, 0f);
            for (int i = _hitBuffer.Count - 1; i >= 0; i--)
            {
                var hit = _hitBuffer[i];
                if (!hit.Sphere || hit.Preferred) continue;
                if (hit.CentreDepth > panelDistance || hit.CentreMiss > aim)
                    _hitBuffer.RemoveAt(i);
            }
        }

        // PREFERRED HITS TAKE THE WHOLE SELECTION
        // a gizmo arrow sits inside its object, so only dropping the ordinary hits here makes it reachable -xlinka
        bool anyPreferred = false;
        for (int i = 0; i < _hitBuffer.Count; i++)
        {
            if (!_hitBuffer[i].Preferred) continue;
            anyPreferred = true;
            break;
        }
        if (anyPreferred)
        {
            for (int i = _hitBuffer.Count - 1; i >= 0; i--)
            {
                if (!_hitBuffer[i].Preferred)
                    _hitBuffer.RemoveAt(i);
            }
        }

        IInteractionTarget? hoveredTarget = null;
        Slot? hoveredSlot = null;
        float hoveredDistance = castDist;
        float3 hoveredHitPoint = float3.Zero;
        bool hoveredPreferred = false;
        // hit came from this frame's cast, not a target held while the beam is off it
        bool hoveredFresh = false;

        int nearestIndex = -1;
        float nearestDistance = blockingDistance;
        for (int i = 0; i < _hitBuffer.Count; i++)
        {
            if (nearestIndex < 0 || _hitBuffer[i].Distance < nearestDistance)
            {
                nearestDistance = _hitBuffer[i].Distance;
                nearestIndex = i;
            }
        }

        // WHAT THE BEAM KEEPS
        // holds in order, press target until release, a hair nearer hit doesnt take over, EdgeHoldAngle past an edge
        // panel in front of a grab surface, preferred hit or anything clearly nearer takes over at once -xlinka
        int selectedIndex = -1;
        bool held = false;
        float3 heldPoint = float3.Zero;
        float heldDistance = 0f;
        // deep level is a second press under a held one, easing off ends an unmoved press and a drag keeps its hold
        // without this a trigger resting past the press point keeps the first panel till fully released
        ReadDeepEdges(out bool deepPressed, out bool deepReleased);
        if (_pressTarget != null && _pressWasDown && _toolPrimaryPressed)
        {
            if (deepReleased && !PressHasTravelled(direction))
                _pressTarget = null;
            else if (deepPressed && nearestIndex >= 0 && !CurrentIsNearest(nearestDistance))
                _pressTarget = null;
        }
        bool pressHolding = PressHoldsTarget(exclusive, holdingOnBeam);
        if (pressHolding)
        {
            selectedIndex = IndexOfCurrentTarget();
            if (selectedIndex < 0)
            {
                float depth = _hasAnchor && _anchorSlot != null && !_anchorSlot.IsDestroyed
                    ? (_anchorSlot.LocalPointToGlobal(_anchorLocal) - origin).Length
                    : _currentHitDistance;
                held = true;
                heldDistance = MathF.Min(MathF.Max(depth, 0f), castDist);
                heldPoint = origin + direction * heldDistance;
            }
        }
        else if (nearestIndex >= 0)
        {
            selectedIndex = nearestIndex;
            var nearest = _hitBuffer[nearestIndex];
            bool takesOver = (nearest.Target is ILaserPointerTarget && _currentTarget is not ILaserPointerTarget)
                || (anyPreferred && !_currentHitPreferred);
            if (_currentTarget != null && !takesOver)
            {
                int currentIndex = IndexOfCurrentTarget();
                if (currentIndex >= 0)
                {
                    if (_hitBuffer[currentIndex].Distance <= nearestDistance + DepthHoldTolerance(nearestDistance))
                        selectedIndex = currentIndex;
                }
                else if (TryHoldAtEdge(origin, direction, nearestDistance, exclusive, holdingOnBeam, out heldPoint, out heldDistance))
                {
                    selectedIndex = -1;
                    held = true;
                }
            }
        }
        else if (TryHoldAtEdge(origin, direction, blockingDistance, exclusive, holdingOnBeam, out heldPoint, out heldDistance))
        {
            held = true;
        }

        if (selectedIndex >= 0)
        {
            var selected = _hitBuffer[selectedIndex];
            var promoted = PromoteToHighestPriority(selected.Target, selected.Slot);
            hoveredTarget = promoted;
            hoveredSlot = selected.Slot;
            hoveredDistance = selected.Distance;
            hoveredHitPoint = selected.HitPoint;
            hoveredPreferred = selected.Preferred;
            hoveredFresh = true;
        }
        else if (held)
        {
            hoveredTarget = _currentTarget;
            hoveredSlot = _currentHitSlot;
            hoveredDistance = heldDistance;
            hoveredHitPoint = heldPoint;
            // same target as last frame keeps its selection class, so a handle the ray slid off for one frame doesn't
            // get occluded by the object it sits in
            hoveredPreferred = _currentHitPreferred;
        }

        // HAND OWNERSHIP BETWEEN THE TWO SPACES, VR and per hand
        // the userspace laser casts first and owns the hand while on anything in userspace, however near the world hit - xlinka
        _rawHitFound = hoveredTarget != null || _colliderHitSlot != null || holdingOnBeam;
        bool yield = false;
        float yieldClamp = -1f;
        var spaceInput = Engine.Current?.InputInterface;
        var side = ControllerSide.Value;
        if (_role == Role.World && spaceInput != null && spaceInput.IsVRActive && IsInFocusedWorld()
            && spaceInput.IsUserspaceLaserActive(side))
        {
            yield = true;
            yieldClamp = MathF.Min(spaceInput.UserspaceLaserHitDistance(side), maxDist);
            if (float.IsInfinity(yieldClamp) || float.IsNaN(yieldClamp))
                yieldClamp = -1f;
        }
        _yielded = yield;
        _yieldClamp = yieldClamp;
        if (yield)
        {
            hoveredTarget = null;
            hoveredSlot = null;
            hoveredDistance = castDist;
            hoveredHitPoint = float3.Zero;
            hoveredPreferred = false;
        }

        bool isVrNow = spaceInput?.IsVRActive == true;
        bool active = ResolveLaserActive(delta, hoveredTarget != null, spaceInput, isVrNow);
        _restingCanvas = null;
        if (_role == Role.World && !active && !LaserVisible && hoveredTarget != null)
        {
            if (!isVrNow && hoveredTarget is Helio.UI.Canvas restingOn)
            {
                _restingCanvas = restingOn;
                _restingPoint = hoveredHitPoint;
            }
            hoveredTarget = null;
            hoveredSlot = null;
            hoveredDistance = castDist;
            hoveredHitPoint = float3.Zero;
            hoveredPreferred = false;
        }

        TrackPressTarget(hoveredTarget, deepPressed, direction);

        if (!ReferenceEquals(hoveredTarget, _currentTarget))
        {
            ClearCurrentTarget();
            _currentTarget = hoveredTarget;
            _currentRayTarget = hoveredTarget as RayTarget;
            _currentRayTarget?.NotifyHoverEntered();
            PulseOnLanding(hoveredTarget, isVrNow);
            TargetChanged?.Invoke(_currentTarget);
        }
        if (hoveredTarget == null)
        {
            _hasAnchor = false;
            _anchorSlot = null;
        }
        else if (hoveredFresh && hoveredSlot != null)
        {
            _anchorSlot = hoveredSlot;
            _anchorLocal = hoveredSlot.GlobalPointToLocal(hoveredHitPoint);
            _hasAnchor = true;
        }

        float3 pointerOrigin = origin;
        float3 pointerDirection = direction;
        bool endOnSmoothedRay = false;
        if (hoveredTarget is ILaserPointerTarget pointerTarget)
        {
            if (_pointerSmoothed)
            {
                if (pointerTarget.TryGetLaserPointerHit(this, _smoothedRayOrigin, _smoothedRayDirection, castDist, out var smoothHit))
                {
                    pointerOrigin = _smoothedRayOrigin;
                    pointerDirection = _smoothedRayDirection;
                    hoveredHitPoint = smoothHit.Point;
                    hoveredDistance = smoothHit.Distance;
                    endOnSmoothedRay = true;
                }
                else if (pressHolding)
                {
                    pointerOrigin = _smoothedRayOrigin;
                    pointerDirection = _smoothedRayDirection;
                }
            }
            if (pressHolding && held && !endOnSmoothedRay
                && pointerTarget.TryGetLaserDragPoint(this, pointerOrigin, pointerDirection, out var dragPoint))
            {
                hoveredHitPoint = dragPoint;
                hoveredDistance = MathF.Min((dragPoint - origin).Length, castDist);
                endOnSmoothedRay = _pointerSmoothed;
            }
        }

        if (hoveredTarget != null)
        {
            hoveredHitPoint = ApplyHitPointSmoothing(hoveredSlot, hoveredHitPoint, delta);
        }
        else
        {
            _hasSmoothedHitPoint = false;
        }
        _currentHitSlot = hoveredSlot;
        _currentHitPoint = hoveredHitPoint;
        _currentHitDistance = hoveredDistance;
        _currentHitPreferred = hoveredTarget != null && hoveredPreferred;

        UpdatePointerTarget(hoveredTarget as ILaserPointerTarget, pointerOrigin, pointerDirection, _toolPrimaryPressed);
        ProcessPointerActions(delta);

        bool clampedAtUserspace = yieldClamp >= 0f;
        bool endsOnLoad = holdingOnBeam && !EndsPastLoad;
        float beamLength = endsOnLoad
            ? (_externalAim && Slot != null ? heldAlong : carryEnd)
            : hoveredTarget != null
                ? hoveredDistance
                : (clampedAtUserspace ? yieldClamp : blockingDistance);
        float3 beamEndPoint = !endsOnLoad && hoveredTarget != null
            ? _currentHitPoint
            : new float3(
                origin.x + direction.x * beamLength,
                origin.y + direction.y * beamLength,
                origin.z + direction.z * beamLength);

        float3 visualEndPoint = beamEndPoint;
        bool cappedMiss = !holdingOnBeam && hoveredTarget == null && !clampedAtUserspace && _colliderHitSlot == null
            && beamLength > BeamIdleLength;
        if (cappedMiss)
        {
            visualEndPoint = new float3(
                origin.x + direction.x * BeamIdleLength,
                origin.y + direction.y * BeamIdleLength,
                origin.z + direction.z * BeamIdleLength);
        }

        _aimPoint = beamEndPoint;
        _hasAimPoint = true;
        _lastCastDistance = beamLength;

        // external camera, the cast comes off the camera, held object and beam hang off the hand so re-anchor here
        // hit distance moves too or a grab shoves the object out by the cameras distance behind the body -xlinka
        if (_externalAim && Slot != null)
        {
            AnchorRayAtHand(beamEndPoint, delta, advance: false);
            _currentHitDistance = (beamEndPoint - _rayOrigin).Length;

            // reticle sizing is distance from the EYE and the cast origin sits off the lens by the body skip, so measure from
            // the camera or the cursor is undersized by however far the view sits behind the avatar - xlinka
            var aimInput = Engine.Current?.InputInterface;
            if (aimInput != null && aimInput.DesktopCameraPoseValid)
            {
                _lastCastDistance = (beamEndPoint - aimInput.DesktopCameraPosition).Length;
            }
        }

        // desktop ray starts at the head and the beam slot replicates
        // anchor it at the hand or peers see it leave the head - xlinka
        float3 visualOrigin = origin;
        var beamInput = Engine.Current?.InputInterface;
        if (beamInput != null && !beamInput.IsVRActive && Slot != null)
        {
            visualOrigin = Slot.GlobalPosition;
        }
        float3 visualDir = visualEndPoint - visualOrigin;
        float visualLen = visualDir.Length;
        visualDir = visualLen > 0.0001f ? visualDir / visualLen : direction;

        PositionBeam(visualOrigin, visualDir, visualLen, HoldMarkOr(visualEndPoint), delta, endOnSmoothedRay);

        if (_beamMesh != null)
        {
            color wantedColor;
            string? tipText = null;
            object? tipAbout = null;
            if (hoveredTarget != null)
            {
                var description = hoveredTarget.GetInteractionDescription(this);
                wantedColor = ResolveCursorColor(in description);
                // only UI elements give a tip, other targets aren't named. the node tool reads out ports and wires -xlinka
                if (EngineSettings.Tooltips)
                {
                    tipText = ScriptNodeTool.TipUnder(this, hoveredTarget, out tipAbout);
                    if (tipText == null && hoveredTarget is Helio.UI.Canvas canvas)
                        tipText = canvas.LaserTip(this);
                }
            }
            else
            {
                wantedColor = IdleColor.Value.ToLDR();
            }
            SetIfChanged(_beamMesh.Radius, BeamRadius.Value * VisualScale());
            // visual distance not cast, on a miss the cast runs to full reach and the cursor fills the bloody screen - xlinka
            float visualDistance = cappedMiss
                ? MathF.Min(_lastCastDistance, BeamIdleLength)
                : _lastCastDistance;
            UpdateLaserVisual(delta, active, hoveredTarget != null, wantedColor, visualDistance);
            UpdateTooltip(hoveredTarget, tipText, tipAbout, holdingOnBeam, delta);
        }
    }

    // placed after the cursor, at its scale, square to the view, lifted with it over the dash and overlay ui
    private void UpdateTooltip(IInteractionTarget? target, string? text, object? about, bool holdingOnBeam, float delta)
    {
        var input = Engine.Current?.InputInterface;
        bool isVr = input?.IsVRActive == true;
        // desktop pointer is the right hand, the off hand casts at the same point
        bool hidden = _cursorSlot == null || !_cursorSlot.ActiveSelf.Value || _laserVisibleLerp <= 0f
            || (!isVr && ControllerSide.Value != Chirality.Right);
        bool busy = _toolPrimaryPressed || holdingOnBeam;
        _tooltip.Update(_pointSlot, target, text, busy, hidden, delta, about);
        if (_pointSlot == null || _cursorSlot == null)
            return;

        floatQ view = input != null && !isVr && input.DesktopCameraPoseValid
            ? input.DesktopCameraRotation
            : FindHeadSlot()?.GlobalRotation ?? floatQ.Identity;
        _tooltip.Place(_pointSlot.GlobalPosition, view, _cursorSlot.LocalScale.Value.x, LiftsOverUi(input, isVr));
    }

    // world targets only, panels tick per control and touch controls pulse on hover
    private void PulseOnLanding(IInteractionTarget? target, bool isVr)
    {
        if (!isVr || _role != Role.World || target == null || target is ILaserPointerTarget || target is Touch.TouchControl)
            return;
        if (!IsInFocusedWorld())
            return;
        // the same thing again after the beam slipped off an edge for a frame or two is no new landing, a hand
        // wobbling on a border would tick for as long as it wobbles
        double now = World?.Time.TotalTime ?? 0.0;
        bool again = ReferenceEquals(target, _lastLanded) && now - _lastLandedTime < RelandQuietSeconds;
        _lastLanded = target;
        _lastLandedTime = now;
        if (again)
            return;
        if (target.GetInteractionDescription(this).Cursor == LaserCursor.Disabled)
            return;
        Touch.Haptics.Pulse(Slot?.ActiveUser, ControllerSide.Value, Touch.TouchHaptics.Light);
    }

    private const double RelandQuietSeconds = 0.5;
    private IInteractionTarget? _lastLanded;
    private double _lastLandedTime = double.NegativeInfinity;

    private bool ResolveLaserActive(float delta, bool hasTarget, InputInterface? input, bool isVr)
    {
        var side = ControllerSide.Value;
        bool holding = _holdDistance.HasValue;

        if (_role == Role.Userspace)
        {
            // on a panel, carrying off one or the desktop dash, live until parked
            _laserActive = hasTarget || holding || (!isVr && ClaimsDesktop);
            return _laserActive;
        }

        bool userspaceOwnsHand = isVr && input != null && input.IsUserspaceLaserActive(side);
        bool userspaceHasHit = isVr && input != null && input.UserspaceLaserHasTarget(side);
        bool active;
        if (!isVr)
        {
            // mouse and arrow are the right hands, the desktop buttons bind there, the off hand still casts but doesnt hover
            // or its hover timeout would clear the right hands highlight on the same button - xlinka
            bool pointerHand = side == Chirality.Right;
            if (pointerHand && input != null && HasDesktopActivity(input, side))
                _desktopActivity = DesktopActivityWindow;
            else
                _desktopActivity = MathF.Max(0f, _desktopActivity - MathF.Max(delta, 0f));
            // free arrow or an open menu on this hand keeps the beam on moving or not
            // timing out under a still arrow drops the hover 2 s after the mouse stops -xlinka
            bool arrow = pointerHand && input != null && input.CursorFree && input.DesktopCursorRayValid;
            active = _toolEquipped || holding || _desktopActivity > 0f || arrow || _contextMenuOpen;
        }
        else
        {
            bool usesLaser = !_toolEquipped || _toolUsesLaser;
            if (!usesLaser)
                _laserTimeout = 0f;
            // timeout only counts down with nothing under the beam and nothing on it
            if (_laserTimeout > 0f && !hasTarget && !holding && !userspaceOwnsHand)
                _laserTimeout -= MathF.Max(delta, 0f);
            // active and on something, keep the timeout full so losing the target gives the whole 2 s
            if (_laserActive && (hasTarget || holding) && usesLaser)
                ResetLaserTimeout();
            if (_toolPrimaryPressed && hasTarget)
                ResetLaserTimeout();

            if (_laserTimeout > 0f)
            {
                active = true;
            }
            else if ((!_toolEquipped || !_toolUsesLaser) && !_contextMenuOpen)
            {
                float strength = ReadTriggerStrength(input, side);
                active = (strength > TriggerActivationStrength || holding) && usesLaser;
            }
            else
            {
                active = true;
            }
            active |= userspaceHasHit;
        }

        active = active && !userspaceOwnsHand;
        if (!active && _laserTimeout > 0f)
            ClearLaserTimeout();
        _laserActive = active;
        return active;
    }

    // through the map so a rebound use press wakes the laser off its own control
    private static float ReadTriggerStrength(InputInterface? input, Chirality side)
        => input?.Actions?.Interaction(side).PressStrength ?? 0f;

    // mouse motion, held button or wheel notch on this hands actions, no dash check, the laser is parked while its open
    private static bool HasDesktopActivity(InputInterface input, Chirality side)
    {
        var mouse = input.Mouse;
        if (mouse != null && mouse.DirectDelta.Value != float2.Zero)
            return true;
        var actions = input.Actions?.Interaction(side);
        if (actions == null)
            return false;
        return actions.Primary.Held || actions.Secondary.Held || actions.Grab.Held
            || actions.Pointer.Value != float2.Zero;
    }

    private void UpdateShowToOthers(float delta)
    {
        bool activity;
        if (_holdDistance.HasValue)
        {
            _showOthersActivation = float.MaxValue;
            activity = true;
        }
        else if (_role == Role.Userspace)
        {
            activity = true;
        }
        else if (_currentTarget != null)
        {
            activity = _currentTarget is not IGrabbable;
        }
        else
        {
            activity = false;
        }

        if (activity)
            _showOthersActivation += MathF.Max(delta, 0f);
        else
            _showOthersActivation = 0f;
        SetIfChanged(ShowToOthers, _showOthersActivation > ShowToOthersDelay);
    }

    private static void SetIfChanged(Sync<colorHDR> field, colorHDR value)
    {
        colorHDR current = field.Value;
        if (current.r != value.r || current.g != value.g ||
            current.b != value.b || current.a != value.a)
        {
            field.Value = value;
        }
    }

    private static void SetIfChanged(Sync<color> field, color value)
    {
        color current = field.Value;
        if (current.r != value.r || current.g != value.g ||
            current.b != value.b || current.a != value.a)
        {
            field.Value = value;
        }
    }

    private static void SetIfChanged(Sync<float3> field, float3 value)
    {
        float3 current = field.Value;
        if (MathF.Abs(current.x - value.x) > 0.0001f ||
            MathF.Abs(current.y - value.y) > 0.0001f ||
            MathF.Abs(current.z - value.z) > 0.0001f)
        {
            field.Value = value;
        }
    }

    private static void SetIfChanged(Sync<float2> field, float2 value)
    {
        float2 current = field.Value;
        if (MathF.Abs(current.x - value.x) > 0.0001f ||
            MathF.Abs(current.y - value.y) > 0.0001f)
        {
            field.Value = value;
        }
    }

    private static void SetIfChanged(Sync<float> field, float value)
    {
        if (MathF.Abs(field.Value - value) > 0.0001f)
        {
            field.Value = value;
        }
    }

    private static void SetIfChanged(Sync<bool> field, bool value)
    {
        if (field.Value != value)
        {
            field.Value = value;
        }
    }

    // cursor colours: green = grab, amber = scale, blue = receive/drop, red = can't interact
    // Default/Activated use the configured hover colour, a target can override outright -xlinka
    private static readonly color GrabCursorColor = new(0.35f, 0.95f, 0.5f, 1f);
    private static readonly color ScaleCursorColor = new(1f, 0.8f, 0.3f, 1f);
    private static readonly color ReceiveCursorColor = new(0.45f, 0.7f, 1f, 1f);
    private static readonly color TextCursorColor = new(0.85f, 0.9f, 1f, 1f);
    private static readonly color DisabledCursorColor = new(0.78f, 0.36f, 0.36f, 1f);

    private color ResolveCursorColor(in InteractionDescription description)
    {
        if (description.OverrideHitColor.HasValue)
        {
            return description.OverrideHitColor.Value;
        }

        return (description.Cursor ?? LaserCursor.Default) switch
        {
            LaserCursor.Grab => GrabCursorColor,
            LaserCursor.Scale => ScaleCursorColor,
            LaserCursor.Receive => ReceiveCursorColor,
            LaserCursor.Text => TextCursorColor,
            LaserCursor.Disabled => DisabledCursorColor,
            _ => HoverColor.Value.ToLDR(),
        };
    }

    private void UpdateLaserVisual(float delta, bool active, bool hasTarget, color targetColor, float pointDistance)
    {
        var input = Engine.Current?.InputInterface;
        bool isVr = input?.IsVRActive == true;
        float visualStep = MathF.Max(delta, 0f) * LaserFadeRate;
        _laserVisibleLerp = Progress01(_laserVisibleLerp, visualStep, active);

        ApplyRenderBand(input, isVr);
        UpdateShowToOthers(delta);

        bool rootVisible = _laserVisibleLerp > 0f;
        // world hands only, a userspace beam stays painted across every popped-out panel the view rests on
        // right side only, the desktop pointer is the right hand and the off hand casts for hit resolution
        bool externalBeam = _role == Role.World && _externalAim && ControllerSide.Value == Chirality.Right
            && (hasTarget || _toolPrimaryPressed || _toolBlocksPointerActions)
            && Engine.Current?.InputInterface?.DesktopViewOnPanel != true
            && !_contextMenuOpen;
        bool beamVisible = rootVisible && (isVr || (ShowDesktopBeam.Value && hasTarget) || externalBeam);
        // world laser yielded to the dash fades out at the panel and drops its reticles at once, the userspace
        // pointer draws its own beam and cursor there
        bool worldYielded = _yielded && _role == Role.World;
        bool cursorVisible = rootVisible && !worldYielded
            && (isVr || (ControllerSide.Value == Chirality.Right
                && EngineSettings.ReticleStyle != EngineSettings.ReticleShape.Off
                && input?.IsDashboardOpen != true));
        bool directVisible = rootVisible && ShowDirectCursor.Value && isVr && !worldYielded;

        UpdateCursorStyle(isVr);

        if (_beamSlot != null) SetIfChanged(_beamSlot.ActiveSelf, rootVisible);
        if (_cursorSlot != null) SetIfChanged(_cursorSlot.ActiveSelf, cursorVisible);
        if (_directCursorSlot != null) SetIfChanged(_directCursorSlot.ActiveSelf, directVisible);
        if (_directLineSlot != null) SetIfChanged(_directLineSlot.ActiveSelf, directVisible);
        if (_beamRenderer != null) SetIfChanged(_beamRenderer.Enabled, beamVisible);
        if (_cursorRenderer != null) SetIfChanged(_cursorRenderer.Enabled, cursorVisible);
        if (_directCursorRenderer != null) SetIfChanged(_directCursorRenderer.Enabled, directVisible);
        if (_directLineRenderer != null) SetIfChanged(_directLineRenderer.Enabled, directVisible);

        if (!rootVisible)
        {
            return;
        }

        // two-half fade. on = beam start lights first then the far end and cursor. off = start goes first and the
        // cursor lingers -xlinka
        float startVisibility = MathF.Pow(MathF.Min(1f, _laserVisibleLerp * 2f), 2.2f);
        float endVisibility = MathF.Pow(MathF.Max(0f, _laserVisibleLerp - 0.5f) * 2f, 2.2f);
        if (!active)
        {
            (startVisibility, endVisibility) = (endVisibility, startVisibility);
        }
        float colorStep = System.Math.Clamp(MathF.Max(delta, 0f) * 10f, 0f, 1f);
        _currentStartColor = color.Lerp(_currentStartColor, _currentEndColor, colorStep);
        _currentEndColor = color.Lerp(_currentEndColor, targetColor, colorStep);

        color startColor = color.Lerp(_currentStartColor, color.White, 0.25f) * startVisibility;
        color endColor = color.Lerp(_currentEndColor, color.White, 0.25f) * endVisibility;
        SetIfChanged(_beamMesh!.StartColor, startColor);
        SetIfChanged(_beamMesh.EndColor, endColor);

        // reticle stays bright but keeps the target colour, not washed to white -xlinka
        color cursorColor = color.Lerp(_currentEndColor, color.White, isVr ? 0.55f : 0.15f);
        cursorColor.a *= endVisibility;
        if (_cursorMaterial != null)
        {
            var tint = new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a);
            SetIfChanged(_cursorMaterial.BaseColor, tint);
            SetIfChanged(_cursorMaterial.HiddenColor, new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a * 0.5f));
        }

        if (_directCursorMaterial != null)
        {
            var directTint = new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a * 0.25f);
            SetIfChanged(_directCursorMaterial.BaseColor, directTint);
            SetIfChanged(_directCursorMaterial.HiddenColor, new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a * 0.15f));
        }

        if (_directLineMaterial != null)
        {
            var lineTint = new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a * 0.25f);
            SetIfChanged(_directLineMaterial.BaseColor, lineTint);
            SetIfChanged(_directLineMaterial.HiddenColor, new colorHDR(cursorColor.r, cursorColor.g, cursorColor.b, cursorColor.a * 0.15f));
        }

        OrientCursor(pointDistance);
        _laserTextureOffset += new float2(0f, delta * 2f);
        if (_beamMaterial != null)
        {
            SetIfChanged(_beamMaterial.TilingOffset, _laserTextureOffset);
            SetIfChanged(_beamMaterial.HiddenTilingOffset, _laserTextureOffset);
        }
    }

    // ui drawn past the depth buffer (radial menu, popped out panels) sorts over the plain beam band and covers the very
    // beam pointing at it, so a beam resting on one goes up over it like over the dash -xlinka
    private bool LiftsOverUi(InputInterface? input, bool isVr)
        => isVr && input != null && (input.IsDashboardOpen || VrKeyboard.LocalShown
            || _currentTarget is Helio.UI.Canvas { IsDestroyed: false, DrawsOverlay: true } or DashSurfacePortal or PanelSurfacePortal);

    private void ApplyRenderBand(InputInterface? input, bool isVr)
    {
        bool lift = LiftsOverUi(input, isVr);
        if (lift)
        {
            _beamRenderer?.SetOverlayOrder(UserspaceRenderBands.Beam, depthTest: false);
            _cursorRenderer?.SetOverlayOrder(UserspaceRenderBands.Cursor, depthTest: false);
            _directCursorRenderer?.SetOverlayOrder(UserspaceRenderBands.DirectCursor, depthTest: false);
            _directLineRenderer?.SetOverlayOrder(UserspaceRenderBands.DirectLine, depthTest: false);
            return;
        }
        _beamRenderer?.ClearOverlayOrder();
        _cursorRenderer?.ClearOverlayOrder();
        _directCursorRenderer?.ClearOverlayOrder();
        _directLineRenderer?.ClearOverlayOrder();
    }

    private static float Progress01(float current, float amount, bool target)
    {
        if (target)
        {
            return System.Math.Clamp(current + amount, 0f, 1f);
        }
        return System.Math.Clamp(current - amount, 0f, 1f);
    }

    private void OrientCursor(float pointDistance)
    {
        if (_pointSlot == null || _cursorSlot == null)
        {
            return;
        }

        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive && input.DesktopCameraPoseValid)
        {
            // desktop is screen-aligned like an OS cursor, a look-at billboard yaws and rolls as it sweeps the view
            _cursorSlot.GlobalRotation = input.DesktopCameraRotation;
        }
        else
        {
            var head = FindHeadSlot();
            float3 viewPosition = head?.GlobalPosition ?? (_rayOrigin - _rayDirection);
            float3 viewUp = head?.Up ?? float3.Up;
            float3 toView = viewPosition - _pointSlot.GlobalPosition;
            if (toView.Length <= 0.0001f)
            {
                toView = -_rayDirection;
            }
            if (viewUp.Length <= 0.0001f)
            {
                viewUp = float3.Up;
            }

            _cursorSlot.GlobalRotation = SafeLookRotation(toView, viewUp);
        }
        float cursorScale = MathF.Max(0.35f * VisualScale(), pointDistance) * 0.6f;
        _cursorSlot.LocalScale.Value = float3.One * cursorScale;

        if (_cursorRootSlot != null)
        {
            if (input?.IsVRActive != true)
            {
                // half the dash radius in screen pixels. camera depth, not ray length, so the circle stays the same
                // size at the edges and in external views
                float depth = input?.DesktopCameraPoseValid == true
                    ? float3.Dot(_pointSlot.GlobalPosition - input.DesktopCameraPosition,
                        input.DesktopCameraRotation * new float3(0f, 0f, -1f))
                    : pointDistance;
                int height = input?.Display.Known == true ? input.Display.Window.y : 1080;
                float fov = input?.DesktopCameraFovY ?? 70f;
                float worldPerPixel = 2f * MathF.Max(0.001f, depth)
                    * MathF.Tan(fov * MathF.PI / 360f) / height;
                _cursorRootSlot.GlobalScale = float3.One * (worldPerPixel * 0.5f);
            }
            else
                _cursorRootSlot.LocalScale.Value = float3.One;
        }

        if (_directCursorSlot != null)
        {
            _directCursorSlot.GlobalRotation = _cursorSlot.GlobalRotation;
            _directCursorSlot.LocalScale.Value = float3.One * cursorScale;
        }
    }

    private void UpdateCursorStyle(bool isVr)
    {
        if (_cursorRenderer == null || _desktopCursorMesh == null)
            return;
        if (_desktopCursorMesh.Shape.Value != EngineSettings.ReticleStyle)
            _desktopCursorMesh.Shape.Value = EngineSettings.ReticleStyle;
        SetIfChanged(_desktopCursorMesh.Radius, EngineSettings.ReticleSize);
        float thickness = EngineSettings.ReticleThickness
            * (EngineSettings.ReticleStyle == EngineSettings.ReticleShape.Ring ? 1.25f : 1f);
        SetIfChanged(_desktopCursorMesh.Thickness, thickness);
        ProceduralMesh? mesh = isVr ? _vrCursorMesh : _desktopCursorMesh;
        if (mesh != null && !ReferenceEquals(_cursorRenderer.Mesh.Target, mesh))
            _cursorRenderer.Mesh.Target = mesh;
        if (_cursorMaterial != null)
        {
            var blend = isVr ? BlendMode.Additive : BlendMode.Alpha;
            if (_cursorMaterial.BlendMode.Value != blend)
                _cursorMaterial.BlendMode.Value = blend;
            _cursorMaterial.Culling.Value = Culling.None;
        }
    }

    private static floatQ SafeLookRotation(float3 forward, float3 up)
    {
        if (forward.Length <= 0.0001f)
        {
            return floatQ.Identity;
        }

        forward = forward.Normalized;
        if (up.Length <= 0.0001f)
        {
            up = float3.Up;
        }

        up = up - forward * float3.Dot(up, forward);
        if (up.Length <= 0.0001f)
        {
            up = MathF.Abs(float3.Dot(forward, float3.Up)) > 0.95f ? float3.Right : float3.Up;
            up = up - forward * float3.Dot(up, forward);
        }

        return floatQ.LookRotation(forward, up.Normalized);
    }

    private void ClearCurrentTarget()
    {
        if (_currentRayTarget != null)
        {
            _currentRayTarget.NotifyHoverExited();
            _currentRayTarget = null;
        }
        _currentTarget = null;
        _currentHitSlot = null;
        _currentHitPreferred = false;
        _hasAnchor = false;
        _anchorSlot = null;
        ClearPointerTarget();
        _hasSmoothedHitPoint = false;
    }

    private void UpdatePointerTarget(ILaserPointerTarget? pointerTarget, float3 origin, float3 direction, bool isPressed)
    {
        int pointerId = GetPointerId();
        if (!ReferenceEquals(pointerTarget, _currentPointerTarget))
        {
            _touchpadScroll.Reset();
            _currentPointerTarget?.ClearLaserPointer(this, pointerId);
            _currentPointerTarget = pointerTarget;
        }

        _currentPointerTarget?.UpdateLaserPointer(this, pointerId, origin, direction, isPressed);
    }

    private const float StickNotchesPerSecond = 20f;
    private const float StickDeadzone = 0.2f;

    private void ProcessPointerActions(float delta)
    {
        int pointerId = GetPointerId();
        // keep scrolling priority at the edge or the stick starts moving the held card - xlinka
        HeldCardScrollActive = _toolBlocksPointerActions && _allowHeldCardScroll
            && _currentPointerTarget is ILaserAxisTarget scrollTarget
            && scrollTarget.ScrollUnderLaser(this, pointerId) is { CanInteract: true };

        // desktop pointer is the right hand, world and dash
        var desktop = Engine.Current?.InputInterface;
        if (desktop != null && !desktop.IsVRActive && ControllerSide.Value == Chirality.Right)
        {
            if (DesktopAutoscroll.IsDrivenBy(this))
                DesktopAutoscroll.Drive(this, delta, _rayOrigin, _rayDirection);
            else if (!_toolBlocksPointerActions && _currentPointerTarget != null)
                DesktopAutoscroll.Offer(this, _role == Role.Userspace, _currentPointerTarget, pointerId, _currentHitPoint);
            else if (!_toolBlocksPointerActions && _restingCanvas is { IsDestroyed: false } resting)
                DesktopAutoscroll.OfferResting(this, resting, _rayOrigin, _rayDirection, _restingPoint);
        }

        if ((!_toolBlocksPointerActions || HeldCardScrollActive) && _currentPointerTarget is ILaserAxisTarget axisTarget)
        {
            float2 axis = ReadPointerAxis();
            var input = Engine.Current?.InputInterface;
            // the stick scrolls whatever is under the beam and still walks and turns, a panel never takes it or
            // pointing at a list stops you dead -xlinka
            if (input?.IsVRActive == true)
            {
                axis = new float2(StickNotches(axis.x, delta), StickNotches(axis.y, delta));
                axis += ReadTouchpadAxis(input, axisTarget, pointerId, delta);
            }
            else
                _touchpadScroll.Reset();
            if (axis != float2.Zero)
            {
                axisTarget.ProcessLaserAxis(this, pointerId, in axis);
            }
        }
        else
            _touchpadScroll.Reset();

        bool secondaryNow = ReadSecondaryPressed();
        if (!_toolBlocksPointerActions && secondaryNow && !_prevSecondaryState &&
            _currentPointerTarget is ILaserSecondaryTarget secondaryTarget)
        {
            secondaryTarget.TriggerLaserSecondary(this, pointerId);
        }
        _prevSecondaryState = secondaryNow;
    }

    private void ClearPointerTarget()
    {
        _touchpadScroll.Reset();
        HeldCardScrollActive = false;
        if (_currentPointerTarget == null) return;

        _currentPointerTarget.ClearLaserPointer(this, GetPointerId());
        _currentPointerTarget = null;
    }

    private int GetPointerId()
    {
        return ControllerSide.Value == Chirality.Left ? 1 : 2;
    }

    // canvas hover pointer id, so a grab or drop can address the same pointer state
    public int PointerId => GetPointerId();

    internal void NotifyActivatedByTool(IInteractionTarget target, float3 point)
    {
        Activated?.Invoke(target, point);
    }

    // stops at a SearchStop on any ancestor past the hit slot -xlinka
    private static IInteractionTarget PromoteToHighestPriority(IInteractionTarget seed, Slot hitSlot)
    {
        // a heard slot keeps its own click, a canvas or grabbable over it would take it and the graph never hears it
        if (seed is BeamListener)
            return seed;
        IInteractionTarget best = seed;
        int bestPriority = seed.InteractionTargetPriority;
        var current = hitSlot;
        while (current != null)
        {
            if (!ReferenceEquals(current, hitSlot) && current.GetComponent<SearchStop>() != null)
            {
                break;
            }
            foreach (var t in current.GetComponentsImplementing<IInteractionTarget>())
            {
                if (IsSwitchedOff(t))
                    continue;
                if (t.InteractionTargetPriority > bestPriority)
                {
                    best = t;
                    bestPriority = t.InteractionTargetPriority;
                }
            }
            current = current.Parent;
        }
        return best;
    }

    private float DepthHoldTolerance(float distance)
        => MathF.Max(MathF.Max(DepthHoldRatio.Value, 0f) * distance, 0.001f);

    private int IndexOfCurrentTarget()
    {
        if (_currentTarget == null)
            return -1;
        for (int i = 0; i < _hitBuffer.Count; i++)
        {
            var hit = _hitBuffer[i];
            if (ReferenceEquals(hit.Target, _currentTarget) || ReferenceEquals(hit.Slot, _currentHitSlot))
                return i;
        }
        return -1;
    }

    private bool CanHoldCurrent(bool exclusive, bool pointerTargetsOnly)
    {
        var slot = _currentHitSlot;
        if (_currentTarget == null || slot == null || slot.IsDestroyed || !slot.IsActive) return false;
        if (_currentTarget is Component comp && (!comp.Enabled.Value || comp.IsDestroyed)) return false;
        if (IsSlotOnThisHierarchy(slot) || IsCarriedCard(slot)) return false;
        if (pointerTargetsOnly && _currentTarget is not ILaserPointerTarget) return false;
        if (exclusive && slot != _exclusiveRoot && !slot.IsDescendantOf(_exclusiveRoot!)) return false;
        return true;
    }

    private bool PressHoldsTarget(bool exclusive, bool pointerTargetsOnly)
        => _toolPrimaryPressed && _pressWasDown && _pressTarget != null
            && ReferenceEquals(_pressTarget, _currentTarget) && CanHoldCurrent(exclusive, pointerTargetsOnly);

    // press target = pointer target under the beam on the press down frame, lasts till release or till the target is
    // lost when the dash takes the hand or the beam goes dark
    // never re-picked mid press except by a deep pull which counts as its own press
    private void TrackPressTarget(IInteractionTarget? hovered, bool deepPressed, float3 direction)
    {
        if (_toolPrimaryPressed && !_pressWasDown)
            NotePressLanded(hovered);
        if (!_toolPrimaryPressed)
            _pressTarget = null;
        else if (!_pressWasDown || (deepPressed && _pressTarget == null))
            BeginPressHold(hovered as ILaserPointerTarget, direction);
        else if (!ReferenceEquals(hovered, _pressTarget))
            _pressTarget = null;
        else if (deepPressed)
            BeginPressHold(_pressTarget, direction);
        _pressWasDown = _toolPrimaryPressed;
    }

    // a press on anything but a canvas counts as a click away from a focused text field, a canvas handles that from
    // the element it lands on
    // a world beam yielded to the dash pressed nothing, the dash pointer pressing empty space is reported by the
    // world beam -xlinka
    private void NotePressLanded(IInteractionTarget? hovered)
    {
        if (_yielded || hovered is Helio.UI.Canvas or DashSurfacePortal or PanelSurfacePortal)
            return;
        if (hovered == null && _role == Role.Userspace)
            return;
        Helio.UI.TextInput.PressedAt((hovered as Component)?.Slot, null);
        Helio.UI.Dropdown.PressedAt((hovered as Component)?.Slot, null);
    }

    private void BeginPressHold(ILaserPointerTarget? target, float3 direction)
    {
        _pressTarget = target;
        var space = Slot?.ActiveUserRoot?.Slot;
        float3 local = space != null ? space.GlobalDirectionToLocal(direction) : direction;
        _pressDirectionLocal = local.Length > 0.0001f ? local.Normalized : float3.Backward;
    }

    // degrees the aim can wander under a press before it's a drag. a bit over the canvas drag slop on the dash so a
    // slightly slid click is still a click
    private const float PressDragAngle = 1.5f;

    private bool PressHasTravelled(float3 direction)
    {
        var space = Slot?.ActiveUserRoot?.Slot;
        float3 now = space != null ? space.GlobalDirectionToLocal(direction) : direction;
        if (now.Length <= 0.0001f)
            return true;
        return float3.Angle(_pressDirectionLocal, now.Normalized) * (180f / MathF.PI) > PressDragAngle;
    }

    private bool CurrentIsNearest(float nearestDistance)
    {
        int current = IndexOfCurrentTarget();
        return current >= 0 && _hitBuffer[current].Distance <= nearestDistance + DepthHoldTolerance(nearestDistance);
    }

    // VR only, and only while primary is the trigger
    private void ReadDeepEdges(out bool pressed, out bool released)
    {
        pressed = false;
        released = false;
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive)
            return;
        var primary = input.Actions?.Interaction(ControllerSide.Value).Primary;
        if (primary == null)
            return;
        pressed = primary.DeepPressed;
        released = primary.DeepReleased;
    }

    // BARE POINTER STEADYING, VR
    // EngineSettings.LaserSmoothing is this viewers taste, read at cast time, written nowhere, log scale
    // direction only in user root space so turning and walking arent aim - xlinka
    private const float PointerSmoothFastRate = 40f;
    private const float PointerSmoothSlowRate = 4f;
    private const float PointerSmoothStartAngle = 0.5f;
    private const float PointerSmoothEndAngle = 6f;
    private const float PointerSmoothMultiplier = 10f;

    private void StepPointerSmoothing(float3 origin, float3 direction, float delta, bool damp, bool follow)
    {
        _smoothedRayOrigin = origin;
        _smoothedRayDirection = direction;
        _pointerSmoothed = false;
        float amount = EngineSettings.LaserSmoothing;
        if (!(damp || follow) || !(amount > 0f))
        {
            _hasPointerSmoothing = false;
            return;
        }

        var space = Slot?.ActiveUserRoot?.Slot;
        float3 raw = space != null ? space.GlobalDirectionToLocal(direction) : direction;
        float rawLength = raw.Length;
        if (rawLength <= 0.0001f)
        {
            _hasPointerSmoothing = false;
            return;
        }
        raw /= rawLength;

        if (!_hasPointerSmoothing || follow)
        {
            _pointerDirectionLocal = raw;
            _hasPointerSmoothing = true;
            return;
        }

        float angle = float3.Angle(_pointerDirectionLocal, raw) * (180f / MathF.PI);
        float x = System.Math.Clamp((angle - PointerSmoothStartAngle) / (PointerSmoothEndAngle - PointerSmoothStartAngle), 0f, 1f);
        x = MathF.Pow(x, 0.75f);
        if (float.IsNaN(x))
            x = 1f;
        float baseRate = PointerSmoothFastRate * MathF.Pow(PointerSmoothSlowRate / PointerSmoothFastRate, MathF.Min(amount, 1f));
        float rate = baseRate * (1f + (PointerSmoothMultiplier - 1f) * x);
        float t = System.Math.Clamp(1f - MathF.Exp(-rate * MathF.Max(delta, 0f)), 0f, 1f);
        float3 blended = float3.Lerp(_pointerDirectionLocal, raw, t);
        _pointerDirectionLocal = blended.Length > 0.0001f ? blended.Normalized : raw;

        float3 steadied = space != null ? space.LocalDirectionToGlobal(_pointerDirectionLocal) : _pointerDirectionLocal;
        if (steadied.Length <= 0.0001f)
            return;
        _smoothedRayDirection = steadied.Normalized;
        _pointerSmoothed = true;
    }

    private bool TryHoldAtEdge(float3 origin, float3 direction, float occluderDistance, bool exclusive, bool pointerTargetsOnly,
        out float3 point, out float distance)
    {
        point = float3.Zero;
        distance = 0f;
        if (!_hasAnchor || _anchorSlot == null || _anchorSlot.IsDestroyed) return false;
        if (!CanHoldCurrent(exclusive, pointerTargetsOnly)) return false;
        var input = Engine.Current?.InputInterface;
        if (input != null && !input.IsVRActive) return false;
        float limit = MathF.Max(EdgeHoldAngle.Value, 0f) * (MathF.PI / 180f);
        if (limit <= 0f) return false;

        float3 anchor = _anchorSlot.LocalPointToGlobal(_anchorLocal);
        float3 toAnchor = anchor - origin;
        float length = toAnchor.Length;
        if (length <= 0.0001f) return false;
        if (float3.Dot(toAnchor, direction) < length * MathF.Cos(limit)) return false;
        if (!_currentHitPreferred && length > occluderDistance + DepthHoldTolerance(occluderDistance)) return false;

        point = anchor;
        distance = length;
        return true;
    }

    private bool TryApplyLaserModifiers(Slot hitSlot, float3 direction, float3 point, out float3 filteredPoint)
    {
        filteredPoint = point;

        var current = hitSlot;
        while (current != null)
        {
            if (!ReferenceEquals(current, hitSlot) && current.GetComponent<SearchStop>() != null)
            {
                break;
            }

            foreach (var modifier in current.GetComponentsImplementing<IBeamModifier>())
            {
                if (modifier is Component comp && (!comp.Enabled.Value || comp.IsDestroyed)) continue;
                if (!modifier.IsInteractionHit(filteredPoint, direction)) return false;
                filteredPoint = modifier.FilterPoint(this, filteredPoint);
            }

            current = current.Parent;
        }

        return true;
    }

    private float3 ApplyHitPointSmoothing(Slot? hitSlot, float3 newPoint, float delta)
    {
        if (hitSlot == null)
        {
            _smoothedHitPoint = newPoint;
            _hasSmoothedHitPoint = true;
            return newPoint;
        }

        if (!_hasSmoothedHitPoint)
        {
            _smoothedHitPoint = newPoint;
            _hasSmoothedHitPoint = true;
            return newPoint;
        }

        float? smoothSpeed = null;
        var current = hitSlot;
        while (current != null)
        {
            if (!ReferenceEquals(current, hitSlot) && current.GetComponent<SearchStop>() != null)
            {
                break;
            }

            foreach (var modifier in current.GetComponentsImplementing<IBeamModifier>())
            {
                if (modifier is Component comp && (!comp.Enabled.Value || comp.IsDestroyed)) continue;
                float? speed = modifier.GetSmoothSpeed(this, newPoint, _smoothedHitPoint);
                if (!speed.HasValue) continue;
                smoothSpeed = smoothSpeed.HasValue
                    ? MathF.Min(smoothSpeed.Value, speed.Value)
                    : speed.Value;
            }

            current = current.Parent;
        }

        if (!smoothSpeed.HasValue || smoothSpeed.Value <= 0f)
        {
            _smoothedHitPoint = newPoint;
            return newPoint;
        }

        float t = 1f - MathF.Exp(-smoothSpeed.Value * MathF.Max(delta, 0f));
        _smoothedHitPoint = float3.Lerp(_smoothedHitPoint, newPoint, System.Math.Clamp(t, 0f, 1f));
        return _smoothedHitPoint;
    }

    private void CollectInteractionHits(World? world, float3 origin, float3 direction, float maxDist, float blockingDistance, bool pointerTargetsOnly = false)
    {
        if (world == null) return;

        float defaultRadius = MathF.Max(DefaultHoverRadius.Value, 0.001f);
        // a graph's cards come from its view, only the ones near the ray, the rest from the world's list. each takes the
        // same tests -xlinka
        _scanBuffer.Clear();
        _scanBuffer.AddRange(world.LiveLooseInteractionTargets());
        Scripting.ScriptGraphView.GatherBeam(world, origin, direction, maxDist, defaultRadius, _scanBuffer);
        var targets = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_scanBuffer);
        for (int ti = 0; ti < targets.Length; ti++)
        {
            var target = targets[ti];

            // registry only holds Components (registered in ComponentBase), so the slot is the component's own
            if (target is not Component comp) continue;
            if (!comp.Enabled.Value || comp.IsDestroyed) continue;
            var slot = comp.Slot;
            if (slot == null || !slot.IsActive) continue;

            if (target is ILaserPointerTarget pointerTarget)
            {
                if (!pointerTarget.TryGetLaserPointerHit(this, origin, direction, maxDist, out var pointerHit)) continue;
                if (IsSlotOnThisHierarchy(slot) || IsCarriedCard(slot)) continue;
                var pointerClass = ClassifyHit(target, slot);
                if (pointerClass == BeamHitKind.Ignore) continue;
                bool pointerPreferred = pointerClass == BeamHitKind.Prefer;
                if (!pointerPreferred && pointerHit.Distance > blockingDistance) continue;

                _hitBuffer.Add(new TargetHit(target, slot, pointerHit.Distance, pointerHit.Point, pointerPreferred));
                continue;
            }

            // load on the beam, only panels in front of it count (card on a field) and everything else is skipped
            if (pointerTargetsOnly) continue;

            float radius = target is RayTarget rayTarget ? MathF.Max(rayTarget.HoverRadius.Value, 0f) : defaultRadius;
            if (radius <= 0f) continue;
            // skip targets that can never take a hover sphere before reading position, a crowd brings hundreds of fucking
            // spring chains, all hand only grabs on bones moving every frame - xlinka
            if (target is IGrabbable { HandGrabOnly: true } || target is Grabbable { AllowGrab.Value: false }) continue;

            float3 center = slot.GlobalPosition;
            if (!RaySphereIntersect(origin, direction, center, radius, out float distance)) continue;
            if (distance > maxDist) continue;
            if (IsSlotOnThisHierarchy(slot) || IsCarriedCard(slot)) continue;
            if (!HoverSphereApplies(target, slot, origin, center, radius)) continue;
            var sphereClass = ClassifyHit(target, slot);
            if (sphereClass == BeamHitKind.Ignore) continue;
            bool spherePreferred = sphereClass == BeamHitKind.Prefer;
            if (!spherePreferred && distance > blockingDistance) continue;

            var hitPoint = new float3(
                origin.x + direction.x * distance,
                origin.y + direction.y * distance,
                origin.z + direction.z * distance);
            if (!TryApplyLaserModifiers(slot, direction, hitPoint, out hitPoint)) continue;

            float3 toCentre = center - origin;
            float centreDepth = float3.Dot(toCentre, direction);
            float centreMiss = (toCentre - direction * centreDepth).Length;
            _hitBuffer.Add(new TargetHit(target, slot, distance, hitPoint, spherePreferred, sphere: true,
                centreDepth: centreDepth, centreMiss: centreMiss));
        }

        if (!pointerTargetsOnly && CastRayCached(origin, direction, maxDist, out var shapeHit) &&
            shapeHit.Distance <= blockingDistance && shapeHit.Slot != null)
        {
            var ctarget = FindBeamTarget(shapeHit.Slot);
            if (ctarget != null)
            {
                // first solid thing on the ray, Prefer can outrank nearer sphere and pointer hits but cant reach
                // behind a wall
                // to hit through a wall hit-test the beam directly like the gizmo handles do -xlinka
                var shapeClass = ClassifyHit(ctarget, shapeHit.Slot);
                if (shapeClass != BeamHitKind.Ignore)
                {
                    _hitBuffer.Add(new TargetHit(ctarget, shapeHit.Slot, shapeHit.Distance, shapeHit.Point,
                        shapeClass == BeamHitKind.Prefer));
                }
            }
        }
    }

    // the dash and userspace panels skip the depth test so the draw order says whats on top, not the distance
    // the dash drawn flat over the window covers every panel, otherwise a camera panel nearer than its pointer plane
    // takes the clicks through it
    // drawn in the view the dash sorts under the panels, so a panel there takes the beam even from behind it - xlinka
    // the desktop notices draw over even the flat dash, so a notice keeps its hit
    private void KeepDrawnOnTop()
    {
        int dash = -1;
        bool panel = false;
        for (int i = 0; i < _hitBuffer.Count; i++)
        {
            var target = _hitBuffer[i].Target;
            if (target is DashSurfacePortal)
                dash = i;
            else if (target is PanelSurfacePortal)
                panel = true;
        }
        if (dash < 0)
            return;
        var top = _hitBuffer[dash];
        if (top.Target is DashSurfacePortal { DrawnOverView: true })
        {
            for (int i = _hitBuffer.Count - 1; i >= 0; i--)
            {
                if (i != dash && _hitBuffer[i].Target is not DesktopNoticePortal)
                    _hitBuffer.RemoveAt(i);
            }
        }
        else if (panel)
        {
            _hitBuffer.RemoveAt(dash);
        }
    }

    private BeamHitKind ClassifyHit(IInteractionTarget target, Slot slot)
    {
        var result = target is ILaserPreferredTarget preferred && preferred.PreferLaserHit(this)
            ? BeamHitKind.Prefer
            : BeamHitKind.Allow;

        var classifier = _hitClassifier;
        if (classifier == null)
            return result;
        if (classifier is Component component && (component.IsDestroyed || !component.Enabled.Value))
            return result;

        var toolClass = classifier.ClassifyLaserHit(this, slot, target);
        if (toolClass == BeamHitKind.Ignore)
            return BeamHitKind.Ignore;
        return toolClass == BeamHitKind.Prefer ? BeamHitKind.Prefer : result;
    }

    // stops at a SearchStop so a contained sub-object doesn't resolve past its boundary -xlinka
    private static IInteractionTarget? FindInteractionTargetInParents(Slot? slot)
    {
        var current = slot;
        while (current != null)
        {
            // indexed loop, LINQ would make an iterator per slot per hit per frame
            var components = current.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is IInteractionTarget t && !IsSwitchedOff(t))
                    return t;
            }
            if (current.GetComponent<SearchStop>() != null)
                break;
            current = current.Parent;
        }
        return null;
    }

    // a switched off grabbable, canvas or control is no target, the walk carries on up past it. imported walls each
    // carry an off grabbable, taken as targets the beam ticked the hand on every wall it crossed -xlinka
    private static bool IsSwitchedOff(IInteractionTarget target)
        => target is Component { IsDestroyed: true } or Component { Enabled.Value: false };

    // same walk, a slot a graph hears beam clicks or hovers on counts as a target too (BeamListener). the nearer one
    // wins, so a heard part under a grabbable takes its own click and the grab still walks up from the hit
    private static IInteractionTarget? FindBeamTarget(Slot slot)
    {
        if (BeamListener.In(slot.World) is not { } heard)
            return FindInteractionTargetInParents(slot);
        var current = slot;
        while (current != null)
        {
            var components = current.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is not IInteractionTarget t || IsSwitchedOff(t))
                    continue;
                // a fingertip-only touch control is nothing to the beam, the graph hearing the same slot is
                if (t is Touch.TouchControl { AcceptsRemote: false } && heard.TryGetValue(current, out var over))
                    return over;
                return t;
            }
            if (heard.TryGetValue(current, out var listener))
                return listener;
            if (current.GetComponent<SearchStop>() != null)
                break;
            current = current.Parent;
        }
        return null;
    }

    private float GetHoverRadius(IInteractionTarget target)
    {
        // 0 = no hover sphere, target only reachable through its colliders (avatar equip target)
        if (target is RayTarget rt) return MathF.Max(rt.HoverRadius.Value, 0f);
        return MathF.Max(DefaultHoverRadius.Value, 0.001f);
    }

    private bool HoverSphereApplies(IInteractionTarget target, Slot slot, float3 origin, float3 center, float radius)
    {
        if (float3.DistanceSquared(origin, center) <= radius * radius)
            return false;
        if (target is IGrabbable { HandGrabOnly: true })
            return false;
        // ungrabbable targets don't block
        if (target is Grabbable { AllowGrab.Value: false })
            return false;
        if (target is not RayTarget && HasRaySurface(slot))
            return false;
        // panels (dash, keyboard, inspector, widget carried off the dash) are hit through their surface, grab walks
        // up from there
        // a hover sphere at the middle sticks out a hands width and eats every bloody click at the centre -xlinka
        if (target is IGrabbable && HasPanelUnder(slot, 3))
            return false;
        return !IsOwnBody(slot);
    }

    private static bool HasPanelUnder(Slot slot, int depth)
    {
        foreach (var component in slot.Components)
        {
            if (component is ILaserPointerTarget)
                return true;
        }
        if (depth == 0)
            return false;
        foreach (var child in slot.Children)
        {
            if (child.IsActive && HasPanelUnder(child, depth - 1))
                return true;
        }
        // a face built per machine (a stream panel, a carried file) is a local slot, not a child -xlinka
        foreach (var child in slot.LocalChildren)
        {
            if (child.IsActive && HasPanelUnder(child, depth - 1))
                return true;
        }
        return false;
    }

    private static bool HasRaySurface(Slot slot)
    {
        if (slot.GetComponent<Collider>() == null)
            return false;
        foreach (var collider in slot.GetComponents<Collider>())
        {
            if (!collider.Enabled.Value)
                continue;
            if (collider.SkipRaycasts.Value
                || collider.Type.Value != ColliderType.CharacterOnly)
                return true;
        }
        return false;
    }

    // clearance past the body when the cast starts beyond the avatar, and the minimum skip so a camera parked away
    // from the body still ignores its own rig
    private const float ExternalAimSkipMargin = 0.35f;
    private const float ExternalAimMinSkip = 0.20f;

    private static bool UseExternalCameraAim(InputInterface? input)
    {
        return input != null && input.DesktopExternalCameraAim && !input.IsDashboardOpen;
    }

    // skip = hand depth projected on the camera ray so an off-axis body clears, behind the camera the minimum
    // modal target exempt, the radial menu opens between camera and body, skipping would start past it -xlinka
    private float ResolveExternalAimSkip(float3 cameraOrigin, float3 cameraDirection)
    {
        if (_exclusiveRoot != null && !_exclusiveRoot.IsDestroyed)
            return 0f;

        // free cam, skipping to hand depth would step over the panel it flew up to and the own-user exclusion already
        // keeps the body out of the cast
        if (UserInputState.FocusedFreeCamActive)
            return ExternalAimMinSkip;

        float3 hand = Slot?.GlobalPosition ?? cameraOrigin;
        float depth = float3.Dot(hand - cameraOrigin, cameraDirection);
        return MathF.Max(depth + ExternalAimSkipMargin, ExternalAimMinSkip);
    }

    private bool _heldNear;
    private bool _heldSideKnown;

    private float AlongRayAtHandReach(float3 origin, float3 direction, float hold)
    {
        float reach = hold + MathF.Max(BeamStartOffset.Value, 0f);
        float3 toHand = (Slot?.GlobalPosition ?? origin) - origin;
        float along = float3.Dot(toHand, direction);
        float under = reach * reach - (toHand.LengthSquared - along * along);
        float step = under > 0f ? MathF.Sqrt(under) : 0f;
        return MathF.Max(_heldNear ? along - step : along + step, 0f);
    }

    private void AnchorRayAtHand(float3 targetPoint, float delta, bool advance)
    {
        if (Slot == null)
            return;

        float3 handPosition = Slot.GlobalPosition;
        float3 toTarget = targetPoint - handPosition;
        float length = toTarget.Length;
        float3 handDirection = length > 0.0001f ? toTarget / length : _rayDirection;
        float3 handOrigin = handPosition + handDirection * MathF.Max(BeamStartOffset.Value, 0f);

        // free cursor keeps the grip point under the arrow while the hand catches up -xlinka
        if (HoldSpace == HoldReference.Hand)
            ApplyRaySmoothing(ref handOrigin, ref handDirection, delta, advance);
        _rayOrigin = handOrigin;
        _rayDirection = handDirection;
    }

    private void ResolveRayPose(out float3 origin, out float3 direction)
    {
        float startOffset = MathF.Max(BeamStartOffset.Value, 0f);
        var input = Engine.Current?.InputInterface;

        // desktop aims from the head/camera so the ray passes through the reticle -xlinka
        if (input != null && !input.IsVRActive)
        {
            if ((input.IsDashboardOpen || input.CursorFree) && input.DesktopCursorRayValid)
            {
                direction = input.DesktopCursorRayDirection;
                float cursorLen = direction.Length;
                direction = cursorLen > 0.0001f ? direction / cursorLen : float3.Backward;
                float3 cursorOrigin = input.DesktopCursorRayOrigin;
                CursorRayOntoHead(input, ref cursorOrigin, ref direction);
                float cursorSkip = !input.IsDashboardOpen && _role != Role.Userspace && UseExternalCameraAim(input)
                    ? ResolveExternalAimSkip(cursorOrigin, direction)
                    : 0f;
                origin = cursorOrigin + direction * (cursorSkip + startOffset);
                return;
            }

            // third person or free cam, head forward isnt the view, aim through screen centre and start the cast past the body
            // the userspace rigs head only tracks the HMD with no desktop mouse look, so detached panels use the actual view
            if ((_role == Role.Userspace || UseExternalCameraAim(input)) &&
                input.TryGetDesktopViewRay(float2.Zero, out float3 viewOrigin, out float3 viewDirection))
            {
                if (_desktopAimOffset != float2.Zero)
                {
                    floatQ aimRotation = input.DesktopCameraRotation
                        * floatQ.AxisAngle(float3.Up, _desktopAimOffset.x)
                        * floatQ.AxisAngle(new float3(1f, 0f, 0f), _desktopAimOffset.y);
                    float3 deflected = aimRotation * float3.Backward;
                    if (deflected.Length > 0.0001f)
                    {
                        viewDirection = deflected.Normalized;
                    }
                }

                direction = viewDirection;
                float skip = _role == Role.Userspace ? 0f : ResolveExternalAimSkip(viewOrigin, direction);
                origin = viewOrigin + direction * (skip + startOffset);
                return;
            }

            var headSlot = FindHeadSlot();
            floatQ headRot = headSlot != null ? headSlot.GlobalRotation : floatQ.Identity;
            float3 headPos = headSlot != null ? headSlot.GlobalPosition : Slot.GlobalPosition;

            // mouse deflection while the camera is frozen (context menu open)
            if (_desktopAimOffset != float2.Zero)
            {
                headRot = headRot
                    * floatQ.AxisAngle(float3.Up, _desktopAimOffset.x)
                    * floatQ.AxisAngle(new float3(1f, 0f, 0f), _desktopAimOffset.y);
            }

            direction = headRot * new float3(0f, 0f, -1f);
            float dLen = direction.Length;
            if (dLen > 0.0001f) direction /= dLen;
            else direction = float3.Backward;

            origin = new float3(
                headPos.x + direction.x * startOffset,
                headPos.y + direction.y * startOffset,
                headPos.z + direction.z * startOffset);
            return;
        }

        direction = -Slot.Forward;
        float dirLen = direction.Length;
        if (dirLen < 0.0001f) direction = float3.Backward;
        else direction /= dirLen;
        origin = Slot.GlobalPosition;
    }

    // rebase head-camera cursor rays onto the current head pose because projection uses the last rendered frame - xlinka
    private void CursorRayOntoHead(InputInterface input, ref float3 origin, ref float3 direction)
    {
        if (_role != Role.World || !input.DesktopCameraPoseValid || input.DesktopExternalCameraAim
            || UserInputState.FocusedFreeCamActive || !IsInFocusedWorld())
            return;
        var head = FindHeadSlot();
        if (head == null || head.IsDestroyed)
            return;
        var fromCamera = input.DesktopCameraRotation.Inverse;
        var view = head.GlobalRotation;
        origin = head.GlobalPosition + view * (fromCamera * (origin - input.DesktopCameraPosition));
        var turned = view * (fromCamera * direction);
        float length = turned.Length;
        if (length > 0.0001f)
            direction = turned / length;
    }

    // physics hit slot/point kept past the cast so a sampler can read plain scenery, the interaction hit list only
    // has interaction targets
    // ground plates and bare props are what an eyedropper gets pointed at. the dev tool selects off it too -xlinka
    private Slot? _colliderHitSlot;
    private float3 _colliderHitPoint;
    private float3 _colliderHitNormal;

    public Slot? CurrentColliderHitSlot => _colliderHitSlot;
    public float3 CurrentColliderHitPoint => _colliderHitPoint;
    public float3 CurrentColliderHitNormal => _colliderHitNormal;

    private bool TryFindNearestColliderHitDistance(float3 origin, float3 direction, float maxDistance, out float hitDistance)
    {
        hitDistance = maxDistance;
        if (!CastRayCached(origin, direction, maxDistance, out var hit))
            return false;

        hitDistance = hit.Distance;
        _colliderHitSlot = hit.Slot;
        _colliderHitPoint = hit.Point;
        _colliderHitNormal = hit.Normal;
        return true;
    }

    // per-cast memo for the world ray, reset at the top of CastAndUpdate, both consumers in the frame's cast share it
    // keyed on the ray so different args re-cast -xlinka
    private bool _castHitValid;
    private bool _castHitFound;
    private PhysicsRaycastHit _castHit;
    private float3 _castHitOrigin;
    private float3 _castHitDirection;
    private float _castHitMaxDistance;

    private bool CastRayCached(float3 origin, float3 direction, float maxDistance, out PhysicsRaycastHit hit)
    {
        if (_castHitValid &&
            _castHitOrigin == origin &&
            _castHitDirection == direction &&
            _castHitMaxDistance == maxDistance)
        {
            hit = _castHit;
            return _castHitFound;
        }

        _castHitFound = TryPhysicsRaycast(origin, direction, maxDistance, out _castHit);
        _castHitOrigin = origin;
        _castHitDirection = direction;
        _castHitMaxDistance = maxDistance;
        _castHitValid = true;
        hit = _castHit;
        return _castHitFound;
    }

    // the platform doesnt filter SkipRaycasts or own hierarchy slots ffs
    // nudge past a filtered hit and re-cast, bounded - xlinka
    private const int RaycastSkipLimit = 8;

    private bool TryPhysicsRaycast(float3 origin, float3 direction, float maxDistance, out PhysicsRaycastHit hit)
    {
        hit = default;
        var physics = World?.Physics;
        if (physics == null)
            return false;

        float3 castOrigin = origin;
        float remaining = maxDistance;
        float traveled = 0f;

        for (int skip = 0; skip < RaycastSkipLimit; skip++)
        {
            if (remaining <= 0.0001f)
                return false;
            // hitTriggers MUST be true, avatar body colliders, orbs and grab handles are Trigger colliders the ray
            // has to hit
            // triggers the laser cant act on get skipped below -xlinka
            if (!physics.Raycast(in castOrigin, in direction, remaining, _rayExclude, out var candidate, hitTriggers: true))
                return false;

            float candidateDistance = traveled + candidate.Distance;
            var slot = candidate.Slot;
            if (slot != null && IsPhysicsHitFiltered(slot))
            {
                // step just past this hit and re-cast for the surface behind it -xlinka
                float step = MathF.Max(candidate.Distance, 0f) + 0.001f;
                castOrigin = new float3(
                    castOrigin.x + direction.x * step,
                    castOrigin.y + direction.y * step,
                    castOrigin.z + direction.z * step);
                traveled += step;
                remaining -= step;
                continue;
            }

            hit = candidate;
            hit.Distance = candidateDistance;
            return true;
        }

        return false;
    }

    // stop body exclusion at grabbers and seated user roots so the other hand can still target them
    // cache until hierarchy or component structure changes - xlinka
    private int _excludeStructure = -1;
    private int _excludeHierarchy = -1;
    private Slot? _excludeRig;
    private Slot? _excludeOwnRoot;
    private Role _excludeRole;

    private void BuildRayExclude()
    {
        var rig = _ignoreRoot ?? Slot;
        var ownRoot = _role == Role.World ? Slot?.ActiveUserRoot?.Slot : null;
        int structure = Slot.StructureEpoch;
        int hierarchy = Slot.HierarchyEpoch;
        if (structure == _excludeStructure && hierarchy == _excludeHierarchy && _role == _excludeRole
            && ReferenceEquals(rig, _excludeRig) && ReferenceEquals(ownRoot, _excludeOwnRoot))
            return;
        _excludeStructure = structure;
        _excludeHierarchy = hierarchy;
        _excludeRole = _role;
        _excludeRig = rig;
        _excludeOwnRoot = ownRoot;

        _rayExclude.Clear();
        if (rig != null)
            _rayExclude.Add(rig);
        if (ownRoot != null)
            CollectOwnBodyColliders(ownRoot, rig, _rayExclude);
    }

    // excluding an ancestor hides its whole subtree including the other hands load
    // filter ancestor colliders individually instead - xlinka
    private static bool CollectOwnBodyColliders(Slot slot, Slot? rig, List<Slot> into)
    {
        if (ReferenceEquals(slot, rig) || slot.GetComponent<Grabber>() != null)
            return true;
        bool hands = false;
        foreach (var child in slot.Children)
        {
            if (!OwnParts.IsBody(child) && CollectOwnBodyColliders(child, rig, into))
                hands = true;
        }
        if (!hands && slot.GetComponent<Collider>() != null)
            into.Add(slot);
        return hands;
    }

    // filters the platform raycast doesnt bother with, raycast opt out colliders, this lasers own hierarchy backing
    // up the exclude list, and the users own body
    // Passthrough colliders still count as surfaces to the beam, nothing bumps them but they can be pointed at - xlinka
    private bool IsPhysicsHitFiltered(Slot slot)
    {
        if (IsSlotOnThisHierarchy(slot))
            return true;
        if (IsOwnBody(slot) || IsCarriedCard(slot))
            return true;
        var collider = slot.GetComponent<Collider>();
        if (collider != null && collider.SkipRaycasts.Value)
            return true;
        // old particle recipes carry an invisible grab sphere, its an editing handle not a surface and stopping on it
        // jumps the beam onto the emitter mid-air
        // a solid prop that also emits particles has real geometry and stays hittable
        if (slot.GetComponent<ParticleSystem>() != null
            && slot.GetComponent<MeshRenderer>() == null
            && slot.GetComponent<SkinnedMeshRenderer>() == null)
            return true;
        // beam passes through bare triggers (zones, sensors, the volume the user stands in)
        // unless something the beam can act on owns it, so grabbables, touch controls and avatars built from trigger
        // shapes stay reachable -xlinka
        if (IsBareTrigger(slot))
            return true;
        return false;
    }

    private static bool IsBareTrigger(Slot slot)
    {
        var first = slot.GetComponent<Collider>();
        if (first == null || (first.Enabled.Value && first.Type.Value != ColliderType.Trigger))
            return false;
        bool trigger = false;
        foreach (var collider in slot.GetComponents<Collider>())
        {
            if (!collider.Enabled.Value)
                continue;
            if (collider.Type.Value != ColliderType.Trigger)
                return false;
            trigger = true;
        }
        // fingertip-only touch control (avatar touch zone) isn't the laser's either, its trigger passes like a bare
        // one -xlinka
        if (!trigger || FindInteractionTargetInParents(slot) is not (null or Touch.TouchControl { AcceptsRemote: false }))
            return false;
        // a trigger a graph hears beam clicks or hovers on is the button itself, see BeamListener
        return BeamListener.In(slot.World) is not { } heard || BeamListener.ForTrigger(heard, slot) == null;
    }

    // under this lasers user root and not in that users hands, held objects are cargo the beam can land on - xlinka
    private bool IsOwnBody(Slot slot)
    {
        var ownRoot = Slot?.ActiveUserRoot?.Slot;
        if (ownRoot == null || !ReferenceEquals(slot.ActiveUserRoot?.Slot, ownRoot))
            return false;
        for (var current = slot; current != null && !ReferenceEquals(current, ownRoot); current = current.Parent)
        {
            if (current.GetComponent<Grabber>() != null)
                return false;
        }
        return true;
    }

    // beam end smoothing ramp, degrees the aim leads the drawn end. below start (tremor) gets VisualSmoothing, past
    // end gets VisualSmoothMultiplier times it
    private const float VisualSmoothStartAngle = 0.3f;
    private const float VisualSmoothEndAngle = 2f;
    private const float VisualSmoothMultiplier = 10f;

    private void PositionBeam(float3 origin, float3 direction, float length, float3 endPoint, float delta, bool endSteadied = false)
    {
        if (_beamSlot == null || _beamMesh == null) return;

        // beam frame turns with the user root so the end smoothing is body-relative
        // a snap or smooth turn carries the drawn end along, not read as aim it has to catch up with -xlinka
        _beamSlot.GlobalPosition = origin;
        _beamSlot.GlobalRotation = Slot?.ActiveUserRoot?.Slot?.GlobalRotation ?? floatQ.Identity;
        _beamSlot.GlobalScale = float3.One;

        float3 localDirect = _beamSlot.GlobalDirectionToLocal(direction);
        if (localDirect.Length > 0.0001f)
        {
            localDirect = localDirect.Normalized * length;
        }
        else
        {
            localDirect = float3.Backward * length;
        }

        float3 localActual = _beamSlot.GlobalPointToLocal(endPoint);
        float actualLength = localActual.Length;
        // smooth the direction to the end never the point, a smoothed point leaves the surface and trails across
        // edges
        // no second smoothing under a load or beam and load part. desktop mouse skips it -xlinka
        var rayInput = Engine.Current?.InputInterface;
        bool isDesktopPointer = rayInput != null && !rayInput.IsVRActive;
        float baseRate = MathF.Max(VisualSmoothing.Value, 0f);
        if (!_hasVisualDirection || isDesktopPointer || _holdDistance.HasValue || endSteadied || _laserVisibleLerp <= 0f
            || baseRate <= 0f || actualLength <= 0.0001f)
        {
            _hasVisualDirection = actualLength > 0.0001f;
            if (_hasVisualDirection)
                _visualDirection = localActual / actualLength;
            _visualActualPoint = localActual;
        }
        else
        {
            float3 wanted = localActual / actualLength;
            float angle = float3.Angle(_visualDirection, wanted) * (180f / MathF.PI);
            float x = System.Math.Clamp((angle - VisualSmoothStartAngle) / (VisualSmoothEndAngle - VisualSmoothStartAngle), 0f, 1f);
            x = MathF.Pow(x, 0.75f);
            if (float.IsNaN(x))
                x = 1f;
            float rate = baseRate * (1f + (VisualSmoothMultiplier - 1f) * x);
            float t = System.Math.Clamp(1f - MathF.Exp(-rate * MathF.Max(delta, 0f)), 0f, 1f);
            float3 blended = float3.Lerp(_visualDirection, wanted, t);
            _visualDirection = blended.Length > 0.0001f ? blended.Normalized : wanted;
            _visualActualPoint = _visualDirection * actualLength;
        }

        _lastDirectHitDistance = length;
        SetIfChanged(_beamMesh.StartPoint, float3.Zero);
        SetIfChanged(_beamMesh.AimPoint, localDirect);
        SetIfChanged(_beamMesh.EndPoint, _visualActualPoint);

        if (_pointSlot != null)
        {
            SetIfChanged(_pointSlot.LocalPosition, _visualActualPoint);
        }

        if (_directCursorSlot != null)
        {
            SetIfChanged(_directCursorSlot.LocalPosition, localDirect);
        }

        if (_directLineMesh != null)
        {
            SetIfChanged(_directLineMesh.Radius, BeamRadius.Value * 0.75f * VisualScale());
            SetIfChanged(_directLineMesh.From, localDirect);
            SetIfChanged(_directLineMesh.To, _visualActualPoint);
        }
    }

    internal Slot? FindHeadSlot()
    {
        if (_role == Role.Userspace)
        {
            var focusedHead = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root?.HeadSlot;
            if (focusedHead != null) return focusedHead;
        }

        // parent's ActiveUserRoot directly, skips the per-ancestor GetComponent scan -xlinka
        var headSlot = Slot?.Parent?.ActiveUserRoot?.HeadSlot;
        if (headSlot != null) return headSlot;

        // fallback ancestor walk for nested cases without a registered UserRoot
        var current = Slot?.Parent;
        while (current != null)
        {
            var userRoot = current.GetComponent<UserRoot>();
            if (userRoot != null)
            {
                var hs = userRoot.HeadSlot;
                if (hs != null) return hs;
                break;
            }
            current = current.Parent;
        }

        current = Slot!.Parent;
        while (current != null)
        {
            if (current.Name.Value == "Tracking Space")
            {
                foreach (var child in current.Children)
                {
                    if (child.Name.Value == "Head") return child;
                }
            }
            current = current.Parent;
        }
        return null;
    }

    // the action has its own per-axis deadzone. desktop only has the wheel bound on the right hand, one mouse
    private float2 ReadPointerAxis()
    {
        return Engine.Current?.InputInterface?.Actions?.Interaction(ControllerSide.Value).Pointer.Value
            ?? float2.Zero;
    }

    private float2 ReadTouchpadAxis(InputInterface input, ILaserAxisTarget target, int pointerId, float delta)
    {
        var side = ControllerSide.Value;
        var hand = input.Actions?.Interaction(side);
        var controller = side == Chirality.Left ? input.LeftController : input.RightController;
        if (hand?.TouchScroll.Held != true || controller is not { IsDeviceActive: true, IsTracked: true })
        {
            _touchpadScroll.Reset();
            return float2.Zero;
        }

        // an explicit pad axis binding already scrolls by position, dont also apply its movement - xlinka
        foreach (var binding in hand.Pointer.Bindings)
        {
            if (binding.Control.Device == InputDeviceKind.VRController && binding.Control.Side == side
                && binding.Control.Control == InputControlCatalog.VRPad)
            {
                _touchpadScroll.Reset();
                return float2.Zero;
            }
        }

        var scroll = target.ScrollUnderLaser(this, pointerId);
        var driver = input.ActiveVRDriver;
        var profile = side == Chirality.Left ? driver?.LeftInteractionProfile : driver?.RightInteractionProfile;
        var position = controller.TouchpadPosition;
        return _touchpadScroll.Read(controller, scroll is { IsDestroyed: false, CanInteract: true } ? scroll : null,
            profile, controller.TouchpadTouched, new float2(position.X, position.Y), delta);
    }

    internal static float StickNotches(float value, float delta)
    {
        float magnitude = MathF.Abs(value);
        if (magnitude <= StickDeadzone)
            return 0f;
        float push = MathF.Min(1f, (magnitude - StickDeadzone) / (1f - StickDeadzone));
        return MathF.Sign(value) * push * push * StickNotchesPerSecond * delta;
    }

    // VR only on purpose, outside VR secondary is the equipped tools and the laser firing it too would double every
    // click
    private bool ReadSecondaryPressed()
    {
        var input = Engine.Current?.InputInterface;
        if (input == null || !input.IsVRActive) return false;
        return input.Actions?.Interaction(ControllerSide.Value).Secondary.Held == true;
    }

    private static bool RaySphereIntersect(float3 origin, float3 direction, float3 center, float radius, out float t)
    {
        float3 oc = new(origin.x - center.x, origin.y - center.y, origin.z - center.z);
        float b = float3.Dot(oc, direction);
        float c = float3.Dot(oc, oc) - radius * radius;
        float disc = b * b - c;

        if (disc < 0f) { t = 0f; return false; }

        float sqrtDisc = MathF.Sqrt(disc);
        float nearT = -b - sqrtDisc;
        float farT = -b + sqrtDisc;

        if (nearT > 0f) { t = nearT; return true; }
        if (farT > 0f) { t = farT; return true; }

        t = 0f;
        return false;
    }

    // carried card is headed for a field so no laser hits it, not the holding hand, not the other hand, not other
    // users -xlinka
    private static bool IsCarriedCard(Slot slot)
        => slot.GetComponent<ReferenceGrip>() is { IsCarried: true } || slot.GetComponent<ValueGrip>() is { IsCarried: true };

    private bool IsSlotOnThisHierarchy(Slot candidate)
    {
        var current = candidate;
        while (current != null)
        {
            if (ReferenceEquals(current, Slot)) return true;
            if (_ignoreRoot != null && ReferenceEquals(current, _ignoreRoot)) return true;
            current = current.Parent;
        }
        return false;
    }

    private static floatQ AlignYToDirection(float3 direction)
    {
        float len = direction.Length;
        if (len < 0.0001f) return floatQ.Identity;

        float3 dir = new(direction.x / len, direction.y / len, direction.z / len);
        float3 axis = float3.Cross(float3.Up, dir);
        float axisLen = axis.Length;

        if (axisLen < 0.001f)
        {
            return float3.Dot(float3.Up, dir) > 0f
                ? floatQ.Identity
                : floatQ.AxisAngle(float3.Forward, MathF.PI);
        }

        float3 normAxis = new(axis.x / axisLen, axis.y / axisLen, axis.z / axisLen);
        float angle = MathF.Acos(System.Math.Clamp(float3.Dot(float3.Up, dir), -1f, 1f));
        return floatQ.AxisAngle(normAxis, angle);
    }
}
