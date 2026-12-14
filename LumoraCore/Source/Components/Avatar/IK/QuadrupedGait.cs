// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar.IK;

public enum QuadGaitMode
{
    // diagonal pairs, FR with RL then FL with RR. default, a fox or horse at speed
    Trot = 0,
    // four-beat, overlapping swings, at least two paws down
    Walk = 1,
    // lateral pairs, both left then both right. camels and some horses
    Pace = 2,
    // both fronts then both rears, a bounding run
    Bound = 3,
}

internal struct QuadLimbGait
{
    public bool Init;
    public bool Stepping;
    public float3 Planted;
    public float3 StepFrom;
    public float3 StepTo;
    public floatQ PlantedRot;
    public floatQ StepFromRot;
    public floatQ StepToRot;
    public float StepLift;
    // metres of arc for the current swing, fixed at lift
    public float StepArc;
    public float3 GroundNormal;
    public floatQ CurrentRot;
    public float3 CurrentPos;
    public float SwingT;
    public float SwingRate;
    // swing aim direction, ReAimed = already re-aimed once
    public float3 StepDir;
    public bool ReAimed;
    // flat distance from the planted point to this frames home point, drives the step trigger and the settle
    public float DistFromHome;
    // extension diagnostics, they dont trigger repeated steps to unreachable homes
    public float Stretch;
    public float HomeStretch;
}

internal struct QuadGaitInput
{
    public float Dt;
    public float3 BodyCentre;
    public float3 BodyForward;
    public float BodyLength;
    public float StrideLength;
    public float DutyFactor;
    public float StepHeight;
    public float StepThreshold;
    public float StepAngleThresholdDeg;
    // max touch-down lead in seconds of travel, 0 = only the legs reach caps it
    public float StepPrediction;
    // nominal swing duration, cadence allows up to 1.6x this at a slow walk
    public float StepDuration;
    // stride and lead scale sideways and backwards, 1 = same as forward
    public float SidewaysRatio;
    public float BackwardsRatio;
    public float MaxStepVelocity;
    public float GroundY;
    public bool Grounded;
    public float3 RootDelta;
    public QuadGaitMode Mode;
    public float3[] Home;               // [4] body-fixed home point per limb, y = root plane
    public float3[] HomeDelta;          // [4] how far each home point moved since the last tick, flat
    public float3[] LimbRoots;          // [4] live limb root, for the stretch test
    public float[] LimbReach;           // [4] root-to-paw distance the leg may not exceed, 0 = no test
    public float[]? PawClearance;       // [4] paw bone over the floor when planted, the leg ends there not at the floor
    public Slot?[] Proxies;             // [4]
    public float ConformScale;
}

// four-beat walk and paired gaits, always at least two paws down -xlinka
internal sealed class QuadrupedGait
{
    // indexed by QuadLimbId: FrontLeft, FrontRight, RearLeft, RearRight
    // limbs sharing an offset are a pair group and may be airborne together
    private static readonly float[][] PhaseOffsets =
    {
        new[] { 0.5f, 0.0f, 0.0f, 0.5f },     // Trot:  FR + RL together, then FL + RR
        new[] { 0.5f, 0.0f, 0.25f, 0.75f },   // Walk: four distinct lift times
        new[] { 0.0f, 0.5f, 0.0f, 0.5f },     // Pace:  both left, then both right
        new[] { 0.0f, 0.0f, 0.5f, 0.5f },     // Bound: both front, then both rear
    };

    // fraction of the cycle a limb is airborne at speed, only feeds the swing rate floor when moving fast
    // trot capped at 0.5 so both pairs can never be airborne
    private static readonly float[] DutyFactors = { 0.42f, 0.28f, 0.42f, 0.48f };

    public float Phase;
    public readonly QuadLimbGait[] Limbs = new QuadLimbGait[QuadLimb.Count];

    private float3 _smoothedVel;
    private float3 _prevBodyXZ;
    private bool _hasPrev;
    private bool _wasGrounded = true;
    private float3 _prevForward = float3.Backward;
    private readonly List<Slot> _rayExclude = new(1);

    private readonly float3[] _landing = new float3[QuadLimb.Count];
    private readonly bool[] _wants = new bool[QuadLimb.Count];
    // seconds until a paw whose group already lifted lifts itself, 0 = not waiting
    private readonly float[] _liftDelay = new float[QuadLimb.Count];
    private float _stepCooldown;
    private float _sinceLift = 1e3f;
    private float _liftInterval;
    private int _nextGroup;
    private bool _wasMoving;
    private QuadGaitMode _activeMode;
    private float _swingDuration;
    private float _swingHeight;
    private float3 _instantVel;
    private float3 _travelDir = float3.Backward;
    private int _startupSteps;
    private static readonly int[] WalkOrder = { 1, 2, 0, 3 };
    private static readonly int[] RightStepOrder = { 1, 3, 0, 2 };
    private static readonly int[] LeftStepOrder = { 0, 2, 1, 3 };
    private int[] _walkOrder = WalkOrder;

