// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components;
using Lumora.Core.Components.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Assets.Interop.Unity;

// unsupported particle modules must appear in the import report - xlinka
internal static class UnityWorldParticles
{
    private const int SphereShape = 0, SphereShellShape = 1, HemisphereShape = 2, HemisphereShellShape = 3, ConeShape = 4, BoxShape = 5,
        ConeShellShape = 7, ConeVolumeShape = 8, ConeVolumeShellShape = 9, CircleShape = 10, CircleEdgeShape = 11, EdgeShape = 12,
        BoxShellShape = 15, BoxEdgeShape = 16, DonutShape = 17, RectangleShape = 18;
    private const float Gravity = 9.81f;
    private const float Degrees = 180f / MathF.PI;

    // the modules ours have nothing for, by the name the left out list counts them under
    private static readonly (string Module, string Name)[] Unfollowed =
    {
        ("InheritVelocityModule", "Particle inherit velocity"),
        ("ClampVelocityModule", "Particle velocity limits"),
        ("SubModule", "Particle sub emitters"),
        ("LightsModule", "Particle lights"),
        ("TriggerModule", "Particle triggers"),
        ("ExternalForcesModule", "Particle force field links"),
        ("CustomDataModule", "Particle custom data"),
        ("ColorBySpeedModule", "Particle colour by speed"),
        ("SizeBySpeedModule", "Particle size by speed"),
        ("RotationBySpeedModule", "Particle turn by speed"),
        ("LifetimeByEmitterSpeedModule", "Particle lifetime by emitter speed"),
    };

    public static ParticleSystem Add(UnityWorldNode node, UnityDocument d, Slot slot, UnityWorldParticleLook.Sources sources, UnityWorldStats stats)
    {
        var system = slot.AttachComponent<ParticleSystem>();
        var initial = d["InitialModule"];
        var emission = d["EmissionModule"];
        bool emits = On(emission);
        bool looping = (d["looping"]?.Int(1) ?? 1) != 0;
        // the file can run a system faster or slower than time, ours runs at time, so its times and speeds carry it
        float pace = System.Math.Clamp(d["simulationSpeed"]?.Float(1f) ?? 1f, 0.01f, 100f);
        int fileMax = initial?["maxNumParticles"]?.Int(1000) ?? 1000;
        system.MaxParticles.Value = System.Math.Clamp(fileMax, 1, ParticleSystem.MaxParticlesPerSystem);
        bool worldSpace = (d["moveWithTransform"]?.Int() ?? 0) == 1;
        var frame = FrameOf(node, d["scalingMode"]?.Int() ?? 0, worldSpace);
        system.Gravity.Value = -Gravity * Range(initial?["gravityModifier"]).Mid * pace * pace * frame.Gravity;
        system.Space.Value = worldSpace ? Lumora.Simulation.Particles.ParticleSpace.World : Lumora.Simulation.Particles.ParticleSpace.System;
        // a script turns the emission module on and off through the same switch as play and stop, so its rate is
        // carried even while the file has it off -xlinka
        system.Emitting.Value = (d["playOnAwake"]?.Int(1) ?? 1) != 0 && emits;
        // the look comes from the initializers and the over-life modules below, the system's own shaping stays out
        system.StartSize.Value = 1f;
        system.EndSize.Value = 1f;
        system.StartColor.Value = colorHDR.White;
        system.EndColor.Value = colorHDR.White;
        system.EmissionStrength.Value = 1f;
        system.EmissionRate.Value = 0f;

        var lifetime = Scaled(Range(initial?["startLifetime"], 5f), 1f / pace);
        Lifetime(slot, system, lifetime);
        Speed(slot, system, Scaled(Range(initial?["startSpeed"], 5f), pace * frame.SpeedAlong(d["ShapeModule"])));
        if ((initial?["size3D"]?.Int() ?? 0) != 0)
            Size3D(slot, system, Range(initial?["startSize"], 1f), Range(initial?["startSizeY"], 1f), Range(initial?["startSizeZ"], 1f), frame.Size);
        else
            Size(slot, system, Scaled(Range(initial?["startSize"], 1f), frame.Size));
        StartColor(slot, system, initial?["startColor"]);
        bool tumbles = Turn(slot, system, initial, d["RotationModule"], pace);

        var emitter = Shape(slot, system, d["ShapeModule"], stats, frame.Shape);
        float rate = emission != null ? Range(emission["rateOverTime"], 10f).Mid * pace : 0f;
        float fileLength = MathF.Max(0.01f, d["lengthInSec"]?.Float(5f) ?? 5f);
        float length = fileLength / pace;
        var (startBurst, loopBursts) = Bursts(emission, fileLength);
        if (looping)
        {
            // a loop's bursts come again every loop, ours spreads them over the loop as a rate on top of the first ones
            emitter.Rate.Value = MathF.Max(0f, rate + loopBursts / length);
            emitter.StartBurst.Value = startBurst;
            // the file fills the air before anyone looks, ours fills it at once
            if ((d["prewarm"]?.Int() ?? 0) != 0)
                emitter.StartBurst.Value += (int)MathF.Min(system.MaxParticles.Value, rate * lifetime.Mid);
        }
        else
        {
            // one go of the system's length, its rate and bursts spent at the start
            emitter.Rate.Value = 0f;
            emitter.StartBurst.Value = loopBursts + (int)MathF.Min(system.MaxParticles.Value, rate * length);
        }
        if (fileMax > ParticleSystem.MaxParticlesPerSystem)
            Count(stats, "Particle systems past the crash guard");

        SizeOverLife(slot, system, d["SizeModule"]);
        ColorOverLife(slot, system, d["ColorModule"]);
        Force(slot, system, d["ForceModule"], pace * pace, frame.Motion);
        Velocity(slot, system, d["VelocityModule"], stats, pace, frame.Motion);
        bool still = Range(initial?["startSpeed"], 5f).Max == 0f && system.Gravity.Value == 0f && !On(d["VelocityModule"]) && !On(d["ForceModule"]);
        Noise(slot, system, d["NoiseModule"], pace, frame.Motion, still);
        Collision(slot, system, d["CollisionModule"], stats);
        var sheet = Sheet(slot, system, d["UVModule"], pace);

        foreach (var (module, name) in Unfollowed)
            if (On(d[module]))
                Count(stats, name);
        if ((d["startDelay"] is { } delay) && Range(delay).Max > 0f)
            Count(stats, "Particle start delays");
        // ours emits by time only, a trail of puffs behind something moving has nothing to follow
        if (Range(emission?["rateOverDistance"]).Max > 0f)
            Count(stats, "Particle emission by distance moved");

        UnityDocument? renderer = null;
        if (node.Components != null)
            foreach (var c in node.Components)
                if (c.ClassId == UnityWorldScriptedParts.ParticleRendererClass)
                    renderer = c;
        UnityWorldParticleLook.Renderer(renderer, slot, system, sheet, tumbles, frame.WorldSize, sources, stats);
        UnityWorldParticleLook.Trails(d, renderer, slot, system, lifetime.Mid, sources, stats);
        return system;
    }

