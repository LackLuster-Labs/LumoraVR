// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Avatar;

[ComponentCategory("Users/Avatar")]
public sealed partial class EyeGazeDriver : Component, IFaceDriver
{
    // look shapes only, a full resolve would take the eyes' rest from wherever they happen to look now
    public void FaceShapesChanged() => _shapesChanged = true;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxYawDegrees = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxPitchDegrees = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SaccadeMinInterval = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SaccadeMaxInterval = new();
    public readonly Sync<float> Speed = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> TargetMinInterval = new(2f);
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> TargetMaxInterval = new(5f);
    // metres at the wearer's scale, around the held target - xlinka
    public readonly Sync<float> SaccadeOffset = new(0.1f);
    // authored frame with +Z forward - xlinka
    public readonly SyncRef<Slot> GazeReference = new();

    public readonly SyncRef<Slot> LeftEye = new();
    public readonly SyncRef<Slot> RightEye = new();
    // LeftEye and RightEye are pivots the eyeballs hang under. each turns in its parent from its rest toward the point
    // both eyes look at so they converge on something near, and whatever hangs under rides along untouched
    public readonly Sync<bool> EyePivots = new();
    // eye rotation in its parent looking straight ahead. a pivot's +Z is the way it looks and +Y up. left at zero a pivot
    // takes its own rotation when first found and a bone its skeleton rest. zero not identity by default because
    // identity is a real rest
    public readonly Sync<floatQ> LeftEyeRest = new(new floatQ(0f, 0f, 0f, 0f));
    public readonly Sync<floatQ> RightEyeRest = new(new floatQ(0f, 0f, 0f, 0f));
    // degrees, x up, y down, z the avatars left, w right, 0 uses the global yaw and pitch limit - xlinka
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float4> LeftEyeLimits = new();
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float4> RightEyeLimits = new();
    // circular swing limit on top of the directional ones, -1 uses the saved pivot limits - xlinka
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> LeftEyeMaxSwing = new(-1f);
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> RightEyeMaxSwing = new(-1f);
    public readonly Sync<float> LeftEyeMotionScale = new(1f);
    public readonly Sync<float> RightEyeMotionScale = new(1f);
    public readonly Sync<float> LeftEyeMotionExponent = new(1f);
    public readonly Sync<float> RightEyeMotionExponent = new(1f);
    // bones only, no look shapes by name. face tracking shapes turn the eyeball a second time on top of the bone
    public readonly Sync<bool> ExactEyes = new();

    // degrees, x toward its left, y up. hold range x to y seconds
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly SyncFieldList<float2> GlanceAngles = new();
    public readonly SyncFieldList<float> GlanceWeights = new();
    [Quantity(typeof(TimeKind))]
    public readonly SyncFieldList<float2> GlanceDurations = new();
    public readonly Sync<float> GlanceChance = new();
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> GlanceInterval = new();

    // weight of other users' heads and hands as gaze targets, nearer and more central is likelier, both 0 looks at
    // nobody
    // constructor defaults so older saves without these still look at users -xlinka
    public readonly Sync<float> HeadWeight = new(1f);
    public readonly Sync<float> HandWeight = new(0.5f);
    public readonly SyncList<EyeGazeBone> AdditionalEyes = new();
    // the pivots and the gaze reference look along their own +Z turned by this. a package comes in mirrored down Z so its
    // pivots look along -Z, anything built here leaves it at identity -xlinka
    public readonly Sync<floatQ> FrameTurn = new(floatQ.Identity);

    // -1 down, 1 up
    public float LookPitch { get; private set; }

    // radians from the face's front, yaw toward the avatar's left and pitch up
    public float GazeYaw => ClampYaw(_curYaw);
    public float GazePitch => ClampPitch(_curPitch);
    public bool GazeTracked { get; private set; }

    public Slot? LookingAt => _lookAt;

    // world space
    public float3 GazeDirection => GazeFrom(FaceFrame(_wearer.Current), GazeYaw, GazePitch);

    private const float Deg2Rad = MathF.PI / 180f;

    private enum LookKind { Left, Right, Up, Down, In, Out }

    private Slot _head = null!, _leftEye = null!, _rightEye = null!;
    // each eye bone's rotation in its parent looking straight, from the skeleton's rest, never from wherever the eye
    // happens to point when found. a viewer's copy arrives turned to the wearer's last look and kept that as its
    // straight ahead, so everyone else saw the eyes sat off in a corner - xlinka
    private floatQ _leftRestLocal = floatQ.Identity, _rightRestLocal = floatQ.Identity;
    private floatQ _leftStoredFallback, _rightStoredFallback;
    // a viewer's skeleton can land a moment after the rig, a rest found without it is looked up again for a while
    private bool _restSure;
    private float _restRecheck;
    private int _restTries;
    private bool _resolved;
    private bool _pivots;
    private Slot? _requestedLeft, _requestedRight;
    private bool _exactEyes;
    // a pivot with no stored rest gets its rotation when first found, kept while it stays the same slot
    private floatQ _leftFoundRest = floatQ.Identity, _rightFoundRest = floatQ.Identity;
    private Slot? _leftRestOf, _rightRestOf;
    // distance to the point the pivots meet on, five metres at the wearer's scale with nobody looked at
    private float _curDistance = RestDistance, _tgtDistance = RestDistance, _towardDistance = RestDistance;
    private const float RestDistance = 5f;
    private EyeStreamManager? _eyeTracking;
    private readonly AvatarFaceWearer _wearer = new();

    // flat-eye gaze via eyeLook blendshapes, side -1 combined 0 left 1 right, same gaze drives them
    private readonly List<(SkinnedMeshRenderer Renderer, int Index, LookKind Kind, int Side)> _lookTargets = new();

    private readonly Random _rng = new();
    private float _timer;
    private float _next = 1.5f;
    private float _curYaw, _curPitch, _tgtYaw, _tgtPitch; // radians
    private float _glanceClock;
    private float _idleYaw, _idlePitch, _idleWander;
    private float2 _idleOffset;
    private bool _glancing;
    private bool _shapesChanged;

    // tracked, each eye's own turn from looking straight out of the face toward the point the person looks at
    private float _leftYaw, _leftPitch, _rightYaw, _rightPitch;
    private float3 _leftRay = float3.Backward, _rightRay = float3.Backward;

