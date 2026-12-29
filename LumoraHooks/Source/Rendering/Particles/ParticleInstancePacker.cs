// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Godot.Hooks.Particles;

public enum ParticleDrawShape
{
    Quad,
    Mesh,
}

// the sims columns for one frame. empty spans = no rotations, no flipbook, no velocity column
public readonly ref struct ParticleRenderSource
{
    public readonly int Count;
    public readonly ReadOnlySpan<float3> Positions;
    public readonly ReadOnlySpan<float3> Sizes;
    public readonly ReadOnlySpan<colorHDR> Colors;
    public readonly ReadOnlySpan<floatQ> Rotations;
    public readonly ReadOnlySpan<float3> Velocities;
    public readonly ReadOnlySpan<float> Frames;
    public readonly ReadOnlySpan<float> Lifetimes;
    public readonly ReadOnlySpan<float> LifeLeft;

    public ParticleRenderSource(int count, ReadOnlySpan<float3> positions, ReadOnlySpan<float3> sizes, ReadOnlySpan<colorHDR> colors,
        ReadOnlySpan<floatQ> rotations, ReadOnlySpan<float3> velocities, ReadOnlySpan<float> frames, ReadOnlySpan<float> lifetimes,
        ReadOnlySpan<float> lifeLeft)
    {
        Count = System.Math.Max(0, System.Math.Min(count, System.Math.Min(positions.Length, System.Math.Min(sizes.Length, colors.Length))));
        Positions = positions;
        Sizes = sizes;
        Colors = colors;
        Rotations = rotations;
        Velocities = velocities;
        Frames = frames;
        Lifetimes = lifetimes;
        LifeLeft = lifeLeft;
    }

    // only the columns a renderer reads, velocities, frames and ages cost nothing unless asked for
    public static ParticleRenderSource From(ParticleSystem system, in ParticleDrawSettings settings)
    {
        bool velocities = (settings.Shape == ParticleDrawShape.Quad && settings.QuadAlignment == ParticleQuadAlignment.Velocity)
                          || (settings.Shape == ParticleDrawShape.Mesh && settings.MeshAlignment == ParticleMeshAlignment.Velocity);
        bool ages = settings.Sort is ParticleSortMode.NewestOnTop or ParticleSortMode.OldestOnTop;
        return new ParticleRenderSource(
            system.ParticleCount,
            system.RenderPositions,
            system.RenderSizes,
            system.RenderColors,
            system.HasRotations ? system.RenderRotations : ReadOnlySpan<floatQ>.Empty,
            velocities ? system.RenderVelocities : ReadOnlySpan<float3>.Empty,
            settings.UseFrames ? system.RenderFrames : ReadOnlySpan<float>.Empty,
            ages ? system.RenderLifetimes : ReadOnlySpan<float>.Empty,
            ages ? system.RenderLifeLeft : ReadOnlySpan<float>.Empty);
    }
}

public record struct ParticleDrawSettings
{
    public ParticleDrawShape Shape;
    public ParticleQuadAlignment QuadAlignment;
    public ParticleMeshAlignment MeshAlignment;

    // unit, system space
    public float3 Axis;

    public float SizeScale;
    public colorHDR Tint;
    public float LengthScale;
    public float SpeedStretch;
    public ParticleSortMode Sort;

    // an authored material has no facing code of ours, so the facing is baked into the basis here
    public bool FaceOnCpu;

    public bool UseFrames;
    public int FrameCount;

    // farthest mesh corner from its origin at unit size, 0.7071 for the unit quad
    public float MeshRadius;

    // sizes and stretch in metres, the space's own scale only places the particles -xlinka
    public bool WorldSize;

    public static ParticleDrawSettings Default => new()
    {
        Shape = ParticleDrawShape.Quad,
        Axis = new float3(0f, 1f, 0f),
        SizeScale = 1f,
        Tint = colorHDR.White,
        LengthScale = 1f,
        MeshRadius = 0.70710678f,
        FrameCount = 1,
    };

    // packing needs the eye, only these change when the head moves with the sim standing still
    public readonly bool NeedsView
        => Sort == ParticleSortMode.ByDistance
           || (Shape == ParticleDrawShape.Mesh && MeshAlignment == ParticleMeshAlignment.FaceCamera)
           || (Shape == ParticleDrawShape.Quad && FaceOnCpu && FacingCode(QuadAlignment) != ParticleAlignCode.Basis);