    // ---------------------------------------------------------------- the scaling mode

    // WorldSize uses metres while Motion compensates each slot axis
    // Size Shape and Gravity preserve their separate scaling modes - xlinka
    internal readonly record struct Frame(bool WorldSize, float Size, float3 Motion, float Shape, float Gravity)
    {
        public static readonly Frame Hierarchy = new(false, 1f, float3.One, 1f, 1f);

        // a shape sending along its own forward speeds up or slows down like that axis, a ball sends every way
        public float SpeedAlong(UnityNode? shape)
        {
            if (Motion.Equals(float3.One))
                return 1f;
            int type = shape?["type"]?.Int() ?? SphereShape;
            if (!On(shape) || type is SphereShape or SphereShellShape)
                return (Motion.x + Motion.y + Motion.z) / 3f;
            var turn = Euler(Vector(shape?["m_Rotation"], float3.Zero));
            var forward = turn * float3.Forward;
            return (Motion * new float3(MathF.Abs(forward.x), MathF.Abs(forward.y), MathF.Abs(forward.z))).Length;
        }
    }

    internal static Frame FrameOf(UnityWorldNode node, int scaling, bool worldSpace)
    {
        var global = node.Global;
        var lossy = new float3(global.MultiplyVector(float3.Right).Length, global.MultiplyVector(float3.Up).Length, global.MultiplyVector(float3.Forward).Length);
        var want = scaling switch
        {
            1 => new float3(MathF.Abs(node.Scale.x), MathF.Abs(node.Scale.y), MathF.Abs(node.Scale.z)),
            2 => float3.One,
            _ => lossy,
        };
        float top = MathF.Max(MaxOf(want), MaxOf(lossy));
        if (scaling == 0 || MaxOf(want - lossy) <= 0.01f * top || MathF.Min(lossy.x, MathF.Min(lossy.y, lossy.z)) < 1e-6f)
            return Frame.Hierarchy;
        float size = (want.x + want.y + want.z) / 3f;
        float shape = scaling == 1 ? (want.x / lossy.x + want.y / lossy.y + want.z / lossy.z) / 3f : 1f;
        if (worldSpace)
        {
            // the world frame is the slot's own scale made even, its units are that many metres
            float even = MathF.Cbrt(lossy.x * lossy.y * lossy.z);
            return new Frame(true, size, new float3(size / even), shape, 1f / even);
        }
        // gravity pulls along world up, which the slot's scale stretches by how long up is in its own units
        var up = global.Inverse.MultiplyVector(float3.Up);
        return new Frame(true, size, want / lossy, shape, float.IsFinite(up.Length) ? up.Length : 1f);
    }