    private Slot? _lookAt;
    private float3 _lookOffset;
    private float _lookLeft;
    private float _lookWander;
    private float _lookBreak;
    private readonly List<(Slot Slot, float Weight, float Break)> _candidates = new();
    private readonly List<User> _users = new();

    // degrees off face front a user's head or hand gets picked at, and dropped past
    private const float HeadAccept = 60f, HeadBreak = 75f, HandAccept = 30f, HandBreak = 40f;
    private const float LookRange = 10f;
    // odds after each hold that the eyes drift off a moment before picking again, never drifting reads as a stare
    private const double WanderChance = 0.4;

    public override void OnInit()
    {
        base.OnInit();
        MaxYawDegrees.Value = 18f;
        MaxPitchDegrees.Value = 12f;
        SaccadeMinInterval.Value = 0.25f;
        SaccadeMaxInterval.Value = 2f;
        Speed.Value = 25f;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (_wearer.Update(Slot))
            Release();
        var wearer = _wearer.Current;
        if (wearer == null)
            return;

        if (_resolved && (_pivots != EyePivots.Value || _requestedLeft != LeftEye.Target || _requestedRight != RightEye.Target))
            Release();
        if (!_resolved)
            Resolve();
        else if (_shapesChanged || _exactEyes != ExactEyes.Value)
        {
            ReleaseLookTargets();
            if (!ExactEyes.Value)
                ResolveLookTargets();
        }
        _shapesChanged = false;
        _exactEyes = ExactEyes.Value;
        if (_resolved && !_restSure && _restTries < 30 && (_restRecheck -= delta) <= 0f)
            RecheckRests();

        bool hasBones = (_pivots || _head is { IsDestroyed: false })
            && (_leftEye is { IsDestroyed: false } || _rightEye is { IsDestroyed: false });
        bool hasAdditionalEyes = ResolveAdditionalEyes(delta);
        bool hasLook = _lookTargets.Count > 0;
        if (!hasBones && !hasLook && !hasAdditionalEyes)
            return;

        float idleDistance = RestDistance * MathF.Max(wearer.GlobalScale, 0.01f);
        bool tracked = TryRealGaze(wearer, out float realYaw, out float realPitch, out float realDistance);
        GazeTracked = tracked;
        if (tracked)
        {
            _tgtYaw = realYaw;
            _tgtPitch = realPitch;
            _tgtDistance = realDistance;
            _lookAt = null;
        }
        else if (TryCameraGaze(wearer, out float cameraYaw, out float cameraPitch))
        {
            // held on the lens, the saccade clock waits until the camera releases
            _tgtYaw = cameraYaw;
            _tgtPitch = cameraPitch;
            _tgtDistance = _towardDistance;
            _timer = 0f;
            _lookAt = null;
        }
        else
        {
            _timer += delta;
            if (TryGlance(delta))
            {
                _glancing = true;
                _tgtDistance = idleDistance;
                _lookAt = null;
            }
            else if (_glancing && _timer < _next)
            {
            }
            else if (TryPersonGaze(wearer, delta, out float personYaw, out float personPitch))
            {
                _glancing = false;
                _tgtYaw = personYaw;
                _tgtPitch = personPitch;
                _tgtDistance = _towardDistance;
            }
            else
            {
                if (_timer >= _next)
                {
                    _glancing = false;
                    _timer = 0f;
                    _next = Interval(TargetMinInterval.Value, TargetMaxInterval.Value);
                    // sampling past the limits would bunch idle targets at the clamped edges - xlinka
                    _idleYaw = -Reach(3) + (float)_rng.NextDouble() * (Reach(2) + Reach(3));
                    _idlePitch = -Reach(1) + (float)_rng.NextDouble() * (Reach(0) + Reach(1));
                    _idleWander = 0f;
                }
                _idleWander -= delta;
                if (_idleWander <= 0f)
                {
                    _idleWander = Interval(SaccadeMinInterval.Value, SaccadeMaxInterval.Value);
                    float reach = MathF.Atan2(Nonnegative(SaccadeOffset.Value), RestDistance);
                    _idleOffset = new float2(RandomSigned(), RandomSigned()) * reach;
                }
                _tgtYaw = ClampYaw(_idleYaw + _idleOffset.x);
                _tgtPitch = ClampPitch(_idlePitch + _idleOffset.y);
                _tgtDistance = idleDistance;
            }
        }

        // tracked gaze already moves at the wearer's Eye Speed where it's read, easing it again here slows it for
        // every viewer
        // Speed only eases the idle look -xlinka
        float k = tracked ? 1f : 1f - MathF.Exp(-Nonnegative(Speed.Value) * MathF.Max(delta, 0f));
        _curYaw += (_tgtYaw - _curYaw) * k;
        _curPitch += (_tgtPitch - _curPitch) * k;
        _curDistance += (_tgtDistance - _curDistance) * k;
        // AimPivot limits the final angle, clamping before a scale under 1 would shrink the range twice - xlinka
        _curYaw = TargetYaw(_curYaw);
        _curPitch = TargetPitch(_curPitch);

        var left = LeftEyeLimits.Value;
        var right = RightEyeLimits.Value;
        if (tracked)
        {
            DriveTracked(wearer, left, right, hasBones, hasLook);
            DriveAdditionalEyes(wearer, tracked: true);
            return;
        }
        if (hasBones && _pivots)
        {
            var point = EyeCentre(wearer) + GazeFrom(FaceFrame(wearer), _curYaw, _curPitch) * _curDistance;
            AimPivot(_leftEye, PivotRest(LeftEyeRest.Value, _leftFoundRest), left, point,
                LeftEyeMaxSwing.Value, LeftEyeMotionScale.Value, LeftEyeMotionExponent.Value);
            AimPivot(_rightEye, PivotRest(RightEyeRest.Value, _rightFoundRest), right, point,
                RightEyeMaxSwing.Value, RightEyeMotionScale.Value, RightEyeMotionExponent.Value);
        }
        else if (hasBones)
        {
            var frame = FaceFrame(wearer);
            ApplyEye(_leftEye, PivotRest(LeftEyeRest.Value, _leftRestLocal), EyeYaw(left, _curYaw), EyePitch(left, _curPitch), frame);
            ApplyEye(_rightEye, PivotRest(RightEyeRest.Value, _rightRestLocal), EyeYaw(right, _curYaw), EyePitch(right, _curPitch), frame);
        }

        DriveAdditionalEyes(wearer, tracked: false);
        LookPitch = (Reached(left, _curPitch) + Reached(right, _curPitch)) * 0.5f;

        if (hasLook)
            DriveLook(_curYaw, _curPitch, _curYaw, _curPitch, left, right);
    }