    // align_mode for the shader. Basis when the facing is already in the basis
    public readonly int ShaderAlignCode
        => Shape != ParticleDrawShape.Quad || FaceOnCpu ? ParticleAlignCode.Basis : FacingCode(QuadAlignment);

    // a world axis goes through the system's current rotation so this runs every frame, the packer only repacks when
    // the result differs - xlinka
    public static ParticleDrawSettings For(ParticleSystem system, ParticleRendererBase renderer, bool authoredMaterial, in ParticleDrawSpace space,
        float meshRadius)
    {
        var settings = Default;
        settings.SizeScale = renderer.SizeScale.Value;
        settings.Tint = renderer.Tint.Value;
        settings.Sort = renderer.Sort.Value;
        settings.FaceOnCpu = authoredMaterial;
        settings.UseFrames = renderer.UseFlipbook.Value && system.HasFlipbook;
        settings.FrameCount = system.FlipbookFrameCount;
        settings.WorldSize = renderer.SizeSpace.Value == ParticleAxisSpace.World;

        if (renderer is ParticleMeshRenderer mesh)
        {
            settings.Shape = ParticleDrawShape.Mesh;
            settings.MeshAlignment = mesh.Alignment.Value;
            settings.MeshRadius = meshRadius;
            return settings;
        }

        if (renderer is ParticleQuadRenderer quad)
        {
            settings.QuadAlignment = quad.Alignment.Value;
            settings.LengthScale = quad.LengthScale.Value;
            settings.SpeedStretch = quad.SpeedStretch.Value;
            var axis = quad.Axis.Value;
            if (quad.AxisSpace.Value == ParticleAxisSpace.World && space.Invertible)
                axis = space.InverseVector(axis);
            else if (quad.AxisSpace.Value == ParticleAxisSpace.System && system.IsWorldSpace)
                axis = system.Slot.GlobalRotation * axis;
            float length = axis.Length;
            settings.Axis = length > 1e-6f ? axis / length : new float3(0f, 1f, 0f);
        }
        return settings;
    }

    public static int FacingCode(ParticleQuadAlignment alignment) => alignment switch
    {
        ParticleQuadAlignment.FaceView => ParticleAlignCode.FaceView,
        ParticleQuadAlignment.FaceCamera => ParticleAlignCode.FaceCamera,
        ParticleQuadAlignment.Velocity => ParticleAlignCode.Velocity,
        ParticleQuadAlignment.Axis => ParticleAlignCode.Axis,
        _ => ParticleAlignCode.Basis,
    };
}

// MultiMesh layout is Transform3D 3x4 row major, then rgba colour, then custom
// custom x = flipbook frame / count, y and w = roll cos and sin, z = 1 when Velocity has nothing to stretch on - xlinka
public sealed class ParticleInstancePacker
{
    public const int Stride = 20;
    public const int MinCapacity = 64;

    private float[] _buffer = Array.Empty<float>();
    private readonly ParticleDrawOrder _drawOrder = new();

    public float[] Buffer => _buffer;

    // instances the buffer holds. the GPU buffer must be exactly this many, the tail past Count is never drawn
    public int Capacity { get; private set; }

    public int Count { get; private set; }

    public float3 BoundsMin { get; private set; }
    public float3 BoundsMax { get; private set; }

    public int UploadBytes => Capacity * Stride * sizeof(float);

    // grows a quarter past the need, only shrinks under a quarter of what it holds so a system breathing around one
    // count doesnt reallocate the GPU buffer every other frame -xlinka
    public static int CapacityFor(int count, int current)
    {
        if (count <= 0)
            return current;
        if (count <= current && count >= current / 4)
            return current;
        int want = System.Math.Max(MinCapacity, count + count / 4);
        return (want + 63) & ~63;
    }

    // true when the capacity moved and the GPU side has to reallocate
    public bool Reserve(int count)
    {
        int capacity = CapacityFor(count, Capacity);
        if (capacity == Capacity)
            return false;
        Capacity = capacity;
        _buffer = new float[capacity * Stride];
        return true;
    }

    private enum Mode
    {
        Facing,
        Velocity,
        Axis,
        Flat,
        Rotation,
        Mesh,
    }