    // ---------------------------------------------------------------- the main module

    private static void Lifetime(Slot slot, ParticleSystem system, (float Min, float Max, float Mid) range)
    {
        var life = slot.AttachComponent<ParticleLifetimeRangeInitializer>();
        life.System.Target = system;
        life.MinLifetime.Value = MathF.Max(0.01f, range.Min);
        life.MaxLifetime.Value = MathF.Max(0.01f, range.Max);
        system.Lifetime.Value = MathF.Max(0.01f, range.Mid);
        system.LifetimeVariance.Value = 0f;
    }

    private static void Speed(Slot slot, ParticleSystem system, (float Min, float Max, float Mid) range)
    {
        var speed = slot.AttachComponent<ParticleSpeedRangeInitializer>();
        speed.System.Target = system;
        speed.MinSpeed.Value = range.Min;
        speed.MaxSpeed.Value = range.Max;
        system.InitialSpeed.Value = range.Mid;
        system.SpeedVariance.Value = 0f;
    }

    private static void Size(Slot slot, ParticleSystem system, (float Min, float Max, float Mid) range)
    {
        var size = slot.AttachComponent<ParticleUniformSizeRangeInitializer>();
        size.System.Target = system;
        size.MinSize.Value = MathF.Max(0.0001f, range.Min);
        size.MaxSize.Value = MathF.Max(0.0001f, range.Max);
    }

    // width, height and depth of their own, one draw between the least and the most so a particle keeps its shape.
    // a rain streak is a hair wide and metres tall
    private static void Size3D(Slot slot, ParticleSystem system, (float Min, float Max, float Mid) x, (float Min, float Max, float Mid) y,
        (float Min, float Max, float Mid) z, float by)
    {
        var size = slot.AttachComponent<ParticleSizeRangeInitializer>();
        size.System.Target = system;
        size.MinSize.Value = new float3(MathF.Max(0.0001f, x.Min * by), MathF.Max(0.0001f, y.Min * by), MathF.Max(0.0001f, z.Min * by));
        size.MaxSize.Value = new float3(MathF.Max(0.0001f, x.Max * by), MathF.Max(0.0001f, y.Max * by), MathF.Max(0.0001f, z.Max * by));
        size.Uniform.Value = true;
    }

    // the start turn and the turn over the life. a roll alone stays a roll, a turn about the other axes too makes
    // the particle tumble, true when it does. the file's radians in degrees, its handedness mirrored across x
    private static bool Turn(Slot slot, ParticleSystem system, UnityNode? initial, UnityNode? spin, float pace)
    {
        bool threeD = (initial?["rotation3D"]?.Int() ?? 0) != 0;
        var rx = threeD ? Range(initial?["startRotationX"]) : default;
        var ry = threeD ? Range(initial?["startRotationY"]) : default;
        var rz = Range(initial?["startRotation"]);
        bool separate = On(spin) && (spin?["separateAxes"]?.Int() ?? 0) != 0;
        var sx = separate ? Range(spin?["x"]) : default;
        var sy = separate ? Range(spin?["y"]) : default;
        var sz = On(spin) ? Range(spin?["curve"]) : default;
        bool tumbles = rx.Min != 0f || rx.Max != 0f || ry.Min != 0f || ry.Max != 0f || sx.Min != 0f || sx.Max != 0f || sy.Min != 0f || sy.Max != 0f;
        if (tumbles)
        {
            var turn = slot.AttachComponent<ParticleRotation3DRangeInitializer>();
            turn.System.Target = system;
            turn.MinEulerAngles.Value = new float3(rx.Min, -ry.Max, -rz.Max) * Degrees;
            turn.MaxEulerAngles.Value = new float3(rx.Max, -ry.Min, -rz.Min) * Degrees;
            if (On(spin))
            {
                var spinning = slot.AttachComponent<ParticleAngularVelocity3DRangeInitializer>();
                spinning.System.Target = system;
                spinning.MinAngularVelocity.Value = new float3(sx.Min, -sy.Max, -sz.Max) * Degrees * pace;
                spinning.MaxAngularVelocity.Value = new float3(sx.Max, -sy.Min, -sz.Min) * Degrees * pace;
            }
            return true;
        }
        if (rz.Min != 0f || rz.Max != 0f)
        {
            var roll = slot.AttachComponent<ParticleRotationRangeInitializer>();
            roll.System.Target = system;
            roll.MinRoll.Value = rz.Min * Degrees;
            roll.MaxRoll.Value = rz.Max * Degrees;
        }
        // the file's turn over the life is radians a second
        if (On(spin))
        {
            var rolling = slot.AttachComponent<ParticleAngularVelocityRangeInitializer>();
            rolling.System.Target = system;
            rolling.MinAngularVelocity.Value = sz.Min * Degrees * pace;
            rolling.MaxAngularVelocity.Value = sz.Max * Degrees * pace;
        }
        return false;
    }