    // each eye turns from its rest by its own angles about the view's up and side, the frame the tracker measured in.
    // straight ahead is the rest on any rig whatever way its eye bones point, near things pull the eyes in - xlinka
    private void DriveTracked(UserRoot wearer, float4 left, float4 right, bool hasBones, bool hasLook)
    {
        var view = ViewFrame(wearer);
        if (hasBones && _pivots)
        {
            TurnPivot(_leftEye, PivotRest(LeftEyeRest.Value, _leftFoundRest), view, PivotDirection(RestRay(_leftRay), left,
                LeftEyeMaxSwing.Value, LeftEyeMotionScale.Value, LeftEyeMotionExponent.Value));
            TurnPivot(_rightEye, PivotRest(RightEyeRest.Value, _rightFoundRest), view, PivotDirection(RestRay(_rightRay), right,
                RightEyeMaxSwing.Value, RightEyeMotionScale.Value, RightEyeMotionExponent.Value));
        }
        else if (hasBones)
        {
            ApplyEye(_leftEye, PivotRest(LeftEyeRest.Value, _leftRestLocal), EyeYaw(left, _leftYaw), EyePitch(left, _leftPitch), view);
            ApplyEye(_rightEye, PivotRest(RightEyeRest.Value, _rightRestLocal), EyeYaw(right, _rightYaw), EyePitch(right, _rightPitch), view);
        }

        LookPitch = (Reached(left, _leftPitch) + Reached(right, _rightPitch)) * 0.5f;

        if (hasLook)
            DriveLook(_leftYaw, _leftPitch, _rightYaw, _rightPitch, left, right);
    }

    // view space (-Z ahead, +X right) to a rest frame (+Z ahead, +X the avatar's left)
    private static float3 RestRay(float3 view) => new float3(-view.x, view.y, -view.z);

    // the wearer's view turned to look along +Z, the face frame of whoever wears it
    private static floatQ ViewFrame(UserRoot? wearer)
    {
        var head = wearer?.HeadRotation ?? floatQ.Identity;
        return Facing(head * float3.Backward, head * float3.Up);
    }

    // the pivot's rest turned in the world by the eye's clamped look, so the pivot's own axes never matter
    private void TurnPivot(Slot? eye, in floatQ rest, in floatQ frame, float3 look)
    {
        if (eye == null || eye.IsDestroyed)
            return;
        float yaw = MathF.Atan2(look.x, look.z);
        float pitch = MathF.Atan2(look.y, MathF.Sqrt(look.x * look.x + look.z * look.z));
        var gaze = frame * floatQ.AxisAngleRad(float3.Up, yaw) * floatQ.AxisAngleRad(float3.Right, -pitch) * frame.Inverse;
        var parent = eye.Parent?.GlobalRotation ?? floatQ.Identity;
        SetPivot(eye, parent.Inverse * gaze * parent * rest);
    }

    private bool TryGlance(float delta)
    {
        int count = System.Math.Min(GlanceAngles.Count, GlanceWeights.Count);
        if (count == 0 || GlanceInterval.Value <= 0f)
            return false;
        _glanceClock -= delta;
        if (_glanceClock > 0f)
            return false;
        _glanceClock += GlanceInterval.Value;
        if (_rng.NextDouble() >= GlanceChance.Value)
            return false;

        float total = 0f;
        for (int i = 0; i < count; i++)
            total += MathF.Max(GlanceWeights[i], 0f);
        if (total <= 0f)
            return false;
        float pick = (float)_rng.NextDouble() * total;
        int chosen = count - 1;
        for (int i = 0; i < count; i++)
        {
            pick -= MathF.Max(GlanceWeights[i], 0f);
            if (pick <= 0f)
            {
                chosen = i;
                break;
            }
        }

        var angle = GlanceAngles[chosen];
        var hold = chosen < GlanceDurations.Count ? GlanceDurations[chosen] : new float2(0.5f, 2f);
        _tgtYaw = TargetYaw(angle.x * Deg2Rad);
        _tgtPitch = TargetPitch(angle.y * Deg2Rad);
        _timer = 0f;
        _next = hold.x + (float)_rng.NextDouble() * MathF.Max(0f, hold.y - hold.x);
        _glanceClock = _next;
        return true;
    }

    // radians one eye can turn one way, 0 up, 1 down, 2 left, 3 right
    private float Limit(float4 limits, int way)
    {
        float set = way switch { 0 => limits.x, 1 => limits.y, 2 => limits.z, _ => limits.w };
        float cone = way < 2 ? MaxPitchDegrees.Value : MaxYawDegrees.Value;
        cone = System.Math.Clamp(Nonnegative(cone), 0f, way < 2 ? 90f : 180f);
        return MathF.Min(float.IsFinite(set) && set > 0f ? set : cone, cone) * Deg2Rad;
    }

    // gaze reach = the freer eye's limit
    private float Reach(int way) => MathF.Max(Limit(LeftEyeLimits.Value, way), Limit(RightEyeLimits.Value, way));

    private float ClampYaw(float yaw) => System.Math.Clamp(float.IsFinite(yaw) ? yaw : 0f, -Reach(3), Reach(2));

    private float ClampPitch(float pitch) => System.Math.Clamp(float.IsFinite(pitch) ? pitch : 0f, -Reach(1), Reach(0));

    private float TargetYaw(float yaw) => (_pivots || _hasAdditionalEyes) && float.IsFinite(yaw) ? yaw : ClampYaw(yaw);
    private float TargetPitch(float pitch) => (_pivots || _hasAdditionalEyes) && float.IsFinite(pitch) ? pitch : ClampPitch(pitch);