    public int Pack(in ParticleRenderSource source, in ParticleDrawSettings settings, in ParticleDrawSpace space, in ParticleView view)
    {
        int count = source.Count;
        Reserve(count);
        Count = count;
        if (count == 0)
        {
            BoundsMin = float3.Zero;
            BoundsMax = float3.Zero;
            return 0;
        }

        bool sorted = _drawOrder.Sort(in source, settings.Sort, in space, in view, Capacity);
        var order = _drawOrder.Order;

        // everything that holds for the whole system, out of the loop -xlinka
        var buffer = _buffer;
        bool hasRotations = source.Rotations.Length >= count;
        bool hasVelocities = source.Velocities.Length >= count;
        bool hasFrames = settings.UseFrames && source.Frames.Length >= count;
        int frameCount = System.Math.Max(1, settings.FrameCount);
        float inverseFrames = frameCount > 1 ? 1f / frameCount : 0f;
        float scale = settings.SizeScale;
        var tint = settings.Tint;
        var axis = settings.Axis;
        // world sizes build every basis in the space's unscaled frame and take the scale back out at the end, so the
        // slot's scale moves particles apart without stretching them -xlinka
        bool worldSize = settings.WorldSize && space.Invertible;
        var unscale = float3.One;
        var rescale = float3.One;
        if (worldSize)
        {
            unscale = new float3(space.X.Length, space.Y.Length, space.Z.Length);
            rescale = new float3(1f / unscale.x, 1f / unscale.y, 1f / unscale.z);
            var turned = axis * unscale;
            float turnedLength = turned.Length;
            axis = turnedLength > 1e-6f ? turned / turnedLength : axis;
        }
        float lengthScale = settings.LengthScale;
        float speedStretch = settings.SpeedStretch;
        int facing = ParticleDrawSettings.FacingCode(settings.QuadAlignment);
        bool bake = settings.FaceOnCpu && facing != ParticleAlignCode.Basis && settings.Shape == ParticleDrawShape.Quad;
        var meshAlignment = settings.MeshAlignment;
        var mode = settings.Shape == ParticleDrawShape.Mesh ? Mode.Mesh : settings.QuadAlignment switch
        {
            ParticleQuadAlignment.Velocity => Mode.Velocity,
            ParticleQuadAlignment.Axis => Mode.Axis,
            ParticleQuadAlignment.Flat => Mode.Flat,
            ParticleQuadAlignment.Rotation => Mode.Rotation,
            _ => Mode.Facing,
        };
        PlaneOf(in axis, out var planeX, out var planeY);

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        float extent = 0f;

        for (int k = 0; k < count; k++)
        {
            int i = sorted ? order[k] : k;
            // one bounds check a particle, not twenty
            ref float d = ref buffer[k * Stride + Stride - 1];
            d = ref Unsafe.Subtract(ref d, Stride - 1);

            var p = source.Positions[i];
            var size = source.Sizes[i];
            float sx = size.x * scale, sy = size.y * scale, sz = size.z * scale;

            float3 c0, c1, c2, origin = p;
            float rollCos = 1f, rollSin = 0f, noDirection = 0f;

            switch (mode)
            {
                case Mode.Facing:
                    c0 = new float3(sx, 0f, 0f);
                    c1 = new float3(0f, sy, 0f);
                    c2 = new float3(0f, 0f, MathF.Max(sx, sy));
                    if (hasRotations)
                        ParticleQuadMath.Roll(in source.Rotations[i], out rollCos, out rollSin);
                    break;
                case Mode.Velocity:
                    {
                        var velocity = hasVelocities ? source.Velocities[i] * unscale : float3.Zero;
                        float speed = velocity.Length;
                        float length = sy * lengthScale;
                        c0 = new float3(sx, 0f, 0f);
                        if (speed > 1e-5f)
                        {
                            var direction = velocity / speed;
                            length += speed * speedStretch;
                            origin = p + direction * ((sy - length) * 0.5f);
                            c1 = direction * length;
                        }
                        else
                        {
                            c1 = new float3(0f, length, 0f);
                            noDirection = 1f;
                        }
                        c2 = new float3(0f, 0f, MathF.Max(sx, length));
                        break;
                    }
                case Mode.Axis:
                    c0 = new float3(sx, 0f, 0f);
                    c1 = axis * sy;
                    c2 = new float3(0f, 0f, MathF.Max(sx, sy));
                    break;
                case Mode.Flat:
                    {
                        float c = 1f, s = 0f;
                        if (hasRotations)
                            ParticleQuadMath.Roll(in source.Rotations[i], out c, out s);
                        c0 = (planeX * c + planeY * s) * sx;
                        c1 = (planeY * c - planeX * s) * sy;
                        c2 = axis * MathF.Max(sx, sy);
                        break;
                    }
                case Mode.Rotation:
                    RotationBasis(hasRotations ? source.Rotations[i] : floatQ.Identity, sx, sy, sz, out c0, out c1, out c2);
                    break;
                default:
                    {
                        var q = hasRotations ? source.Rotations[i] : floatQ.Identity;
                        var velocity = hasVelocities ? source.Velocities[i] * unscale : float3.Zero;
                        MeshBasis(meshAlignment, in q, sx, sy, sz, in velocity, in origin, in space, in view, worldSize, out c0, out c1, out c2);
                        break;
                    }
            }

            // a mesh faced to the eye comes back already in system space at world size
            if (worldSize && !(mode == Mode.Mesh && meshAlignment == ParticleMeshAlignment.FaceCamera))
            {
                c0 *= rescale;
                c1 *= rescale;
                c2 *= rescale;
                origin = p + (origin - p) * rescale;
            }

            if (bake)
            {
                BakeFacing(facing, in space, in view, rollCos, rollSin, noDirection, ref c0, ref c1, ref c2, in origin);
                rollCos = 1f;
                rollSin = 0f;
                noDirection = 0f;
            }

            d = c0.x; Unsafe.Add(ref d, 1) = c1.x; Unsafe.Add(ref d, 2) = c2.x; Unsafe.Add(ref d, 3) = origin.x;
            Unsafe.Add(ref d, 4) = c0.y; Unsafe.Add(ref d, 5) = c1.y; Unsafe.Add(ref d, 6) = c2.y; Unsafe.Add(ref d, 7) = origin.y;
            Unsafe.Add(ref d, 8) = c0.z; Unsafe.Add(ref d, 9) = c1.z; Unsafe.Add(ref d, 10) = c2.z; Unsafe.Add(ref d, 11) = origin.z;

            var color = source.Colors[i];
            Unsafe.Add(ref d, 12) = color.r * tint.r;
            Unsafe.Add(ref d, 13) = color.g * tint.g;
            Unsafe.Add(ref d, 14) = color.b * tint.b;
            Unsafe.Add(ref d, 15) = color.a * tint.a;

            // FlipbookAtlas.Pack without its float modulo, the slowest thing in this loop
            if (hasFrames)
            {
                float t = source.Frames[i] * inverseFrames;
                Unsafe.Add(ref d, 16) = t - MathF.Floor(t);
            }
            else
            {
                Unsafe.Add(ref d, 16) = 0f;
            }
            Unsafe.Add(ref d, 17) = rollCos;
            Unsafe.Add(ref d, 18) = noDirection;
            Unsafe.Add(ref d, 19) = rollSin;

            if (origin.x < minX) minX = origin.x;
            if (origin.y < minY) minY = origin.y;
            if (origin.z < minZ) minZ = origin.z;
            if (origin.x > maxX) maxX = origin.x;
            if (origin.y > maxY) maxY = origin.y;
            if (origin.z > maxZ) maxZ = origin.z;
            float reach = MathF.Max(c0.LengthSquared, MathF.Max(c1.LengthSquared, c2.LengthSquared));
            if (reach > extent)
                extent = reach;
        }

        // quads the shader faces can turn any way in system space, so the reach is the longest axis either way
        float pad = MathF.Sqrt(extent) * MathF.Max(settings.MeshRadius, 0.5f) * space.Stretch * 1.05f + 1e-3f;
        BoundsMin = new float3(minX - pad, minY - pad, minZ - pad);
        BoundsMax = new float3(maxX + pad, maxY + pad, maxZ + pad);
        return count;
    }