    private static void StartColor(Slot slot, ParticleSystem system, UnityNode? gradient)
    {
        int state = gradient?["minMaxState"]?.Int() ?? 0;
        colorHDR lo, hi;
        switch (state)
        {
            case 1:
            case 4:
                lo = hi = Sample(gradient?["maxGradient"], 0f);
                break;
            case 2:
                lo = Colour(gradient?["minColor"]);
                hi = Colour(gradient?["maxColor"]);
                break;
            case 3:
                lo = Sample(gradient?["minGradient"], 0f);
                hi = Sample(gradient?["maxGradient"], 0f);
                break;
            default:
                lo = hi = Colour(gradient?["maxColor"]);
                break;
        }
        if (lo.Equals(hi))
        {
            var one = slot.AttachComponent<ParticleColorInitializer>();
            one.System.Target = system;
            one.Color.Value = hi;
            return;
        }
        var two = slot.AttachComponent<ParticleColorRangeInitializer>();
        two.System.Target = system;
        two.MinColor.Value = lo;
        two.MaxColor.Value = hi;
    }

    // ---------------------------------------------------------------- shape and emission

    // emitter shapes point along +Z so turn the emitter slot onto that axis
    // apply the shape pose before its relative size - xlinka
    private static ParticleEmitterBase Shape(Slot slot, ParticleSystem system, UnityNode? shape, UnityWorldStats stats, float by)
    {
        var holder = slot.AddSlot("Shape");
        bool on = On(shape);
        int type = shape?["type"]?.Int() ?? SphereShape;
        float radius = MathF.Max(0f, shape?["radius"]?["value"]?.Float(1f) ?? shape?["radius"]?.Float(1f) ?? 1f) * by;
        float angle = shape?["angle"]?.Float(25f) ?? 25f;
        bool shell = (shape?["radiusThickness"]?.Float(1f) ?? 1f) <= 0f;
        var scale = Vector(shape?["m_Scale"], float3.One);
        var turn = Euler(Vector(shape?["m_Rotation"], float3.Zero));
        if (on)
        {
            holder.LocalPosition.Value = Mirror(Vector(shape?["m_Position"], float3.Zero)) * by;
            holder.LocalRotation.Value = new floatQ(turn.x, -turn.y, -turn.z, turn.w) * floatQ.AxisAngle(float3.Right, MathF.PI * 0.5f);
        }
        else
        {
            holder.LocalRotation.Value = floatQ.AxisAngle(float3.Right, MathF.PI * 0.5f);
        }
        ParticleEmitterBase emitter;
        if (!on)
        {
            emitter = holder.AttachComponent<PointEmitter>();
        }
        else
        {
            switch (type)
            {
                case SphereShape:
                case SphereShellShape:
                    {
                        var sphere = holder.AttachComponent<SphereEmitter>();
                        sphere.Radius.Value = radius * MaxOf(scale);
                        sphere.FromShell.Value = shell || type == SphereShellShape;
                        emitter = sphere;
                        break;
                    }
                case ConeShape:
                case ConeShellShape:
                case ConeVolumeShape:
                case ConeVolumeShellShape:
                case HemisphereShape:
                case HemisphereShellShape:
                    {
                        // a hemisphere is the widest cone ours sends, from a disc its size
                        var cone = holder.AttachComponent<ConeEmitter>();
                        cone.Radius.Value = radius * MathF.Max(MathF.Abs(scale.x), MathF.Abs(scale.y));
                        cone.Angle.Value = type is HemisphereShape or HemisphereShellShape ? 89.9f : System.Math.Clamp(angle, 0f, 89.9f);
                        emitter = cone;
                        if (type is ConeVolumeShape or ConeVolumeShellShape or HemisphereShape or HemisphereShellShape)
                            Count(stats, "Particle shapes approximated");
                        break;
                    }
                case BoxShape:
                case BoxShellShape:
                case BoxEdgeShape:
                case RectangleShape:
                    {
                        // the box's z is the slot's up once turned
                        var box = holder.AttachComponent<BoxEmitter>();
                        box.Size.Value = new float3(MathF.Abs(scale.x), MathF.Abs(type == RectangleShape ? 0f : scale.z), MathF.Abs(scale.y)) * by;
                        box.FromShell.Value = type is BoxShellShape or BoxEdgeShape;
                        box.Direction.Value = float3.Up;
                        emitter = box;
                        break;
                    }
                case CircleShape:
                case CircleEdgeShape:
                case DonutShape:
                    {
                        var circle = holder.AttachComponent<CircleEmitter>();
                        circle.Radius.Value = radius;
                        circle.Scale.Value = new float2(MathF.Abs(scale.x), MathF.Abs(scale.y));
                        circle.FromShell.Value = shell || type == CircleEdgeShape;
                        emitter = circle;
                        if (type == DonutShape)
                            Count(stats, "Particle shapes approximated");
                        break;
                    }
                case EdgeShape:
                    {
                        var line = holder.AttachComponent<LineEmitter>();
                        line.StartPoint.Value = new float3(-radius * MathF.Abs(scale.x), 0f, 0f);
                        line.EndPoint.Value = new float3(radius * MathF.Abs(scale.x), 0f, 0f);
                        emitter = line;
                        break;
                    }
                default:
                    // meshes, sprites and pictures to send from, ours sends from the middle
                    emitter = holder.AttachComponent<PointEmitter>();
                    Count(stats, "Particle mesh and picture shapes");
                    break;
            }
        }
        emitter.System.Target = system;
        emitter.DirectionRandomness.Value = System.Math.Clamp(shape?["randomDirectionAmount"]?.Float() ?? 0f, 0f, 1f);
        return emitter;
    }