    private float EyeYaw(float4 limits, float yaw) => System.Math.Clamp(yaw, -Limit(limits, 3), Limit(limits, 2));

    private float EyePitch(float4 limits, float pitch) => System.Math.Clamp(pitch, -Limit(limits, 1), Limit(limits, 0));

    // fraction of one eye's up (+) or down (-) range the pitch uses, -1..1
    private float Reached(float4 limits, float pitch)
    {
        float way = Limit(limits, pitch >= 0f ? 0 : 1);
        return way < 1e-4f ? 0f : System.Math.Clamp(pitch / way, -1f, 1f);
    }

    // same for left (+) and right (-)
    private float ReachedYaw(float4 limits, float yaw)
    {
        float way = Limit(limits, yaw >= 0f ? 2 : 3);
        return way < 1e-4f ? 0f : System.Math.Clamp(yaw / way, -1f, 1f);
    }

    // yaw/pitch radians. +yaw about Up looks LEFT (right-handed), +pitch about Right rotates local -Z upward
    // In/Out are per eye, In = toward the nose
    private void DriveLook(float leftYawIn, float leftPitchIn, float rightYawIn, float rightPitchIn, float4 leftLimits, float4 rightLimits)
    {
        float leftYaw = ReachedYaw(leftLimits, leftYawIn), rightYaw = ReachedYaw(rightLimits, rightYawIn);
        float leftPitch = Reached(leftLimits, leftPitchIn), rightPitch = Reached(rightLimits, rightPitchIn);

        for (int i = 0; i < _lookTargets.Count; i++)
        {
            var (renderer, index, kind, side) = _lookTargets[i];
            if (renderer == null || renderer.IsDestroyed || !renderer.OwnsBlendShape(index, this))
            {
                _resolved = false; // mesh went away or our claim was lost, rescan next frame
                return;
            }

            float y = side == 0 ? leftYaw : side == 1 ? rightYaw : (leftYaw + rightYaw) * 0.5f;
            float p = side == 0 ? leftPitch : side == 1 ? rightPitch : (leftPitch + rightPitch) * 0.5f;
            float lookLeft = MathF.Max(y, 0f), lookRight = MathF.Max(-y, 0f);
            float w = kind switch
            {
                LookKind.Left => lookLeft,
                LookKind.Right => lookRight,
                LookKind.Up => MathF.Max(p, 0f),
                LookKind.Down => MathF.Max(-p, 0f),
                LookKind.In => side == 1 ? lookLeft : lookRight,   // left eye in = look right, right eye in = look left
                LookKind.Out => side == 1 ? lookRight : lookLeft,
                _ => 0f,
            };
            renderer.DriveBlendShapeWeight(index, w);
        }
    }

    // gaze axes belong to the face frame, not the eye bone's authored axes - xlinka
    private void ApplyEye(Slot? eye, in floatQ restLocal, float yaw, float pitch, in floatQ frame)
    {
        if (eye == null || eye.IsDestroyed)
            return;

        floatQ baseRot = (eye.Parent?.GlobalRotation ?? floatQ.Identity) * restLocal;

        floatQ gaze = frame * floatQ.AxisAngleRad(float3.Up, yaw)
            * floatQ.AxisAngleRad(float3.Right, -pitch) * frame.Inverse;

        floatQ eyeRot = gaze * baseRot;
        var parent = eye.Parent;
        var local = parent != null ? parent.GlobalRotationToLocal(eyeRot) : eyeRot;
        // computed per machine from the wearer's gaze, never sent, not a user edit so it bypasses permissions
        using (World?.DataModelPermissions?.EnterSystemBypass())
            eye.LocalRotation.SetValueSilently(local, change: true);
    }

    // turns from its rest toward the point, around the rest's up then its own side, each within that eye's limits
    // written in its parent so the head carries it -xlinka
    private void AimPivot(Slot? eye, in floatQ rest, float4 limits, float3 point, float swing, float scale, float exponent)
    {
        if (eye == null || eye.IsDestroyed)
            return;
        var parent = eye.Parent;
        var turn = Turn;
        floatQ restRot = (parent != null ? parent.GlobalRotation : floatQ.Identity) * rest * turn;
        float3 toward = point - eye.GlobalPosition;
        if (toward.LengthSquared < 1e-10f)
            return;
        // in the look frame +Z is ahead, +Y up and +X the avatar's left, which is where yaw counts toward
        float3 local = PivotDirection(restRot.Inverse * toward.Normalized, limits, swing, scale, exponent);
        SetPivot(eye, rest * turn * Facing(local, float3.Up) * turn.Inverse);
    }

    // a zero turn off an old save or the wire would collapse the frame -xlinka
    private floatQ Turn
    {
        get
        {
            var turn = FrameTurn.Value;
            float length = floatQ.Dot(turn, turn);
            return float.IsFinite(length) && length > 0.25f ? turn.Normalized : floatQ.Identity;
        }
    }

    // yaw and pitch clamps alone let a diagonal overshoot, saved pivots use one swing for all four limits - xlinka
    private float3 PivotDirection(float3 local, float4 limits, float swing, float scale, float exponent)
    {
        if (swing < 0f)
        {
            swing = MathF.Max(MathF.Max(limits.x, limits.y), MathF.Max(limits.z, limits.w));
            if (swing <= 0f) swing = 180f;
        }
        float max = System.Math.Clamp(Nonnegative(swing), 0f, 180f) * Deg2Rad;
        scale = Nonnegative(scale);
        if (max <= 1e-6f || scale == 0f || !float.IsFinite(local.LengthSquared) || local.LengthSquared < 1e-10f)
            return float3.Forward;
        local = local.Normalized;
        float angle = MathF.Acos(System.Math.Clamp(local.z, -1f, 1f));
        if (angle <= 1e-6f) return float3.Forward;
        exponent = float.IsFinite(exponent) ? MathF.Max(exponent, 0f) : 1f;
        float mapped = max * MathF.Pow(angle / max, exponent) * scale;
        float3 direction = AtAngle(local, MathF.Min(mapped, max));
        float yaw = EyeYaw(limits, MathF.Atan2(direction.x, direction.z));
        float pitch = EyePitch(limits, MathF.Atan2(direction.y, MathF.Sqrt(direction.x * direction.x + direction.z * direction.z)));
        direction = GazeFrom(floatQ.Identity, yaw, pitch);
        angle = MathF.Acos(System.Math.Clamp(direction.z, -1f, 1f));
        return angle > max ? AtAngle(direction, max) : direction;
    }