    private static void RotationBasis(in floatQ q, float sx, float sy, float sz, out float3 c0, out float3 c1, out float3 c2)
    {
        float xx = q.x * q.x, yy = q.y * q.y, zz = q.z * q.z;
        float xy = q.x * q.y, xz = q.x * q.z, yz = q.y * q.z;
        float wx = q.w * q.x, wy = q.w * q.y, wz = q.w * q.z;
        c0 = new float3(1f - 2f * (yy + zz), 2f * (xy + wz), 2f * (xz - wy)) * sx;
        c1 = new float3(2f * (xy - wz), 1f - 2f * (xx + zz), 2f * (yz + wx)) * sy;
        c2 = new float3(2f * (xz + wy), 2f * (yz - wx), 1f - 2f * (xx + yy)) * sz;
    }

    // quad +Z out of the plane along the axis. the system's own X laid into the plane keeps a ground of them from
    // spinning when the axis comes from the world -xlinka
    private static void PlaneOf(in float3 axis, out float3 x, out float3 y)
    {
        var n = axis;
        var side = new float3(1f, 0f, 0f) - n * n.x;
        float sideLength = side.Length;
        if (sideLength < 1e-4f)
        {
            side = new float3(0f, 0f, 1f) - n * n.z;
            sideLength = MathF.Max(side.Length, 1e-6f);
        }
        x = side / sideLength;
        y = float3.Cross(n, x);
    }