    // the bursts at the very start, and every burst of one loop, each one's repeats that fit the loop
    private static (int Start, int Loop) Bursts(UnityNode? emission, float length)
    {
        int start = 0, loop = 0;
        if (emission?["m_Bursts"] is not UnitySeq bursts)
            return (0, 0);
        foreach (var burst in bursts.Items)
        {
            float time = MathF.Max(0f, burst["time"]?.Float() ?? 0f);
            if (time > length)
                continue;
            float count = MathF.Max(0f, Range(burst["countCurve"], burst["maxCount"]?.Float() ?? 0f).Mid)
                * System.Math.Clamp(burst["probability"]?.Float(1f) ?? 1f, 0f, 1f);
            int cycles = burst["cycleCount"]?.Int(1) ?? 1;
            float interval = burst["repeatInterval"]?.Float(0.01f) ?? 0.01f;
            int fit = interval > 0.0001f ? (int)((length - time) / interval) + 1 : 1;
            int times = cycles <= 0 ? fit : System.Math.Min(cycles, fit);
            loop += (int)(count * times);
            if (time <= 0.0001f)
                start += (int)count;
        }
        return (start, loop);
    }

    // ---------------------------------------------------------------- over the life

    private static void SizeOverLife(Slot slot, ParticleSystem system, UnityNode? module)
    {
        var curve = slot.AttachComponent<ParticleSizeCurve>();
        curve.System.Target = system;
        if (!On(module))
        {
            curve.Times.Add(0f);
            curve.Values.Add(1f);
            curve.Times.Add(1f);
            curve.Values.Add(1f);
            return;
        }
        Keys(module?["curve"], curve.Times, curve.Values);
    }

    private static void ColorOverLife(Slot slot, ParticleSystem system, UnityNode? module)
    {
        var gradient = slot.AttachComponent<ParticleColorGradient>();
        gradient.System.Target = system;
        foreach (var (time, colour) in Gradient(On(module) ? module?["gradient"] : null))
        {
            gradient.Times.Add(time);
            gradient.Colors.Add(colour);
        }
    }

    // a colour over something as stops, whichever way the file keeps it: one gradient, a colour, or a pick between two
    internal static List<(float Time, colorHDR Colour)> Gradient(UnityNode? source)
    {
        int state = source?["minMaxState"]?.Int() ?? 0;
        return state switch
        {
            1 or 3 or 4 => Stops(source?["maxGradient"]),
            _ when source != null => new List<(float, colorHDR)> { (0f, Colour(source["maxColor"])), (1f, Colour(source["maxColor"])) },
            _ => new List<(float, colorHDR)> { (0f, colorHDR.White), (1f, colorHDR.White) },
        };
    }

    private static void Force(Slot slot, ParticleSystem system, UnityNode? module, float pace, float3 motion)
    {
        if (!On(module))
            return;
        var force = slot.AttachComponent<ParticleForce>();
        force.System.Target = system;
        force.Force.Value = Mirror(new float3(Range(module?["x"]).Mid, Range(module?["y"]).Mid, Range(module?["z"]).Mid)) * motion * pace;
    }