    private static float3 AtAngle(float3 toward, float angle)
    {
        var side = new float3(toward.x, toward.y, 0f);
        side = side.LengthSquared > 1e-10f ? side.Normalized : float3.Right;
        return side * MathF.Sin(angle) + float3.Forward * MathF.Cos(angle);
    }

    private static float Nonnegative(float value) => float.IsFinite(value) ? MathF.Max(value, 0f) : 0f;

    private float RandomSigned() => (float)_rng.NextDouble() * 2f - 1f;

    private float Interval(float min, float max)
    {
        min = MathF.Max(Nonnegative(min), 0.02f);
        max = MathF.Max(Nonnegative(max), min);
        return min + (float)_rng.NextDouble() * (max - min);
    }

    private void SetPivot(Slot? eye, in floatQ rotation)
    {
        if (eye == null || eye.IsDestroyed)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            eye.LocalRotation.SetValueSilently(rotation, change: true);
    }

    private static floatQ PivotRest(floatQ stored, floatQ found) => stored.LengthSquared > 0.25f ? stored.Normalized : found;

    // inverse of Toward, yaw and pitch from the face's front back to a direction
    private static float3 GazeFrom(floatQ frame, float yaw, float pitch)
        => frame * new float3(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    // +Z onto forward, then turned about it to keep up as close as it goes
    internal static floatQ Facing(float3 forward, float3 up)
    {
        if (forward.LengthSquared < 1e-10f)
            return floatQ.Identity;
        var f = forward.Normalized;
        float dot = System.Math.Clamp(f.z, -1f, 1f);
        var axis = float3.Cross(float3.Forward, f);
        floatQ swing = axis.LengthSquared > 1e-10f ? floatQ.AxisAngleRad(axis.Normalized, MathF.Acos(dot))
            : dot > 0f ? floatQ.Identity : floatQ.AxisAngleRad(float3.Up, MathF.PI);
        var want = up - f * float3.Dot(up, f);
        if (want.LengthSquared < 1e-10f)
            return swing;
        want = want.Normalized;
        var have = swing * float3.Up;
        float twist = MathF.Atan2(float3.Dot(f, float3.Cross(have, want)), float3.Dot(have, want));
        return floatQ.AxisAngleRad(f, twist) * swing;
    }

    // the tracked point in the view's own frame, each eye's ray to it from where that eye sits on the face. no eye
    // slot, a nominal eye either side of the view - xlinka
    private bool TryRealGaze(UserRoot wearer, out float yaw, out float pitch, out float distance)
    {
        yaw = 0f;
        pitch = 0f;
        distance = 0f;

        if (_eyeTracking != null && _eyeTracking.IsDestroyed)
            _eyeTracking = null;
        _eyeTracking ??= _wearer.Current?.GetRegisteredComponent<EyeStreamManager>();
        if (_eyeTracking == null || !_eyeTracking.IsTracking)
            return false;
        if (!_eyeTracking.TryGetFocus(out var focus))
            return false;
        float length = focus.Length;
        if (!float.IsFinite(length) || length < 1e-4f)
            return false;

        var dir = focus / length;
        var view = wearer.HeadRotation;
        var at = wearer.HeadPosition;
        _trackedFocus = at + view * focus;
        float half = EyeFocus.HalfIpd * MathF.Max(MathF.Abs(wearer.GlobalScale), 0.01f);
        _leftRay = EyeRay(_leftEye, new float3(-half, 0f, 0f));
        _rightRay = EyeRay(_rightEye, new float3(half, 0f, 0f));
        (_leftYaw, _leftPitch) = Angles(_leftRay);
        (_rightYaw, _rightPitch) = Angles(_rightRay);

        // view forward is local -Z, +yaw turns left about +Y. +X viewer right = negative yaw, -X = positive
        yaw = TargetYaw(MathF.Atan2(-dir.x, -dir.z));
        pitch = TargetPitch(MathF.Asin(System.Math.Clamp(dir.y, -1f, 1f)));
        distance = length;
        return true;

        float3 EyeRay(Slot? eye, float3 fallback)
        {
            var from = eye is { IsDestroyed: false } ? view.Inverse * (eye.GlobalPosition - at) : fallback;
            var ray = focus - from;
            return ray.LengthSquared > 1e-10f ? ray.Normalized : dir;
        }
    }

    private static (float Yaw, float Pitch) Angles(float3 view)
        => (MathF.Atan2(-view.x, -view.z), MathF.Atan2(view.y, MathF.Sqrt(view.x * view.x + view.z * view.z)));

    private bool TryCameraGaze(UserRoot wearer, out float yaw, out float pitch)
    {
        yaw = 0f;
        pitch = 0f;
        var user = wearer.ActiveUser;
        if (user == null || user.IsDestroyed)
            return false;
        var facing = wearer.HeadRotation * float3.Backward;
        if (!PhotoCamera.TryEyeTarget(user, wearer.HeadPosition, facing, out var lens))
            return false;
        return Toward(wearer, lens, out yaw, out pitch);
    }

    private float3 FaceFront(UserRoot? wearer) => FaceFrame(wearer) * float3.Forward;

    private floatQ FaceFrame(UserRoot? wearer)
    {
        if (GazeReference.Target is { IsDestroyed: false } reference)
            return reference.GlobalRotation * Turn;
        if (_pivots)
        {
            float3 forward = float3.Zero, up = float3.Zero;
            var turn = Turn;
            AddRest(_leftEye, PivotRest(LeftEyeRest.Value, _leftFoundRest));
            AddRest(_rightEye, PivotRest(RightEyeRest.Value, _rightFoundRest));
            if (forward.LengthSquared > 1e-8f) return Facing(forward, up);
            void AddRest(Slot? eye, floatQ rest)
            {
                if (eye is not { IsDestroyed: false }) return;
                var rotation = (eye.Parent?.GlobalRotation ?? floatQ.Identity) * rest * turn;
                forward += rotation * float3.Forward;
                up += rotation * float3.Up;
            }
        }
        // a worn face looks where its wearer looks. a frame kept from the head and body at the moment the eyes were found
        // was off by however far the head was turned then - xlinka
        return ViewFrame(wearer);
    }

    private bool Toward(UserRoot wearer, float3 point, out float yaw, out float pitch)
    {
        yaw = 0f;
        pitch = 0f;
        var toward = point - EyeCentre(wearer);
        if (toward.LengthSquared < 1e-8f)
            return false;
        _towardDistance = toward.Length;
        toward = FaceFrame(wearer).Inverse * toward.Normalized;
        yaw = MathF.Atan2(toward.x, toward.z);
        pitch = MathF.Atan2(toward.y, MathF.Sqrt(toward.x * toward.x + toward.z * toward.z));

        yaw = TargetYaw(yaw);
        pitch = TargetPitch(pitch);
        return true;
    }

    // people's heads and hands win over a random glance. picked by weight, nearer and more central likelier, held a few
    // seconds with a small wander and let go once out of the face's reach. own hands count, own head doesn't, and now
    // and then the eyes wander off between people. local pick per machine same as the random glances -xlinka
    private bool TryPersonGaze(UserRoot wearer, float delta, out float yaw, out float pitch)
    {
        yaw = 0f;
        pitch = 0f;
        if (HeadWeight.Value <= 0f && HandWeight.Value <= 0f)
        {
            _lookAt = null;
            return false;
        }

        _lookLeft -= delta;
        var centre = EyeCentre(wearer);
        var front = FaceFront(wearer);
        if (_lookAt is { IsDestroyed: false } held && _lookLeft > 0f && Off(held.GlobalPosition, centre, front) < _lookBreak)
        {
            _lookWander -= delta;
            if (_lookWander <= 0f)
            {
                _lookWander = Interval(SaccadeMinInterval.Value, SaccadeMaxInterval.Value);
                float reach = MathF.Max(wearer.GlobalScale, 0.01f) * Nonnegative(SaccadeOffset.Value);
                _lookOffset = new float3((float)_rng.NextDouble() * 2f - 1f, (float)_rng.NextDouble() * 2f - 1f,
                    (float)_rng.NextDouble() * 2f - 1f) * reach;
            }
            return Toward(wearer, held.GlobalPosition + _lookOffset, out yaw, out pitch);
        }

        bool wasHolding = _lookAt != null;
        _lookAt = null;
        if (wasHolding && _rng.NextDouble() < WanderChance)
            _lookLeft = 0.6f + (float)_rng.NextDouble() * 0.8f;
        // only picks again once the wait runs out, not every frame, so with nobody around the random glances carry on
        if (_lookLeft > 0f)
            return false;
        if (!Pick(wearer, centre, front))
        {
            _lookLeft = 1f + (float)_rng.NextDouble();
            return false;
        }
        _lookLeft = Interval(TargetMinInterval.Value, TargetMaxInterval.Value);
        _lookOffset = float3.Zero;
        _lookWander = Interval(SaccadeMinInterval.Value, SaccadeMaxInterval.Value);
        return Toward(wearer, _lookAt!.GlobalPosition, out yaw, out pitch);
    }

    // degrees between the face's front and a point
    private static float Off(float3 point, float3 centre, float3 front)
    {
        var to = point - centre;
        float length = to.Length;
        if (length < 1e-5f)
            return 180f;
        return MathF.Acos(System.Math.Clamp(float3.Dot(to / length, front), -1f, 1f)) * (180f / MathF.PI);
    }

    private bool Pick(UserRoot wearer, float3 centre, float3 front)
    {
        _candidates.Clear();
        _users.Clear();
        World?.GetAllUsers(_users);
        float range = LookRange * MathF.Max(wearer.GlobalScale, 0.01f);
        float total = 0f;
        foreach (var user in _users)
        {
            if (user == null || user.IsDestroyed || user.Root is not { IsDestroyed: false } root)
                continue;
            if (!ReferenceEquals(root, wearer))
                Offer(root.HeadSlot, HeadWeight.Value, HeadAccept, HeadBreak);
            Offer(root.LeftHandSlot, HandWeight.Value, HandAccept, HandBreak);
            Offer(root.RightHandSlot, HandWeight.Value, HandAccept, HandBreak);
        }
        _users.Clear();
        if (_candidates.Count == 0 || total <= 0f)
            return false;
        float pick = (float)_rng.NextDouble() * total;
        var chosen = _candidates[^1];
        foreach (var candidate in _candidates)
        {
            pick -= candidate.Weight;
            if (pick <= 0f)
            {
                chosen = candidate;
                break;
            }
        }
        _candidates.Clear();
        _lookAt = chosen.Slot;
        _lookBreak = chosen.Break;
        return true;

        void Offer(Slot? slot, float weight, float accept, float breakAngle)
        {
            if (slot == null || slot.IsDestroyed || weight <= 0f || !slot.IsActive)
                return;
            float distance = (slot.GlobalPosition - centre).Length;
            if (distance > range || distance < 1e-3f)
                return;
            float off = Off(slot.GlobalPosition, centre, front);
            if (off >= accept)
                return;
            float w = weight / (MathF.Max(off, 1f) * MathF.Max(distance, 0.1f));
            _candidates.Add((slot, w, breakAngle));
            total += w;
        }
    }

    // between the eyes if both, else the one eye, else the head
    private float3 EyeCentre(UserRoot wearer)
    {
        Slot? left = _leftEye is { IsDestroyed: false } ? _leftEye : null;
        Slot? right = _rightEye is { IsDestroyed: false } ? _rightEye : null;
        if (left != null && right != null)
            return (left.GlobalPosition + right.GlobalPosition) * 0.5f;
        if (left != null)
            return left.GlobalPosition;
        if (right != null)
            return right.GlobalPosition;
        return _head != null && !_head.IsDestroyed ? _head.GlobalPosition : wearer.HeadPosition;
    }

    // restore authored eye pose and release look shapes, bone writes are local and silent so nothing else restores them
    private void Release()
    {
        ReleaseAdditionalEyes();
        if (_resolved && _pivots)
        {
            SetPivot(_leftEye, PivotRest(LeftEyeRest.Value, _leftFoundRest));
            SetPivot(_rightEye, PivotRest(RightEyeRest.Value, _rightFoundRest));
        }
        else if (_resolved && _head != null && !_head.IsDestroyed)
        {
            ApplyEye(_leftEye, PivotRest(LeftEyeRest.Value, _leftRestLocal), 0f, 0f, floatQ.Identity);
            ApplyEye(_rightEye, PivotRest(RightEyeRest.Value, _rightRestLocal), 0f, 0f, floatQ.Identity);
        }
        foreach (var (renderer, index, _, _) in _lookTargets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        _lookTargets.Clear();
        _resolved = false;
        _eyeTracking = null;
        _curYaw = _curPitch = _tgtYaw = _tgtPitch = 0f;
        _curDistance = _tgtDistance = RestDistance;
        _timer = 0f;
        _next = _glanceClock = _idleWander = 0f;
        _idleYaw = _idlePitch = 0f;
        _idleOffset = float2.Zero;
        LookPitch = 0f;
        GazeTracked = false;
        _lookAt = null;
        _lookLeft = 0f;
        _glancing = false;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        if (Slot != null)
            Slot.ActiveChanged += OnSlotActiveChanged;
    }

    // switched off = no more updates, so release here
    private void OnSlotActiveChanged(Slot slot)
    {
        if (Slot != null && !Slot.IsActive)
            Release();
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        Release();
    }

    public override void OnDestroy()
    {
        AdditionalEyes.ElementsRemoving -= OnEyesRemoving;
        if (Slot != null)
            Slot.ActiveChanged -= OnSlotActiveChanged;
        Release();
        base.OnDestroy();
    }

    private void Resolve()
    {
        var rig = OwnParts.Component<HumanoidRig>(Slot);
        if (rig == null && !EyePivots.Value)
            return; // keep trying until a rig appears

        _requestedLeft = LeftEye.Target;
        _requestedRight = RightEye.Target;
        _head = rig?.TryGetBone(BodyNode.Head)!;
        _leftEye = _requestedLeft is { IsDestroyed: false } left ? left : EyePivots.Value ? null! : rig?.TryGetBone(BodyNode.LeftEye)!;
        _rightEye = _requestedRight is { IsDestroyed: false } right ? right : EyePivots.Value ? null! : rig?.TryGetBone(BodyNode.RightEye)!;

        _pivots = EyePivots.Value;
        _restSure = true;
        _restTries = 0;
        _restRecheck = 1f;
        if (_pivots)
            MendStampedRests();
        if (!_pivots && _leftEye is { IsDestroyed: false })
            _leftRestLocal = RestOf(_leftEye, LeftEyeRest);
        if (!_pivots && _rightEye is { IsDestroyed: false })
            _rightRestLocal = RestOf(_rightEye, RightEyeRest);

        // a pivot with a stored rest never needs a found one
        if (_pivots && _leftEye is { IsDestroyed: false } && !ReferenceEquals(_leftRestOf, _leftEye) && !(LeftEyeRest.Value.LengthSquared > 0.25f))
        {
            _leftFoundRest = RestOf(_leftEye, null);
            _leftRestOf = _leftEye;
        }
        if (_pivots && _rightEye is { IsDestroyed: false } && !ReferenceEquals(_rightRestOf, _rightEye) && !(RightEyeRest.Value.LengthSquared > 0.25f))
        {
            _rightFoundRest = RestOf(_rightEye, null);
            _rightRestOf = _rightEye;
        }

        if (ExactEyes.Value)
            ReleaseLookTargets();
        else
            ResolveLookTargets();
        _resolved = true; // bone eyes and/or eyeLook blendshapes drive from here, else no-op
    }

    // the skeleton keeps each bone's rest against the bone above it, the eye's own parent on any normal rig. an eye no
    // skeleton lists, or one under a helper, keeps the rotation it has when found, and the wearer stores that so every
    // viewer and the next load start from the same straight ahead - xlinka
    private floatQ RestOf(Slot eye, Sync<floatQ>? store)
    {
        if (SkeletonRest(eye, out var rest))
        {
            if (ReferenceEquals(store, LeftEyeRest))
                ReplaceFallback(LeftEyeRest, ref _leftStoredFallback, rest);
            else if (ReferenceEquals(store, RightEyeRest))
                ReplaceFallback(RightEyeRest, ref _rightStoredFallback, rest);
            return rest;
        }
        _restSure = false;
        var found = eye.LocalRotation.Value;
        if (store != null && !(store.Value.LengthSquared > 0.25f) && Slot is { IsUnderLocalUser: true })
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                store.Value = found;
            if (ReferenceEquals(store, LeftEyeRest))
                _leftStoredFallback = found;
            else if (ReferenceEquals(store, RightEyeRest))
                _rightStoredFallback = found;
        }
        return found;
    }

    private bool SkeletonRest(Slot eye, out floatQ rest) => SkeletonRestAt(eye, Slot, out rest);

    private bool SkeletonRestAt(Slot eye, Slot searchRoot, out floatQ rest)
    {
        rest = floatQ.Identity;
        var parent = eye.Parent;
        foreach (var skeleton in OwnParts.Components<SkeletonBuilder>(searchRoot))
        {
            int count = System.Math.Min(skeleton.BoneSlots.Count, skeleton.RestPoseTransforms.Count);
            int at = -1;
            bool parentListed = false;
            for (int i = 0; i < count; i++)
            {
                var bone = skeleton.BoneSlots[i];
                if (ReferenceEquals(bone, eye))
                    at = i;
                else if (parent != null && ReferenceEquals(bone, parent))
                    parentListed = true;
            }
            if (at >= 0 && parentListed && TrackerFit.TryDecompose(skeleton.RestPoseTransforms[at], out _, out var found)
                && found.LengthSquared > 0.25f)
            {
                rest = found.Normalized;
                return true;
            }
        }
        return false;
    }

    // only a skeleton rest is taken now, the eye's own rotation is the driven look by this point
    private void RecheckRests()
    {
        _restRecheck = 1f;
        _restTries++;
        bool sure = true;
        if (_leftEye is { IsDestroyed: false } && !(_pivots && LeftEyeRest.Value.LengthSquared > 0.25f))
        {
            if (SkeletonRest(_leftEye, out var rest))
            {
                if (_pivots) _leftFoundRest = rest;
                else
                {
                    _leftRestLocal = rest;
                    ReplaceFallback(LeftEyeRest, ref _leftStoredFallback, rest);
                }
            }
            else
                sure = false;
        }
        if (_rightEye is { IsDestroyed: false } && !(_pivots && RightEyeRest.Value.LengthSquared > 0.25f))
        {
            if (SkeletonRest(_rightEye, out var rest))
            {
                if (_pivots) _rightFoundRest = rest;
                else
                {
                    _rightRestLocal = rest;
                    ReplaceFallback(RightEyeRest, ref _rightStoredFallback, rest);
                }
            }
            else
                sure = false;
        }
        _restSure = sure;
    }

    // package imports from before FrameTurn stored each pivot's look frame as its rest, half a turn off the pivot the
    // package had, so the eyeballs sat looking into the skull. the package's gaze reference kept its mirrored frame, so
    // such an import has rests looking straight back along the reference. the wearer turns them round once -xlinka
    private void MendStampedRests()
    {
        if (Slot is not { IsUnderLocalUser: true } || MathF.Abs(Turn.w) < 0.9999f
            || GazeReference.Target is not { IsDestroyed: false } reference)
            return;
        float3 front = reference.GlobalRotation * float3.Forward;
        bool any = false;
        foreach (var (eye, rest) in new[] { (_leftEye, LeftEyeRest.Value), (_rightEye, RightEyeRest.Value) })
        {
            if (eye is not { IsDestroyed: false })
                continue;
            // a found rest was never stamped
            if (!(rest.LengthSquared > 0.25f))
                return;
            var look = (eye.Parent?.GlobalRotation ?? floatQ.Identity) * rest.Normalized * float3.Forward;
            if (float3.Dot(look, front) > -0.5f)
                return;
            any = true;
        }
        if (!any)
            return;
        var half = floatQ.AxisAngleRad(float3.Up, MathF.PI);
        using (World?.DataModelPermissions?.EnterSystemBypass())
        {
            FrameTurn.Value = half;
            if (LeftEyeRest.Value.LengthSquared > 0.25f)
                LeftEyeRest.Value = (LeftEyeRest.Value.Normalized * half).Normalized;
            if (RightEyeRest.Value.LengthSquared > 0.25f)
                RightEyeRest.Value = (RightEyeRest.Value.Normalized * half).Normalized;
        }
        Logging.Logger.Log($"EyeGazeDriver: eye pivots on '{Slot.SlotName.Value}' looked back into the head, turned round");
    }

    private void ReplaceFallback(Sync<floatQ> store, ref floatQ fallback, floatQ rest)
    {
        // the saved fallback would hide a late skeleton rest forever so replace only what we wrote - xlinka
        if (fallback.LengthSquared > 0.25f && store.Value.Equals(fallback) && Slot is { IsUnderLocalUser: true })
        {
            using (World?.DataModelPermissions?.EnterSystemBypass())
                store.Value = rest;
        }
        fallback = default;
    }

    private void ReleaseLookTargets()
    {
        foreach (var (renderer, index, _, _) in _lookTargets)
        {
            if (renderer != null && !renderer.IsDestroyed)
                renderer.ReleaseBlendShape(index, this);
        }
        _lookTargets.Clear();
    }

    // disjoint from the pupil/widen/squeeze/frown shapes EyeExpressionDriver claims
    private void ResolveLookTargets()
    {
        ReleaseLookTargets();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(Slot))
        {
            for (int i = 0; i < renderer.BlendShapeCount; i++)
            {
                var name = renderer.BlendShapeName(i);
                if (string.IsNullOrEmpty(name))
                    continue;
                var classified = ClassifyLook(name.ToLowerInvariant());
                if (classified == null || renderer.IsShapeDriven(i))
                    continue;
                if (renderer.ClaimBlendShape(i, this, SkinnedMeshRenderer.BlendShapePriorityEye))
                    _lookTargets.Add((renderer, i, classified.Value.Kind, classified.Value.Side));
            }
        }
    }