    private static void MeshBasis(ParticleMeshAlignment alignment, in floatQ q, float sx, float sy, float sz, in float3 velocity,
        in float3 origin, in ParticleDrawSpace space, in ParticleView view, bool worldSize, out float3 c0, out float3 c1, out float3 c2)
    {
        RotationBasis(in q, sx, sy, sz, out c0, out c1, out c2);
        if (alignment == ParticleMeshAlignment.Velocity)
        {
            float speed = velocity.Length;
            if (speed <= 1e-5f)
                return;
            Frame(velocity / speed, new float3(0f, 1f, 0f), out var r, out var u, out var f);
            c0 = r * c0.x + u * c0.y + f * c0.z;
            c1 = r * c1.x + u * c1.y + f * c1.z;
            c2 = r * c2.x + u * c2.y + f * c2.z;
            return;
        }
        if (alignment != ParticleMeshAlignment.FaceCamera || !space.Invertible)
            return;

        // faced in world so the slot's own rotation cannot tip it off the eye, then back into system space
        var center = space.Point(origin);
        var toCamera = view.Valid ? view.Position - center : view.Back;
        float distance = toCamera.Length;
        var forward = distance > 1e-6f ? toCamera / distance : view.Back;
        Frame(forward, new float3(0f, 1f, 0f), out var wr, out var wu, out var wf);
        float lx = worldSize ? 1f : space.X.Length, ly = worldSize ? 1f : space.Y.Length, lz = worldSize ? 1f : space.Z.Length;
        c0 = space.InverseVector((wr * c0.x + wu * c0.y + wf * c0.z) * lx);
        c1 = space.InverseVector((wr * c1.x + wu * c1.y + wf * c1.z) * ly);
        c2 = space.InverseVector((wr * c2.x + wu * c2.y + wf * c2.z) * lz);
    }

    // right, up, forward with forward fixed and up kept as close to the hint as forward allows
    private static void Frame(in float3 forward, in float3 upHint, out float3 right, out float3 up, out float3 f)
    {
        f = forward;
        var r = float3.Cross(upHint, f);
        float length = r.Length;
        if (length < 1e-6f)
        {
            r = float3.Cross(MathF.Abs(f.y) > 0.9f ? new float3(0f, 0f, 1f) : new float3(0f, 1f, 0f), f);
            length = MathF.Max(r.Length, 1e-6f);
        }
        right = r / length;
        up = float3.Cross(f, right);
    }

    // runs the shader's facing here and stores the result as a plain basis in system space
    private static void BakeFacing(int code, in ParticleDrawSpace space, in ParticleView view, float rollCos, float rollSin, float noDirection,
        ref float3 c0, ref float3 c1, ref float3 c2, in float3 origin)
    {
        if (!space.Invertible)
        {
            c0 = float3.Zero;
            c1 = float3.Zero;
            c2 = float3.Zero;
            return;
        }
        var m0 = space.Vector(c0);
        var m1 = space.Vector(c1);
        var center = space.Point(origin);
        ParticleQuadMath.Face(code, in m0, in m1, in center, rollCos, rollSin, noDirection, in view, out var x, out var y, out var n);
        c0 = space.InverseVector(x);
        c1 = space.InverseVector(y);
        c2 = space.InverseVector(n * (0.5f * (x.Length + y.Length)));
    }
}