    // a steady drift over the whole life moves a particle the same as starting with it, so it starts with it
    private static void Velocity(Slot slot, ParticleSystem system, UnityNode? module, UnityWorldStats stats, float pace, float3 motion)
    {
        if (!On(module))
            return;
        var drift = Mirror(new float3(Range(module?["x"]).Mid, Range(module?["y"]).Mid, Range(module?["z"]).Mid)) * motion * pace;
        if (drift.LengthSquared > 1e-8f)
        {
            var add = slot.AttachComponent<ParticleVelocityInitializer>();
            add.System.Target = system;
            add.Velocity.Value = drift;
        }
        if (Range(module?["orbitalX"]).Max != 0f || Range(module?["orbitalY"]).Max != 0f || Range(module?["orbitalZ"]).Max != 0f)
            Count(stats, "Particle orbits");
    }

    // the file's noise wanders a particle about without speeding it up for good. one that would stand still moves
    // with the noise alone, one already moving is bent by it and keeps its speed
    private static void Noise(Slot slot, ParticleSystem system, UnityNode? module, float pace, float3 motion, bool still)
    {
        if (!On(module))
            return;
        var noise = slot.AttachComponent<ParticleNoiseTurbulence>();
        noise.System.Target = system;
        var strength = new float3(Range(module?["strength"], 1f).Mid, Range(module?["strengthY"], 1f).Mid, Range(module?["strengthZ"], 1f).Mid);
        if ((module?["separateAxes"]?.Int() ?? 0) == 0)
            strength = new float3(strength.x);
        noise.Strength.Value = (strength * motion).Length / MathF.Sqrt(3f) * pace * MathF.Max(0f, Range(module?["positionAmount"], 1f).Mid);
        noise.Frequency.Value = MathF.Max(0.0001f, module?["frequency"]?.Float(0.5f) ?? 0.5f);
        noise.Octaves.Value = System.Math.Clamp(module?["octaves"]?.Int(1) ?? 1, 1, 4);
        noise.Evolution.Value = MathF.Abs(Range(module?["scrollSpeed"]).Mid) * pace;
        noise.Mode.Value = still ? ForceApply.SetVelocity : ForceApply.Bend;
    }

    // world collisions bounce or wear the particle down, planes the file lists stay out
    private static void Collision(Slot slot, ParticleSystem system, UnityNode? module, UnityWorldStats stats)
    {
        if (!On(module))
            return;
        if ((module?["type"]?.Int() ?? 0) != 1)
        {
            Count(stats, "Particle collision planes");
            return;
        }
        var hit = slot.AttachComponent<ParticleWorldCollision>();
        hit.System.Target = system;
        hit.Bounce.Value = System.Math.Clamp(Range(module?["m_Bounce"], 1f).Mid, 0f, 1f);
        hit.LifetimeLoss.Value = System.Math.Clamp(Range(module?["m_EnergyLossOnCollision"]).Mid, 0f, 1f);
    }

    // the texture sheet: the whole grid or one row, played over the life or at a rate, or a still tile per particle
    private static ParticleFlipbook? Sheet(Slot slot, ParticleSystem system, UnityNode? module, float pace)
    {
        if (!On(module) || (module?["mode"]?.Int() ?? 0) != 0)
            return null;
        int columns = System.Math.Max(1, module?["tilesX"]?.Int(1) ?? 1), rows = System.Math.Max(1, module?["tilesY"]?.Int(1) ?? 1);
        if (columns * rows <= 1)
            return null;
        var book = slot.AttachComponent<ParticleFlipbook>();
        book.System.Target = system;
        book.Columns.Value = columns;
        book.Rows.Value = rows;
        bool row = (module?["animationType"]?.Int() ?? 0) == 1;
        var frames = Range(module?["frameOverTime"]);
        var start = Range(module?["startFrame"]);
        bool still = MathF.Abs(frames.Max - frames.Min) < 1e-4f;
        book.Layout.Value = still && start.Max > start.Min ? FlipbookFrames.RandomFrame : row ? FlipbookFrames.OneRow : FlipbookFrames.AllFrames;
        book.RandomRow.Value = row && (module?["rowMode"]?.Int() ?? 0) == 1;
        book.Row.Value = System.Math.Max(0, module?["rowIndex"]?.Int() ?? 0);
        int count = row ? columns : columns * rows;
        book.StartFrame.Value = System.Math.Clamp((int)(start.Min * count), 0, count - 1);
        book.RandomStartFrame.Value = start.Max > start.Min;
        if ((module?["timeMode"]?.Int() ?? 0) == 2)
        {
            book.Drive.Value = FlipbookDrive.Rate;
            book.FramesPerSecond.Value = MathF.Max(0f, module?["fps"]?.Float(30f) ?? 30f) * pace;
        }
        else
        {
            book.Drive.Value = FlipbookDrive.Lifetime;
            book.CycleCount.Value = still ? 0f : MathF.Max(0.01f, module?["cycles"]?.Float(1f) ?? 1f);
        }
        return book;
    }