    private static (LookKind Kind, int Side)? ClassifyLook(string lower)
    {
        if (!lower.Contains("look"))
            return ClassifyEyeDirection(lower);
        int side = SideOf(lower);
        if (lower.Contains("lookin")) return (LookKind.In, side);
        if (lower.Contains("lookout")) return (LookKind.Out, side);
        if (lower.Contains("lookup")) return (LookKind.Up, side);
        if (lower.Contains("lookdown")) return (LookKind.Down, side);
        if (lower.Contains("lookleft")) return (LookKind.Left, side);
        if (lower.Contains("lookright")) return (LookKind.Right, side);
        return null;
    }

    // vendor eye shapes, eye then direction like Eye_Right_Up. exact three-part names only, Eye_Left_Wide keeps its
    // driver
    // side comes from position, Eye_Right_Left is the right eye looking left ffs so a search for "left" picks the
    // wrong eye -xlinka
    private static (LookKind Kind, int Side)? ClassifyEyeDirection(string lower)
    {
        var parts = lower.Split('_');
        if (parts.Length != 3 || parts[0] != "eye")
            return null;
        int side = parts[1] == "left" ? 0 : parts[1] == "right" ? 1 : -1;
        if (side < 0)
            return null;
        return parts[2] switch
        {
            "left" => (LookKind.Left, side),
            "right" => (LookKind.Right, side),
            "up" => (LookKind.Up, side),
            "down" => (LookKind.Down, side),
            _ => null,
        };
    }

    private static int SideOf(string lower)
    {
        if (lower.Contains("left")) return 0;
        if (lower.Contains("right")) return 1;
        if (EndsWithSideToken(lower, 'l')) return 0;
        if (EndsWithSideToken(lower, 'r')) return 1;
        return -1;
    }

    private static bool EndsWithSideToken(string s, char side)
    {
        if (s.Length < 2 || s[s.Length - 1] != side)
            return false;
        char sep = s[s.Length - 2];
        return sep == '_' || sep == '.' || sep == '-' || sep == ' ';
    }
}