    private const float GroundProbeUp = 0.5f;
    private const float GroundProbeDown = 1.0f;
    private const float GaitVelocitySmoothing = 10f;
    private const float SwingToeDip = 0.22f;
    private const float GlideFollow = 12f;

    // shares = MidlineMargin of the pairs track, SameSideAvoidance of body length, TrailingLiftDelay of the swing
    // LateralOrderStart/Full = of the travel directions lateral component -xlinka
    private const float MidlineMargin = 0.25f;
    private const float PairGapRatio = 0.5f;
    private const float SameSideAvoidance = 0.2f;
    private const float TrailingLiftDelay = 0.35f;
    private const float LateralOrderStart = 0.5f;
    private const float LateralOrderFull = 0.85f;
    private const float SideStepTrackRatio = 0.55f;
    private const float MinSideInterval = 0.14f;

    private const float ReferenceSpeedRatio = 1.4f;
    private const float MinStrideRatio = 0.4f;
    private const float FirstSwingScale = 0.6f;
    private const float ReachMargin = 0.2f;
    private const float ReAimCos = 0.7071f;
    // min time between lifts and min swing, below it a pair leaves before the other lands
    // 0.1 s keeps the stance in reach up to a 2x size animals desktop walk at 10 m/s, at 0.16 the hind paws skate a
    // fucking metre a stride -xlinka
    private const float MinInterval = 0.1f;
    private const float MinSwing = 0.1f;

    private readonly float3[] _limbVel = new float3[QuadLimb.Count];
    private readonly float3[] _limbDir = new float3[QuadLimb.Count];

    // lifts whose lead the reach clamp shortened, for the diagnostics line
    public int ReachClampBites { get; private set; }
    private readonly bool[] _leadClamped = new bool[QuadLimb.Count];

    private World? _world;
    private Slot? _userSlot;

    public UprightFrame? Upright;

    public void Bind(World? world, Slot? userSlot)
    {
        _world = world;
        _userSlot = userSlot;
    }

    public float LocalPhase(QuadLimbId id, QuadGaitMode mode)
        => Frac(Phase - PhaseOffsets[(int)mode][(int)id]);