    // a trail behind a moving object: how long its points live, how far apart, its width and colour along it and
    // the picture of the material the import made
    public static void Trail(UnityDocument d, Slot slot, Func<string?, MaterialProvider?> material)
    {
        var trail = slot.AttachComponent<TrailRenderer>();
        float life = MathF.Max(0.01f, d["m_Time"]?.Float(5f) ?? 5f);
        trail.MaxPointAge.Value = life;
        trail.MinVertexDistance.Value = MathF.Max(0.001f, d["m_MinVertexDistance"]?.Float(0.1f) ?? 0.1f);
        trail.MaxPoints.Value = System.Math.Clamp((int)MathF.Ceiling(life * 60f), 16, 1024);
        trail.Emit.Value = (d["m_Emitting"]?.Int(1) ?? 1) != 0;
        var parameters = d["m_Parameters"];
        trail.Width.Value = MathF.Max(0f, parameters?["widthMultiplier"]?.Float(1f) ?? 1f);
        if (parameters?["widthCurve"]?["m_Curve"] is UnitySeq keys && keys.Items.Count > 0)
            foreach (var key in keys.Items)
            {
                trail.WidthTimes.Add(System.Math.Clamp(key["time"]?.Float() ?? 0f, 0f, 1f));
                trail.WidthValues.Add(key["value"]?.Float(1f) ?? 1f);
            }
        foreach (var (time, colour) in Stops(parameters?["colorGradient"]))
        {
            trail.ColorTimes.Add(time);
            trail.ColorValues.Add(colour);
        }
        trail.EmissionStrength.Value = 1f;
        if (d["m_Materials"] is UnitySeq materials && materials.Items.Count > 0 && material(materials.Items[0].Ref.Guid) is ICommonMaterial { MainTexture: { } picture } common)
        {
            trail.Texture.Target = picture;
            trail.Color.Value = common.Color;
        }
        trail.Enabled.Value = (d["m_Enabled"]?.Int(1) ?? 1) != 0;
    }

    // ---------------------------------------------------------------- the file's numbers

    private static (float Min, float Max, float Mid) Scaled((float Min, float Max, float Mid) range, float by) => (range.Min * by, range.Max * by, range.Mid * by);

    internal static bool On(UnityNode? module) => module != null && (module["enabled"]?.Int(1) ?? 1) != 0;

    private static void Count(UnityWorldStats stats, string name) => stats.Inert[name] = stats.Inert.GetValueOrDefault(name) + 1;

    // a curve or constant as the least, the most and the middle it gives
    internal static (float Min, float Max, float Mid) Range(UnityNode? curve, float fallback = 0f)
    {
        if (curve == null)
            return (fallback, fallback, fallback);
        if (curve["minMaxState"] == null)
        {
            float plain = curve["scalar"]?.Float(curve.Float(fallback)) ?? curve.Float(fallback);
            return (plain, plain, plain);
        }
        float scalar = curve["scalar"]?.Float(fallback) ?? fallback;
        float min = scalar, max = scalar;
        switch (curve["minMaxState"]?.Int() ?? 0)
        {
            case 1:
                (min, max) = KeySpan(curve["maxCurve"], scalar);
                break;
            case 2:
                {
                    var (a, b) = KeySpan(curve["minCurve"], scalar);
                    var (c, e) = KeySpan(curve["maxCurve"], scalar);
                    min = MathF.Min(a, c);
                    max = MathF.Max(b, e);
                    break;
                }
            case 3:
                min = curve["minScalar"]?.Float(scalar) ?? scalar;
                break;
        }
        if (min > max)
            (min, max) = (max, min);
        return (min, max, (min + max) * 0.5f);
    }

    private static (float, float) KeySpan(UnityNode? curve, float scale)
    {
        if (curve?["m_Curve"] is not UnitySeq keys || keys.Items.Count == 0)
            return (scale, scale);
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var key in keys.Items)
        {
            float v = (key["value"]?.Float() ?? 0f) * scale;
            lo = MathF.Min(lo, v);
            hi = MathF.Max(hi, v);
        }
        return (lo, hi);
    }

    // an over-life curve's keys as times and values, its scalar folded in
    internal static void Keys(UnityNode? curve, SyncFieldList<float> times, SyncFieldList<float> values)
    {
        int state = curve?["minMaxState"]?.Int() ?? 1;
        float scalar = curve?["scalar"]?.Float(1f) ?? 1f;
        if (state is 0 or 3)
        {
            float v = state == 3 ? ((curve?["minScalar"]?.Float(scalar) ?? scalar) + scalar) * 0.5f : scalar;
            times.Add(0f);
            values.Add(v);
            times.Add(1f);
            values.Add(v);
            return;
        }
        if (curve?["maxCurve"]?["m_Curve"] is not UnitySeq keys || keys.Items.Count == 0)
        {
            times.Add(0f);
            values.Add(scalar);
            times.Add(1f);
            values.Add(scalar);
            return;
        }
        foreach (var key in keys.Items)
        {
            times.Add(System.Math.Clamp(key["time"]?.Float() ?? 0f, 0f, 1f));
            values.Add((key["value"]?.Float(1f) ?? 1f) * scalar);
        }
    }

    // a gradient's colour and alpha keys as stops at every time either has
    private static List<(float Time, colorHDR Colour)> Stops(UnityNode? gradient)
    {
        var stops = new List<(float, colorHDR)>();
        if (gradient == null)
        {
            stops.Add((0f, colorHDR.White));
            stops.Add((1f, colorHDR.White));
            return stops;
        }
        var times = new SortedSet<float>();
        int colours = System.Math.Clamp(gradient["m_NumColorKeys"]?.Int(2) ?? 2, 1, 8), alphas = System.Math.Clamp(gradient["m_NumAlphaKeys"]?.Int(2) ?? 2, 1, 8);
        for (int i = 0; i < colours; i++)
            times.Add((gradient["ctime" + i]?.Float() ?? 0f) / 65535f);
        for (int i = 0; i < alphas; i++)
            times.Add((gradient["atime" + i]?.Float() ?? 0f) / 65535f);
        foreach (float t in times)
            stops.Add((t, Sample(gradient, t)));
        return stops;
    }

    // a gradient at a time, colour and alpha each between their own keys
    private static colorHDR Sample(UnityNode? gradient, float t)
    {
        if (gradient == null)
            return colorHDR.White;
        bool stepped = (gradient["m_Mode"]?.Int() ?? 0) == 1;
        int colours = System.Math.Clamp(gradient["m_NumColorKeys"]?.Int(2) ?? 2, 1, 8), alphas = System.Math.Clamp(gradient["m_NumAlphaKeys"]?.Int(2) ?? 2, 1, 8);
        float Channel(string timeKey, int count, Func<UnityNode?, float> pick)
        {
            float prevT = 0f, prevV = pick(gradient["key0"]);
            for (int i = 0; i < count; i++)
            {
                float time = (gradient[timeKey + i]?.Float() ?? 0f) / 65535f;
                float v = pick(gradient["key" + i]);
                if (i == 0 && t <= time)
                    return v;
                if (t <= time)
                    return stepped ? v : prevV + (v - prevV) * (time > prevT ? (t - prevT) / (time - prevT) : 1f);
                prevT = time;
                prevV = v;
            }
            return prevV;
        }
        return new colorHDR(Channel("ctime", colours, k => k?["r"]?.Float(1f) ?? 1f), Channel("ctime", colours, k => k?["g"]?.Float(1f) ?? 1f),
            Channel("ctime", colours, k => k?["b"]?.Float(1f) ?? 1f), Channel("atime", alphas, k => k?["a"]?.Float(1f) ?? 1f));
    }

    private static colorHDR Colour(UnityNode? c)
        => c == null ? colorHDR.White : new colorHDR(c["r"]?.Float(1f) ?? 1f, c["g"]?.Float(1f) ?? 1f, c["b"]?.Float(1f) ?? 1f, c["a"]?.Float(1f) ?? 1f);

    private static float3 Vector(UnityNode? v, float3 fallback)
        => v == null ? fallback : new float3(v["x"]?.Float(fallback.x) ?? fallback.x, v["y"]?.Float(fallback.y) ?? fallback.y, v["z"]?.Float(fallback.z) ?? fallback.z);

    private static float3 Mirror(float3 v) => new(-v.x, v.y, v.z);

    private static float MaxOf(float3 v) => MathF.Max(MathF.Abs(v.x), MathF.Max(MathF.Abs(v.y), MathF.Abs(v.z)));

    // the file's euler degrees, turned z then x then y
    private static floatQ Euler(float3 degrees)
    {
        float r = MathF.PI / 180f;
        return floatQ.AxisAngle(float3.Up, degrees.y * r) * floatQ.AxisAngle(float3.Right, degrees.x * r) * floatQ.AxisAngle(float3.Forward, degrees.z * r);
    }
}