    public void Tick(in QuadGaitInput input)
    {
        float dt = MathF.Max(input.Dt, 1e-5f);
        AdvancePhase(input, dt);
        float3 planarDelta = input.RootDelta;
        planarDelta.y = 0f;
        bool teleported = planarDelta.Length > MathF.Max(input.BodyLength * 2f, 0.5f);
        if (teleported)
        {
            _instantVel = _smoothedVel = float3.Zero;
            _wasMoving = false;
            Array.Clear(_liftDelay);
            Array.Clear(_limbVel);
        }
        float limbFollow = 1f - MathF.Exp(-dt * GaitVelocitySmoothing);
        float fastestLimb = 0f;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            float3 step = input.HomeDelta != null && !teleported ? input.HomeDelta[i] : float3.Zero;
            step.y = 0f;
            float3 instant = step / dt;
            if (instant.Length > input.MaxStepVelocity)
                instant = instant.Normalized * input.MaxStepVelocity;
            _limbVel[i] = float3.Lerp(_limbVel[i], instant, limbFollow);
            fastestLimb = MathF.Max(fastestLimb, instant.Length);
        }
        _stepCooldown = MathF.Max(_stepCooldown - dt, 0f);
        _sinceLift = MathF.Min(_sinceLift + dt, 1e3f);
        float bodyLength = MathF.Max(input.BodyLength, 0.1f);
        bool moving = MathF.Max(_instantVel.Length, fastestLimb) > bodyLength * 0.06f;
        float3 right = float3.Cross(input.BodyForward, float3.Up).Normalized;
        float track = MathF.Min(MathF.Abs(float3.Dot(input.Home[1] - input.Home[0], right)),
            MathF.Abs(float3.Dot(input.Home[3] - input.Home[2], right)));
        float sideDistance = MathF.Max(track, bodyLength * 0.1f) * SideStepTrackRatio;
        float maxSideSpeed = sideDistance / MinSideInterval;
        float3 gaitVelocity = LimitSideVelocity(_instantVel, right, maxSideSpeed);
        float3 direction = moving ? gaitVelocity.Normalized : input.BodyForward;
        float speed = MathF.Max(float3.Dot(LimitSideVelocity(_smoothedVel, right, maxSideSpeed), direction), gaitVelocity.Length);
        _travelDir = direction;
        // cadence follows the paw with furthest to go, so a turn in place steps as fast as the rear needs
        float cadenceSpeed = speed;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            float3 limbVel = LimitSideVelocity(_limbVel[i], right, maxSideSpeed);
            float limbSpeed = limbVel.Length;
            cadenceSpeed = MathF.Max(cadenceSpeed, limbSpeed);
            _limbDir[i] = moving && limbSpeed > bodyLength * 0.03f ? limbVel / limbSpeed : direction;
        }
        float lateral = float3.Dot(direction, right);
        float facing = float3.Dot(direction, input.BodyForward);
        // stride scale by travel direction, 1 ahead, BackwardsRatio behind, SidewaysRatio across, blended by share
        float sidewaysRatio = input.SidewaysRatio > 0f ? input.SidewaysRatio : 1f;
        float backwardsRatio = input.BackwardsRatio > 0f ? input.BackwardsRatio : 1f;
        float ratio = Lerp(Lerp(1f, backwardsRatio, MathF.Max(0f, -facing)), sidewaysRatio, MathF.Abs(lateral));
        float lateralWeight = System.Math.Clamp((MathF.Abs(lateral) - LateralOrderStart) / (LateralOrderFull - LateralOrderStart), 0f, 1f);
        bool movingRight = lateral > 0f;
        float trotThreshold = _activeMode == QuadGaitMode.Trot ? 0.75f : 1f;
        QuadGaitMode requested = input.Mode == QuadGaitMode.Trot && speed < bodyLength * trotThreshold
            ? QuadGaitMode.Walk : input.Mode;
        bool sidestepping = moving && MathF.Abs(lateral) >= 0.65f;
        if (sidestepping)
            requested = QuadGaitMode.Pace;
        if (!AnyBusy() && requested != _activeMode)
        {
            _activeMode = requested;
            _nextGroup = sidestepping && movingRight ? 1 : 0;
        }
        int groups = _activeMode == QuadGaitMode.Walk ? 4 : 2;
        if (moving && !_wasMoving)
            _startupSteps = groups;
        float speedScale = System.Math.Clamp(speed / (bodyLength * ReferenceSpeedRatio), 0f, 2f);
        float stride = input.StrideLength * ratio * MathF.Max(MathF.Sqrt(speedScale), MinStrideRatio);
        float interval = System.Math.Clamp(stride / MathF.Max(cadenceSpeed * groups, 0.05f), MinInterval, 0.55f);
        if (sidestepping)
            interval = System.Math.Clamp(sideDistance / MathF.Max(MathF.Abs(float3.Dot(gaitVelocity, right)), 0.05f), MinSideInterval, 0.4f);
        float cycle = interval * groups;
        float duty = input.DutyFactor > 0f ? input.DutyFactor : DutyFactors[(int)_activeMode];
        float swingShare = System.Math.Clamp(duty * groups, 0.65f, groups == 4 ? 1.8f : 0.95f);
        _swingDuration = System.Math.Clamp(interval * swingShare, MinSwing, MathF.Max(input.StepDuration * 1.6f, MinSwing));
        if (moving && _startupSteps > 0)
            _swingDuration = MathF.Max(_swingDuration * FirstSwingScale, MinSwing);
        if (!moving)
            _swingDuration = MathF.Min(_swingDuration, 0.22f);
        _swingHeight = MathF.Max(input.StepHeight, 0f);
        // swing travel on top only because the landing is measured from home at lift and the body keeps moving
        // less one frame, the swing clock advances on the lift frame before the body moves again
        bool leading = moving && input.Grounded;
        float avoidance = bodyLength * SameSideAvoidance;
        float threshold = MathF.Max(input.StepThreshold, 0.001f);
        floatQ desiredRot = BuildPawRotation(input.BodyForward);

        for (int i = 0; i < QuadLimb.Count; i++)
        {
            ref var gait = ref Limbs[i];
            if (gait.Init)
            {
                // above lateral stepping speed the contact path rides with the excess of its OWN homes travel, not
                // the
                // user roots
                // the user root isnt under the animal, turning about the head swings it on a wide arc and every
                // bloody
                // planted paw slides with it -xlinka
                float3 carry;
                if (teleported || !input.Grounded || !_wasGrounded)
                {
                    carry = input.RootDelta;
                }
                else
                {
                    float3 homeStep = input.HomeDelta != null ? input.HomeDelta[i] : float3.Zero;
                    float homeSide = float3.Dot(homeStep, right);
                    carry = right * (homeSide - System.Math.Clamp(homeSide, -maxSideSpeed * dt, maxSideSpeed * dt));
                }
                gait.Planted += carry;
                gait.StepFrom += carry;
                gait.StepTo += carry;
                gait.CurrentPos += carry;
            }
            float3 home = input.Home[i];
            float limbSpeed = moving ? LimitSideVelocity(_limbVel[i], right, maxSideSpeed).Length : 0f;
            float limbStanceLead = limbSpeed * MathF.Max(cycle - _swingDuration, 0f) * 0.5f;
            if (input.StepPrediction > 0f)
                limbStanceLead = MathF.Min(limbStanceLead, limbSpeed * input.StepPrediction);
            float limbSwingTravel = limbSpeed * MathF.Max(_swingDuration - dt, 0f);
            float limbLead = limbStanceLead;
            float reach = HorizontalReach(i, in input);
            _leadClamped[i] = false;
            if (reach >= 0f && limbLead > reach * (1f - ReachMargin))
            {
                limbLead = reach * (1f - ReachMargin);
                _leadClamped[i] = true;
            }
            float3 lead = leading ? _limbDir[i] * (limbLead + limbSwingTravel) : float3.Zero;
            float3 landing = ConstrainLanding(i, home + lead, leading ? _limbDir[i] * limbSwingTravel : float3.Zero, in input, right, avoidance);
            landing.y = input.GroundY;
            _landing[i] = landing;
            if (!input.Grounded)
            {
                GlideLimb(ref gait, home, desiredRot, 1f - MathF.Exp(-dt * GlideFollow), input.Proxies[i]);
                gait.StepLift = 0f;
                gait.CurrentPos = gait.Planted;
                gait.CurrentRot = gait.PlantedRot;
                _wants[i] = false;
                continue;
            }
            if (!gait.Init)
            {
                gait.Planted = home;
                gait.Planted.y = landing.y;
                gait.PlantedRot = desiredRot;
                gait.CurrentPos = gait.Planted;
                gait.CurrentRot = desiredRot;
                gait.Init = true;
            }
            // probe the contact itself while planted, a future landing cant move the support floor
            if (!gait.Stepping)
            {
                bool contactHit = TryGroundHeight(gait.Planted.x, gait.Planted.z, input.GroundY, out float contactY, out float3 contactNormal);
                float contactConform = contactHit ? GroundConformance(contactY - input.GroundY, input.ConformScale, input.BodyLength) : 0f;
                gait.GroundNormal = BlendNormal(contactNormal, contactConform);
                float supportY = input.GroundY + (contactY - input.GroundY) * contactConform;
                gait.Planted.y += (supportY - gait.Planted.y) * (1f - MathF.Exp(-dt * GlideFollow));
            }
            // a planted paw the body ran past stays on the floor at the edge of the legs reach and slides there
            // until its swing comes round
            // left in place the leg stretches toward it and the paw lifts off the floor behind the body
            if (!gait.Stepping && reach > 1e-4f)
            {
                float3 away = gait.Planted - input.LimbRoots[i];
                away.y = 0f;
                float far = away.Length;
                if (far > reach)
                {
                    float3 pull = away * ((reach - far) / far);
                    gait.Planted += pull;
                    gait.CurrentPos += pull;
                }
            }
            gait.DistFromHome = FlatDistance(gait.Planted, home);
            gait.Stretch = input.LimbReach[i] > 1e-4f ? float3.Distance(input.LimbRoots[i], gait.Planted) / input.LimbReach[i] : 0f;
            gait.HomeStretch = input.LimbReach[i] > 1e-4f ? float3.Distance(input.LimbRoots[i], home) / input.LimbReach[i] : 0f;
            _wants[i] = !gait.Stepping && (gait.DistFromHome > threshold * 0.65f
                || FlatAngleDeg(PawForward(gait.PlantedRot), input.BodyForward) > MathF.Max(input.StepAngleThresholdDeg, 1f));
        }

        if (input.Grounded)
        {
            if (moving && !_wasMoving)
                _nextGroup = sidestepping && movingRight && _activeMode == QuadGaitMode.Pace ? 1 : 0;
            bool canWalk = _activeMode == QuadGaitMode.Walk && requested == _activeMode;
            bool due = moving ? _sinceLift >= MathF.Min(interval, _liftInterval) : _stepCooldown <= 0f;
            if ((!AnyBusy() || canWalk) && due)
            {
                if (moving)
                {
                    if (_activeMode == QuadGaitMode.Walk)
                    {
                        if (_nextGroup == 0)
                            _walkOrder = lateralWeight >= 0.5f ? (movingRight ? RightStepOrder : LeftStepOrder) : WalkOrder;
                        int pick = _walkOrder[_nextGroup % 4];
                        if (!Limbs[pick].Stepping && PlantedWithout(pick) >= 2)
                        {
                            Lift(pick, desiredRot, in input);
                            _nextGroup = (_nextGroup + 1) % 4;
                            _stepCooldown = interval;
                            _sinceLift = 0f;
                            _liftInterval = interval;
                            _startupSteps = System.Math.Max(0, _startupSteps - 1);
                        }
                    }
                    else
                    {
                        LiftGroup(_nextGroup * 50, lateralWeight, movingRight, desiredRot, in input);
                        _nextGroup = 1 - _nextGroup;
                        _stepCooldown = interval;
                        _sinceLift = 0f;
                        _liftInterval = interval;
                        _startupSteps = System.Math.Max(0, _startupSteps - 1);
                    }
                }
                else
                {
                    int pick = -1;
                    for (int i = 0; i < QuadLimb.Count; i++)
                        if (_wants[i] && PlantedWithout(i) >= 2 && (pick < 0 || Limbs[i].DistFromHome > Limbs[pick].DistFromHome))
                            pick = i;
                    if (pick >= 0)
                    {
                        Lift(pick, desiredRot, in input);
                        _stepCooldown = _swingDuration + 0.1f;
                        _sinceLift = 0f;
                        _liftInterval = _stepCooldown;
                    }
                }
            }
            for (int i = 0; i < QuadLimb.Count; i++)
            {
                if (_liftDelay[i] > 0f)
                {
                    _liftDelay[i] = MathF.Max(_liftDelay[i] - dt, 0f);
                    if (_liftDelay[i] <= 0f && !Limbs[i].Stepping)
                        Lift(i, desiredRot, in input);
                }
                else if (moving && Limbs[i].Stepping && !Limbs[i].ReAimed
                         && float3.Dot(_limbDir[i], Limbs[i].StepDir) < ReAimCos)
                {
                    ReAim(i, desiredRot, in input);
                }
                StepLimb(ref Limbs[i], dt, input.Proxies[i]);
            }
        }
        else
        {
            _stepCooldown = 0f;
            _sinceLift = 1e3f;
            Array.Clear(_liftDelay);
        }
        _wasMoving = moving && input.Grounded;
        _wasGrounded = input.Grounded;
    }

    private void LiftGroup(int group, float lateralWeight, bool movingRight, floatQ desiredRot, in QuadGaitInput input)
    {
        bool anyLeading = false;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (GroupOf(i, _activeMode) == group && IsRight(i) == movingRight)
                anyLeading = true;
        }
        float delay = anyLeading ? lateralWeight * TrailingLiftDelay * _swingDuration : 0f;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (GroupOf(i, _activeMode) != group)
                continue;
            if (delay > 0f && IsRight(i) != movingRight)
                _liftDelay[i] = delay;
            else
                Lift(i, desiredRot, in input);
        }
    }

    private float3 ConstrainLanding(int index, float3 landing, float3 swingTravel, in QuadGaitInput input, float3 right, float avoidance)
    {
        int opposite = index ^ 1;
        float3 girdle = (input.Home[index] + input.Home[opposite]) * 0.5f + swingTravel;
        float track = MathF.Abs(float3.Dot(input.Home[index] - input.Home[opposite], right));
        float side = IsRight(index) ? 1f : -1f;
        float margin = track * MidlineMargin;
        float lateral = float3.Dot(landing - girdle, right) * side;
        if (lateral < margin)
            landing += right * (side * (margin - lateral));

        ref var pair = ref Limbs[opposite];
        if (pair.Init)
        {
            float3 pairPoint = pair.Stepping ? pair.StepTo : pair.Planted;
            float apart = float3.Dot(landing - pairPoint, right) * side;
            float least = track * PairGapRatio;
            if (apart < least)
                landing += right * (side * (least - apart));
        }

        int mate = index ^ 2;
        ref var other = ref Limbs[mate];
        if (other.Init && avoidance > 0f)
        {
            float3 otherPoint = other.Stepping ? other.StepTo : other.Planted;
            float ahead = QuadLimb.IsFront((QuadLimbId)index) ? 1f : -1f;
            float gap = float3.Dot(landing - otherPoint, input.BodyForward) * ahead;
            if (gap < avoidance)
            {
                float toHome = float3.Dot(input.Home[index] - landing, input.BodyForward) * ahead;
                float give = MathF.Min(avoidance - gap, toHome);
                if (give > 0f)
                    landing += input.BodyForward * (give * ahead);
            }
        }
        return landing;
    }

    private static bool IsRight(int index) => (index & 1) == 1;

    private static float3 LimitSideVelocity(float3 velocity, float3 right, float limit)
    {
        float side = float3.Dot(velocity, right);
        return velocity + right * (System.Math.Clamp(side, -limit, limit) - side);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private void Lift(int index, floatQ desiredRot, in QuadGaitInput input)
    {
        ref var gait = ref Limbs[index];
        gait.Stepping = true;
        gait.StepFrom = gait.Planted;
        gait.StepFromRot = gait.PlantedRot;
        gait.ReAimed = false;
        AimSwing(index, desiredRot, in input);
    }

    // one re-target per swing, a landing picked for the old direction drags toward the midline for a whole cycle -xlinka
    private void ReAim(int index, floatQ desiredRot, in QuadGaitInput input)
    {
        ref var gait = ref Limbs[index];
        gait.StepFrom = gait.CurrentPos;
        gait.StepFromRot = gait.CurrentRot;
        gait.ReAimed = true;
        AimSwing(index, desiredRot, in input);
    }

    private void AimSwing(int index, floatQ desiredRot, in QuadGaitInput input)
    {
        ref var gait = ref Limbs[index];
        gait.SwingT = 0f;
        gait.SwingRate = 1f / _swingDuration;
        gait.StepTo = _landing[index];
        gait.StepDir = _limbDir[index].LengthSquared > 1e-8f ? _limbDir[index] : _travelDir;
        bool hit = TryGroundHeight(gait.StepTo.x, gait.StepTo.z, input.GroundY, out float groundY, out float3 normal);
        float conform = hit ? GroundConformance(groundY - input.GroundY, input.ConformScale, input.BodyLength) : 0f;
        gait.StepTo.y = input.GroundY + (groundY - input.GroundY) * conform;
        gait.GroundNormal = BlendNormal(normal, conform);
        gait.StepToRot = desiredRot;
        gait.StepArc = StrideMotion.Height(gait.StepFrom, gait.StepTo, _swingHeight);
        if (_leadClamped[index])
            ReachClampBites++;
    }

    // horizontal plant reach from the point under the root, off the legs straight length and root height over the
    // ground plane
    // negative when the rig gave no reach to test against
    private static float HorizontalReach(int index, in QuadGaitInput input)
    {
        float reach = input.LimbReach[index];
        if (reach <= 1e-4f)
            return -1f;
        // the leg reaches the paw bone, which stands its pad over the floor. measured to the floor a hoof with a
        // real pad had no reach left at all, the clamp came on all at once and threw a planted hoof 30 cm -xlinka
        float clearance = input.PawClearance != null ? input.PawClearance[index] : 0f;
        float height = input.LimbRoots[index].y - input.GroundY - clearance;
        return MathF.Sqrt(MathF.Max(reach * reach - height * height, 0f));
    }
    // busy = swinging or waiting out its lift delay. a waiting paw counts as busy or the scheduler starts a third
    // step on top of it
    private bool IsBusy(int index) => Limbs[index].Stepping || _liftDelay[index] > 0f;

    private bool AnyBusy()
    {
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (IsBusy(i))
                return true;
        }
        return false;
    }

    // group = phase offset in hundredths, limbs sharing one lift together. int so two groups compare with ==
    private static int GroupOf(int index, QuadGaitMode mode)
        => (int)MathF.Round(PhaseOffsets[(int)mode][index] * 100f);

    // only breaks lift ties between groups, gates nothing. turn term orders the groups when spinning in place
    private void AdvancePhase(in QuadGaitInput input, float dt)
    {
        float3 bodyXZ = new float3(input.BodyCentre.x, 0f, input.BodyCentre.z);
        if (!_hasPrev)
        {
            _prevBodyXZ = bodyXZ;
            _prevForward = input.BodyForward;
            _hasPrev = true;
            return;
        }

        float3 delta = bodyXZ - _prevBodyXZ;
        _prevBodyXZ = bodyXZ;

        float3 instant = delta / dt;
        if (instant.Length > input.MaxStepVelocity)
            instant = instant.Normalized * input.MaxStepVelocity;
        _instantVel = instant;
        float k = 1f - MathF.Exp(-dt * GaitVelocitySmoothing);
        _smoothedVel = float3.Lerp(_smoothedVel, instant, k);

        float yawDelta = MathF.Abs(SignedFlatAngle(_prevForward, input.BodyForward));
        _prevForward = input.BodyForward;

        float stride = MathF.Max(input.StrideLength, 0.05f);
        float travel = _smoothedVel.Length * dt + yawDelta * MathF.Max(input.BodyLength, 0.1f) * 0.5f;

        // cap the per-frame advance, a teleport or frame spike would skip a whole cycle and scramble which group leads
        float advance = MathF.Min(travel / stride, 0.25f);
        Phase = Frac(Phase + advance);
    }

    private int PlantedWithout(int lifting)
    {
        int planted = 0;
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            if (i == lifting)
                continue;
            if (Limbs[i].Init && !IsBusy(i))
                planted++;
        }
        return planted;
    }

    private static void StepLimb(ref QuadLimbGait gait, float dt, Slot? proxy)
    {
        if (gait.Stepping)
        {
            gait.SwingT = MathF.Min(gait.SwingT + dt * gait.SwingRate, 1f);
            float t = gait.SwingT;

            if (t >= 1f)
            {
                gait.Planted = gait.StepTo;
                gait.PlantedRot = gait.StepToRot;
                gait.Stepping = false;
                gait.StepLift = 0f;
                gait.CurrentPos = gait.Planted;
                gait.CurrentRot = gait.PlantedRot;
                WriteProxy(proxy, gait.Planted);
                return;
            }

            float ease = StrideMotion.Ease(t);
            float3 pos = float3.Lerp(gait.StepFrom, gait.StepTo, ease);
            float liftArc = StrideMotion.Lift(t);
            pos.y += liftArc * gait.StepArc;

            floatQ rot = floatQ.Slerp(gait.StepFromRot, gait.StepToRot, ease).Normalized;
            float3 dipAxis = float3.Cross(PawForward(rot), float3.Up);
            if (dipAxis.LengthSquared > 1e-8f)
                rot = (floatQ.AxisAngleRad(dipAxis.Normalized, -SwingToeDip * liftArc) * rot).Normalized;

            gait.StepLift = liftArc;
            gait.CurrentPos = pos;
            gait.CurrentRot = rot;
            WriteProxy(proxy, pos);
            return;
        }


        gait.StepLift = 0f;
        gait.CurrentPos = gait.Planted;
        gait.CurrentRot = gait.PlantedRot;
        WriteProxy(proxy, gait.Planted);
    }

    // airborne = no arcs, the paw eases toward its landing and planted follows so stepping resumes on touch-down from
    // where the paw is, no snap
    private static void GlideLimb(ref QuadLimbGait gait, float3 landing, floatQ desiredRot, float k, Slot? proxy)
    {
        if (!gait.Init)
        {
            gait.Planted = landing;
            gait.PlantedRot = desiredRot;
            gait.Init = true;
        }
        else
        {
            if (gait.Stepping)
            {
                gait.Planted = gait.CurrentPos;
                gait.Stepping = false;
            }
            gait.Planted = float3.Lerp(gait.Planted, landing, k);
            gait.PlantedRot = floatQ.Slerp(gait.PlantedRot, desiredRot, k).Normalized;
        }
        WriteProxy(proxy, gait.Planted);
    }

    // CHASSIS QUERIES

    // Planted not CurrentPos, CurrentPos carries the swing arc and would lift the body on every paw lift -xlinka
    public bool TryGirdleGroundHeight(bool front, out float height)
    {
        var a = front ? QuadLimbId.FrontLeft : QuadLimbId.RearLeft;
        var b = front ? QuadLimbId.FrontRight : QuadLimbId.RearRight;
        ref var la = ref Limbs[(int)a];
        ref var lb = ref Limbs[(int)b];
        if (!la.Init || !lb.Init)
        {
            height = 0f;
            return false;
        }
        height = (la.Planted.y + lb.Planted.y) * 0.5f;
        return true;
    }

    public float GirdleRoll(bool front, float trackWidth)
    {
        if (trackWidth < 1e-4f)
            return 0f;
        var left = front ? QuadLimbId.FrontLeft : QuadLimbId.RearLeft;
        var right = front ? QuadLimbId.FrontRight : QuadLimbId.RearRight;
        if (!Limbs[(int)left].Init || !Limbs[(int)right].Init)
            return 0f;
        float dY = Limbs[(int)left].Planted.y - Limbs[(int)right].Planted.y;
        return MathF.Asin(System.Math.Clamp(dY / trackWidth, -1f, 1f));
    }

    // HELPERS

    private bool TryGroundHeight(float x, float z, float fallbackY, out float height, out float3 normal)
    {
        height = fallbackY;
        normal = float3.Up;
        if (_world == null || _userSlot == null || _userSlot.IsDestroyed)
            return false;

        _rayExclude.Clear();
        _rayExclude.Add(_userSlot);

        var origin = new float3(x, fallbackY + GroundProbeUp, z);
        var hit = Upright != null
            ? Upright.Raycast(_world, origin, new float3(0f, -1f, 0f), _rayExclude, GroundProbeUp + GroundProbeDown)
            : _world.Physics.Raycast(origin, new float3(0f, -1f, 0f), _rayExclude, GroundProbeUp + GroundProbeDown);
        if (!hit.HasValue)
            return false;

        normal = hit.Value.Normal;
        height = hit.Value.Point.y;
        return true;
    }

    // asymmetric on purpose, a floor ABOVE the root plane always conforms, uphill or a step, only a floor falling
    // away fades out, ledge or jump
    // the fade completes inside the probe reach so a probe MISS lands at zero blend and hit/miss flicker changes nothing
    private static float GroundConformance(float deltaY, float scale, float bodyLength)
    {
        if (deltaY >= 0f)
            return 1f;
        float range = MathF.Max(0.35f, bodyLength * 0.3f) * MathF.Max(scale, 0.01f);
        float t = -deltaY / range;
        if (t <= 0.5f)
            return 1f;
        if (t >= 1f)
            return 0f;
        float s = (t - 0.5f) * 2f;
        return 1f - s * s * (3f - 2f * s);
    }

    private static float3 BlendNormal(float3 hitNormal, float conform)
    {
        float3 n = hitNormal * conform + float3.Up * (1f - conform);
        return n.LengthSquared > 1e-8f ? n.Normalized : float3.Up;
    }

    private static floatQ BuildPawRotation(float3 forward)
    {
        forward = FlattenDir(forward);
        floatQ q1 = FabrikSolver.FromToRotation(float3.Backward, forward, float3.Up);
        float3 curUp = q1 * float3.Up;
        float3 upProj = float3.Up - forward * float3.Dot(float3.Up, forward);
        if (upProj.LengthSquared < 1e-6f)
            return q1.Normalized;
        floatQ q2 = FabrikSolver.FromToRotation(curUp, upProj.Normalized);
        return (q2 * q1).Normalized;
    }

    private static float3 PawForward(floatQ rotation) => FlattenDir(rotation * float3.Backward);

    private static float FlatDistance(float3 a, float3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static float FlatAngleDeg(float3 a, float3 b)
        => MathF.Acos(System.Math.Clamp(float3.Dot(FlattenDir(a), FlattenDir(b)), -1f, 1f)) * (180f / MathF.PI);

    private static float SignedFlatAngle(float3 from, float3 to)
    {
        from = FlattenDir(from);
        to = FlattenDir(to);
        float angle = MathF.Acos(System.Math.Clamp(float3.Dot(from, to), -1f, 1f));
        return float3.Dot(float3.Cross(from, to), float3.Up) < 0f ? -angle : angle;
    }

    private static float3 FlattenDir(float3 v)
    {
        v.y = 0f;
        return v.LengthSquared > 1e-8f ? v.Normalized : float3.Backward;
    }

    private static float Frac(float v)
    {
        v -= MathF.Floor(v);
        return v < 0f ? v + 1f : v;
    }

    private static void WriteProxy(Slot? proxy, float3 worldPos)
    {
        if (proxy == null || proxy.IsDestroyed)
            return;
        // driven field silently refuses a plain write at BeginModification, cheers
        // gait never reads the proxy back so skipping loses nothing
        if (proxy.LocalPosition.IsDriven)
            return;
        var parent = proxy.Parent;
        var local = parent != null ? parent.GlobalPointToLocal(worldPos) : worldPos;
        if ((proxy.LocalPosition.Value - local).LengthSquared > 1e-10f)
            proxy.LocalPosition.SetValueSilently(local, change: true);
    }

    // a resize not a walk, every point keeps its place against the root and no paw sees a step -xlinka
    public void Resize(in float3 fromRoot, in float3 toRoot, float ratio)
    {
        for (int i = 0; i < QuadLimb.Count; i++)
        {
            _limbVel[i] *= ratio;
            ref var limb = ref Limbs[i];
            if (!limb.Init)
                continue;
            limb.Planted = toRoot + (limb.Planted - fromRoot) * ratio;
            limb.StepFrom = toRoot + (limb.StepFrom - fromRoot) * ratio;
            limb.StepTo = toRoot + (limb.StepTo - fromRoot) * ratio;
            limb.CurrentPos = toRoot + (limb.CurrentPos - fromRoot) * ratio;
            limb.StepArc *= ratio;
        }
        _prevBodyXZ = new float3(toRoot.x, 0f, toRoot.z) + (_prevBodyXZ - new float3(fromRoot.x, 0f, fromRoot.z)) * ratio;
        _smoothedVel *= ratio;
        _instantVel *= ratio;
        _swingHeight *= ratio;
    }

    public void Reset()
    {
        Phase = 0f;
        _hasPrev = false;
        _wasGrounded = true;
        _smoothedVel = float3.Zero;
        _instantVel = float3.Zero;
        _stepCooldown = 0f;
        _sinceLift = 1e3f;
        _liftInterval = 0f;
        _nextGroup = 0;
        _wasMoving = false;
        _startupSteps = 0;
        _walkOrder = WalkOrder;
        _travelDir = float3.Backward;
        ReachClampBites = 0;
        Array.Clear(_liftDelay);
        Array.Clear(_leadClamped);
        Array.Clear(_limbVel);
        Array.Clear(_limbDir);
        for (int i = 0; i < QuadLimb.Count; i++)
            Limbs[i] = default;
    }
}
