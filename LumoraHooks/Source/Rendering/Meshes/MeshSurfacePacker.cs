// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// Build packed model surfaces on workers before a RID exists so buffer allocation stays off the render thread. - xlinka
// Check packed bytes against Godot before enabling this path; unsupported surfaces or a packing mismatch use the regular build. - xlinka
#nullable enable
internal sealed class SurfaceArrays
{
    public int Count;
    public Vector3[] Vertex = Array.Empty<Vector3>();
    public Vector3[]? Normal;
    public float[]? Tangent;
    public Color[]? Color;
    public Vector2[]? UV;
    public Vector2[]? UV2;
    public float[]? Custom1;
    public int[]? Bones;
    public float[]? Weights;
    public int[] Index = Array.Empty<int>();
    public int IndexCount;
    public int Shapes;
    public Func<int, Vector3[], (Vector3[]? Normal, float[]? Tangent)>? Shape;
    public MeshSurfaceLods? Lods;
    public long Flags;
}

internal static class MeshSurfacePacker
{
    private const long VertexBit = 1L << (int)Mesh.ArrayType.Vertex;
    private const long NormalBit = 1L << (int)Mesh.ArrayType.Normal;
    private const long TangentBit = 1L << (int)Mesh.ArrayType.Tangent;
    private const long ColorBit = 1L << (int)Mesh.ArrayType.Color;
    private const long UVBit = 1L << (int)Mesh.ArrayType.TexUV;
    private const long UV2Bit = 1L << (int)Mesh.ArrayType.TexUV2;
    private const long Custom1Bit = 1L << (int)Mesh.ArrayType.Custom1;
    private const long BonesBit = 1L << (int)Mesh.ArrayType.Bones;
    private const long WeightsBit = 1L << (int)Mesh.ArrayType.Weights;
    private const long IndexBit = 1L << (int)Mesh.ArrayType.Index;
    private const long ChannelMask = (1L << (int)Mesh.ArrayType.Max) - 1L;
    private const int CustomBits = 3;
    private const long CustomMask = 7;
    private const int MaxSurfaces = 256;

    private static readonly long Custom1Format = (long)MeshUVChannels.Format;
    // the only flags a hook passes, the custom channel formats
    private static readonly long KnownFlags = CustomMask << (int)Mesh.ArrayFormat.FormatCustom0Shift
        | CustomMask << (int)Mesh.ArrayFormat.FormatCustom1Shift | CustomMask << (int)Mesh.ArrayFormat.FormatCustom2Shift
        | CustomMask << (int)Mesh.ArrayFormat.FormatCustom3Shift;

    private static int _state;
    private static long _versionBits;
    private static bool _writesUVScale;
    private static StringName? _surfacesName;

    public static bool Ready => System.Threading.Volatile.Read(ref _state) == 1;

    // main thread, once. the check reads Godots own packing back
    public static void Install()
    {
        if (_state != 0)
            return;
        _state = 2;
        try
        {
            _surfacesName = new StringName("_surfaces");
            if (Check(out string why))
            {
                System.Threading.Volatile.Write(ref _state, 1);
                LumoraLogger.Log("MeshSurfacePacker: on, model meshes build on workers");
            }
            else
            {
                LumoraLogger.Warn($"MeshSurfacePacker: off, model meshes upload the old way ({why})");
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MeshSurfacePacker: off, model meshes upload the old way ({ex.Message})");
        }
    }

    // null means nothing was created. shapeNames are the blend shapes in order
    public static ArrayMesh? Build(List<global::Godot.Collections.Dictionary> surfaces, IReadOnlyList<string>? shapeNames)
    {
        if (surfaces.Count == 0 || surfaces.Count > MaxSurfaces)
            return null;
        var mesh = new ArrayMesh();
        var array = new global::Godot.Collections.Array();
        try
        {
            if (shapeNames != null && shapeNames.Count > 0)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Relative;
                for (int s = 0; s < shapeNames.Count; s++)
                    mesh.AddBlendShape(shapeNames[s]);
            }
            for (int i = 0; i < surfaces.Count; i++)
                array.Add(surfaces[i]);
            mesh.Set(_surfacesName!, array);
            if (mesh.GetSurfaceCount() != surfaces.Count)
            {
                mesh.Dispose();
                return null;
            }
            return mesh;
        }
        catch
        {
            mesh.Dispose();
            return null;
        }
        finally
        {
            array.Dispose();
        }
    }

    public static void Release(List<global::Godot.Collections.Dictionary> surfaces)
    {
        for (int i = 0; i < surfaces.Count; i++)
            surfaces[i].Dispose();
        surfaces.Clear();
    }

    [ThreadStatic] private static Scratch? _scratch;

    private sealed class Scratch
    {
        public byte[] Vertex = Array.Empty<byte>();
        public byte[] Attribute = Array.Empty<byte>();
        public byte[] Skin = Array.Empty<byte>();
        public byte[] Index = Array.Empty<byte>();
        public byte[] Shapes = Array.Empty<byte>();
        public Vector3[] Deltas = Array.Empty<Vector3>();
    }

    // one surface in godot's packed format, null for anything the check doesn't cover
    public static global::Godot.Collections.Dictionary? Pack(SurfaceArrays s)
    {
        if (!Ready && _state != 3)
            return null;
        int n = s.Count;
        if (n <= 0 || s.Vertex.Length < n || s.IndexCount <= 0 || s.Index.Length < s.IndexCount || s.IndexCount % 3 != 0)
            return null;
        if ((s.Flags & ~(Custom1Format)) != 0 || (s.Flags != 0) != (s.Custom1 != null))
            return null;
        bool normals = s.Normal != null;
        bool tangents = s.Tangent != null;
        if (normals && s.Normal!.Length < n || tangents && (!normals || s.Tangent!.Length < n * 4))
            return null;
        if (s.Color != null && s.Color.Length < n || s.UV != null && s.UV.Length < n || s.UV2 != null && s.UV2.Length < n
            || s.Custom1 != null && s.Custom1.Length < n * 4)
            return null;
        bool skin = s.Bones != null || s.Weights != null;
        if (skin && (s.Bones == null || s.Weights == null || s.Bones.Length < n * 4 || s.Weights.Length < n * 4))
            return null;
        if (s.Shapes < 0 || s.Shapes > 0 && s.Shape == null)
            return null;

        var positions = s.Vertex;
        for (int i = 0; i < n; i++)
        {
            var p = positions[i];
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                return null;
        }
        for (int i = 0; i < s.IndexCount; i++)
        {
            if ((uint)s.Index[i] >= (uint)n)
                return null;
        }
        if (skin)
        {
            for (int i = 0; i < n * 4; i++)
            {
                if ((uint)s.Bones![i] > 65535u || !float.IsFinite(s.Weights![i]))
                    return null;
            }
        }

        var scratch = _scratch ??= new Scratch();
        int vertexStride = 12;
        int normalStride = normals ? 8 : 0;
        int vertexBytes = (vertexStride + normalStride) * n;
        int attributeStride = (s.Color != null ? 4 : 0) + (s.UV != null ? 8 : 0) + (s.UV2 != null ? 8 : 0) + (s.Custom1 != null ? 16 : 0);
        bool wide = n > 65536;
        int indexSize = wide ? 4 : 2;

        var vertex = Grow(ref scratch.Vertex, vertexBytes);
        Aabb aabb = PositionsInto(vertex, positions, n);
        if (normals)
            NormalsInto(vertex, n * 12, s.Normal!, s.Tangent, n);

        var attribute = Grow(ref scratch.Attribute, attributeStride * n);
        for (int k = 0; k < n; k++)
        {
            int at = k * attributeStride;
            if (s.Color != null)
            {
                var c = s.Color[k];
                attribute[at] = UISurfacePacker.Unorm8(c.R);
                attribute[at + 1] = UISurfacePacker.Unorm8(c.G);
                attribute[at + 2] = UISurfacePacker.Unorm8(c.B);
                attribute[at + 3] = UISurfacePacker.Unorm8(c.A);
                at += 4;
            }
            if (s.UV != null)
            {
                UISurfacePacker.WriteFloat(attribute, at, s.UV[k].X);
                UISurfacePacker.WriteFloat(attribute, at + 4, s.UV[k].Y);
                at += 8;
            }
            if (s.UV2 != null)
            {
                UISurfacePacker.WriteFloat(attribute, at, s.UV2[k].X);
                UISurfacePacker.WriteFloat(attribute, at + 4, s.UV2[k].Y);
                at += 8;
            }
            if (s.Custom1 != null)
            {
                for (int c = 0; c < 4; c++)
                    UISurfacePacker.WriteFloat(attribute, at + c * 4, s.Custom1[k * 4 + c]);
            }
        }

        byte[] skinData = Array.Empty<byte>();
        global::Godot.Collections.Array? boneBounds = null;
        if (skin)
        {
            skinData = Grow(ref scratch.Skin, n * 16);
            int maxBone = 0;
            for (int k = 0; k < n; k++)
            {
                for (int j = 0; j < 4; j++)
                {
                    int bone = s.Bones![k * 4 + j];
                    UISurfacePacker.WriteUShort(skinData, k * 16 + j * 2, bone);
                    if (bone > maxBone)
                        maxBone = bone;
                    UISurfacePacker.WriteUShort(skinData, k * 16 + 8 + j * 2, Weight16(s.Weights![k * 4 + j]));
                }
            }
            boneBounds = BoneBounds(positions, s.Bones!, s.Weights!, n, maxBone + 1);
        }

        var index = Grow(ref scratch.Index, s.IndexCount * indexSize);
        for (int i = 0; i < s.IndexCount; i++)
        {
            if (wide)
                WriteUInt(index, i * 4, s.Index[i]);
            else
                UISurfacePacker.WriteUShort(index, i * 2, s.Index[i]);
        }

        // a body's shapes run to hundreds of MB, past what a thread keeps they go in native memory the surface copies
        // from and is freed straight after. made fresh on the managed heap each time they were large-heap garbage
        // that only a full collection clears -xlinka
        int shapeBytes = s.Shapes > 0 ? checked(vertexBytes * s.Shapes) : 0;
        using var shapeBlock = shapeBytes > KeptBytes ? new NativeBlock(shapeBytes) : null;
        Span<byte> shapes = shapeBlock != null ? shapeBlock.Span : shapeBytes > 0 ? Grow(ref scratch.Shapes, shapeBytes).AsSpan(0, shapeBytes) : Span<byte>.Empty;
        if (s.Shapes > 0)
        {
            var deltas = Grow(ref scratch.Deltas, n);
            if (!PackShapes(s, vertex, vertexBytes, shapes, deltas, ref aabb))
                return null;
        }

        global::Godot.Collections.Array? lods = s.Lods != null && s.Lods.Count > 0 ? Lods(s.Lods, s.IndexCount, n, wide) : null;

        long format = VertexBit | IndexBit | (normals ? NormalBit | TangentBit : 0) | (s.Color != null ? ColorBit : 0)
            | (s.UV != null ? UVBit : 0) | (s.UV2 != null ? UV2Bit : 0) | (s.Custom1 != null ? Custom1Bit : 0)
            | (skin ? BonesBit | WeightsBit : 0) | (s.Flags & ~ChannelMask) | _versionBits;

        var d = new global::Godot.Collections.Dictionary();
        d["format"] = format;
        d["primitive"] = (int)Mesh.PrimitiveType.Triangles;
        using (var data = Variant.CreateFrom(vertex.AsSpan(0, vertexBytes)))
            d["vertex_data"] = data;
        d["vertex_count"] = n;
        if (attributeStride > 0)
        {
            using var data = Variant.CreateFrom(attribute.AsSpan(0, attributeStride * n));
            d["attribute_data"] = data;
        }
        if (skin)
        {
            using var data = Variant.CreateFrom(skinData.AsSpan(0, n * 16));
            d["skin_data"] = data;
        }
        d["aabb"] = aabb;
        if (_writesUVScale)
            d["uv_scale"] = Vector4.Zero;
        using (var data = Variant.CreateFrom(index.AsSpan(0, s.IndexCount * indexSize)))
            d["index_data"] = data;
        d["index_count"] = s.IndexCount;
        if (lods != null)
        {
            d["lods"] = lods;
            lods.Dispose();
        }
        if (boneBounds != null)
        {
            d["bone_aabbs"] = boneBounds;
            boneBounds.Dispose();
        }
        if (s.Shapes > 0)
        {
            using var data = Variant.CreateFrom(shapes);
            d["blend_shapes"] = data;
        }
        return d;
    }

    // native memory for one surface's shapes, freed when the surface has its copy
    private sealed unsafe class NativeBlock : IDisposable
    {
        private byte* _pointer;
        private readonly int _length;

        public NativeBlock(int length)
        {
            _length = length;
            _pointer = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)length);
        }

        public Span<byte> Span => new(_pointer, _length);

        public void Dispose()
        {
            if (_pointer == null)
                return;
            System.Runtime.InteropServices.NativeMemory.Free(_pointer);
            _pointer = null;
        }
    }

    private static bool PackShapes(SurfaceArrays s, byte[] vertex, int vertexBytes, Span<byte> shapes, Vector3[] deltas, ref Aabb aabb)
    {
        int n = s.Count;
        int directionBytes = vertexBytes - n * 12;
        for (int shape = 0; shape < s.Shapes; shape++)
        {
            var (normal, tangent) = s.Shape!(shape, deltas);
            if (normal != null && (s.Normal == null || normal.Length < n))
                return false;
            if (tangent != null && (s.Tangent == null || tangent.Length < n * 4))
                return false;
            for (int i = 0; i < n; i++)
            {
                if (!deltas[i].IsFinite())
                    return false;
            }
            int at = shape * vertexBytes;
            var bounds = PositionsInto(shapes.Slice(at, vertexBytes), deltas, n);
            if (normal != null || tangent != null)
                NormalsInto(shapes, at + n * 12, normal ?? s.Normal!, tangent ?? s.Tangent, n);
            else if (directionBytes > 0)
                vertex.AsSpan(n * 12, directionBytes).CopyTo(shapes.Slice(at + n * 12, directionBytes));
            aabb = Merge(aabb, bounds);
        }
        return true;
    }

    // _compute_aabb_from_points, then no axis thinner than CMP_EPSILON
    private const float SmallAxis = 0.00001f;

    private static Aabb PositionsInto(Span<byte> into, Vector3[] positions, int n)
    {
        var min = positions[0];
        var max = positions[0];
        for (int k = 0; k < n; k++)
        {
            var p = positions[k];
            BitConverter.TryWriteBytes(into.Slice(k * 12, 4), p.X);
            BitConverter.TryWriteBytes(into.Slice(k * 12 + 4, 4), p.Y);
            BitConverter.TryWriteBytes(into.Slice(k * 12 + 8, 4), p.Z);
            if (k == 0)
                continue;
            min = new Vector3(min.X < p.X ? min.X : p.X, min.Y < p.Y ? min.Y : p.Y, min.Z < p.Z ? min.Z : p.Z);
            max = new Vector3(max.X > p.X ? max.X : p.X, max.Y > p.Y ? max.Y : p.Y, max.Z > p.Z ? max.Z : p.Z);
        }
        var size = max - min;
        size = new Vector3(size.X > SmallAxis ? size.X : SmallAxis, size.Y > SmallAxis ? size.Y : SmallAxis, size.Z > SmallAxis ? size.Z : SmallAxis);
        return new Aabb(min, size);
    }

    // a normal and tangent per vertex after all positions, with no tangents given godot makes a perpendicular one
    private static void NormalsInto(Span<byte> into, int start, Vector3[] normals, float[]? tangents, int n)
    {
        for (int k = 0; k < n; k++)
        {
            int at = start + k * 8;
            var nv = normals[k];
            UISurfacePacker.Octahedral(nv.X, nv.Y, nv.Z, out float ox, out float oy);
            PutUShort(into, at, UISurfacePacker.Unorm16(ox));
            PutUShort(into, at + 2, UISurfacePacker.Unorm16(oy));
            float tx, ty, tz, tw;
            if (tangents != null)
            {
                tx = tangents[k * 4];
                ty = tangents[k * 4 + 1];
                tz = tangents[k * 4 + 2];
                tw = tangents[k * 4 + 3];
            }
            else
            {
                Normalized(nv.X, nv.Y, nv.Z, out float ux, out float uy, out float uz);
                // Vector3(n.z, -n.x, n.y).cross(n.normalized()).normalized()
                float ax = nv.Z, ay = -nv.X, az = nv.Y;
                Normalized(ay * uz - az * uy, az * ux - ax * uz, ax * uy - ay * ux, out tx, out ty, out tz);
                tw = 1f;
            }
            UISurfacePacker.OctahedralTangent(tx, ty, tz, tw, out float ex, out float ey);
            int qx = UISurfacePacker.Unorm16(ex), qy = UISurfacePacker.Unorm16(ey);
            if (qx == 0 && qy == 65535)
                qx = 65535;
            PutUShort(into, at + 4, qx);
            PutUShort(into, at + 6, qy);
        }
    }

    // UISurfacePacker.WriteUShort for a span, the shapes may sit in native memory
    private static void PutUShort(Span<byte> into, int at, int value)
    {
        into[at] = (byte)value;
        into[at + 1] = (byte)(value >> 8);
    }

    // Vector3::normalize, a zero vector stays zero
    private static void Normalized(float x, float y, float z, out float ox, out float oy, out float oz)
    {
        float lengthSquared = x * x + y * y + z * z;
        if (lengthSquared == 0f)
        {
            ox = oy = oz = 0f;
            return;
        }
        float length = MathF.Sqrt(lengthSquared);
        ox = x / length;
        oy = y / length;
        oz = z / length;
    }

    // (uint16_t)CLAMP(w * 65535, 0, 65535)
    private static int Weight16(float w)
    {
        float scaled = w * 65535f;
        return scaled < 0f ? 0 : scaled > 65535f ? 65535 : (int)scaled;
    }

    // per bone, the box of every vertex it weights, grown point by point like godot does. unused bones get a negative size
    private static global::Godot.Collections.Array? BoneBounds(Vector3[] positions, int[] bones, float[] weights, int n, int total)
    {
        var boxes = new Aabb[total];
        for (int b = 0; b < total; b++)
            boxes[b] = new Aabb(Vector3.Zero, new Vector3(-1f, -1f, -1f));
        bool any = false;
        for (int k = 0; k < n; k++)
        {
            var v = positions[k];
            for (int j = 0; j < 4; j++)
            {
                if (weights[k * 4 + j] == 0f)
                    continue;
                int bone = bones[k * 4 + j];
                if (boxes[bone].Size.X < 0f)
                {
                    boxes[bone] = new Aabb(v, new Vector3(SmallAxis, SmallAxis, SmallAxis));
                    any = true;
                }
                else
                {
                    boxes[bone] = UISurfacePacker.ExpandTo(boxes[bone], v);
                }
            }
        }
        if (!any)
            return null;
        var array = new global::Godot.Collections.Array();
        for (int b = 0; b < total; b++)
            array.Add(boxes[b]);
        return array;
    }

    // AABB::merge_with
    private static Aabb Merge(Aabb a, Aabb b)
    {
        var begin1 = a.Position;
        var begin2 = b.Position;
        var end1 = a.Size + begin1;
        var end2 = b.Size + begin2;
        var min = new Vector3(begin1.X < begin2.X ? begin1.X : begin2.X, begin1.Y < begin2.Y ? begin1.Y : begin2.Y, begin1.Z < begin2.Z ? begin1.Z : begin2.Z);
        var max = new Vector3(end1.X > end2.X ? end1.X : end2.X, end1.Y > end2.Y ? end1.Y : end2.Y, end1.Z > end2.Z ? end1.Z : end2.Z);
        return new Aabb(min, max - min);
    }

    // levels in distance order, each its index list in the surface's index size. one not smaller than the surface
    // itself or at no distance gets left out, same as godot does
    private static global::Godot.Collections.Array? Lods(MeshSurfaceLods levels, int indexCount, int n, bool wide)
    {
        var kept = new SortedDictionary<double, int[]>();
        for (int i = 0; i < levels.Sizes.Length && i < levels.Indices.Length; i++)
        {
            var indices = levels.Indices[i];
            if (indices == null || indices.Length == 0)
                continue;
            double key = levels.Sizes[i];
            if (double.IsNaN(key))
                return null;
            kept[key] = indices;
        }
        var array = new global::Godot.Collections.Array();
        foreach (var (key, indices) in kept)
        {
            float distance = (float)key;
            if (distance <= 0f || indices.Length >= indexCount)
                continue;
            var bytes = new byte[indices.Length * (wide ? 4 : 2)];
            for (int i = 0; i < indices.Length; i++)
            {
                if (wide)
                    WriteUInt(bytes, i * 4, indices[i]);
                else
                    UISurfacePacker.WriteUShort(bytes, i * 2, indices[i]);
            }
            array.Add(distance);
            array.Add(bytes);
        }
        if (array.Count == 0)
        {
            array.Dispose();
            return null;
        }
        return array;
    }

    private static void WriteUInt(byte[] into, int at, int value)
    {
        into[at] = (byte)value;
        into[at + 1] = (byte)(value >> 8);
        into[at + 2] = (byte)(value >> 16);
        into[at + 3] = (byte)(value >> 24);
    }

    // a bodys blend shapes run to a hundred fucking MB so past a few MB a buffer is used once and let go, not kept per thread
    private const int KeptBytes = 4 << 20;

    private static T[] Grow<T>(ref T[] buffer, int length)
    {
        if (buffer.Length >= length)
            return buffer;
        var made = new T[Math.Max(length, buffer.Length + buffer.Length / 2)];
        if ((long)made.Length * System.Runtime.CompilerServices.Unsafe.SizeOf<T>() <= KeptBytes)
            buffer = made;
        return made;
    }

    // SELF CHECK AGAINST GODOT
    // samples covering every channel set the hooks hand over, packed here and by godot from the same arrays. every field
    // godot keeps has to match bit for bit and then the one-call build has to hold the same. main thread, once
    private static bool Check(out string why)
    {
        _state = 3;
        try
        {
            if (!ReadVersionBits(out why))
                return false;
            foreach (var sample in Samples())
            {
                using var reference = Reference(sample);
                using var theirs = reference.Get(_surfacesName!).AsGodotArray();
                var ours = new List<global::Godot.Collections.Dictionary>();
                try
                {
                    foreach (var surface in sample.Surfaces)
                    {
                        var packed = Pack(surface);
                        if (packed == null)
                        {
                            why = $"{sample.Name}: not packed";
                            return false;
                        }
                        ours.Add(packed);
                    }
                    if (theirs.Count != ours.Count)
                    {
                        why = $"{sample.Name}: Godot made {theirs.Count} surfaces, wanted {ours.Count}";
                        return false;
                    }
                    for (int i = 0; i < ours.Count; i++)
                    {
                        using var godot = theirs[i].AsGodotDictionary();
                        if (!Same(ours[i], godot, out why))
                        {
                            why = $"{sample.Name} surface {i}: {why}";
                            return false;
                        }
                    }
                    using var built = Build(ours, sample.ShapeNames);
                    if (built == null)
                    {
                        why = $"{sample.Name}: the packed surfaces made no mesh";
                        return false;
                    }
                    using var held = built.Get(_surfacesName!).AsGodotArray();
                    for (int i = 0; i < held.Count; i++)
                    {
                        using var godot = theirs[i].AsGodotDictionary();
                        using var again = held[i].AsGodotDictionary();
                        if (!Same(again, godot, out why))
                        {
                            why = $"{sample.Name} surface {i} after the one-call build: {why}";
                            return false;
                        }
                    }
                    if (built.GetBlendShapeCount() != reference.GetBlendShapeCount()
                        || RenderingServer.MeshGetBlendShapeCount(built.GetRid()) != RenderingServer.MeshGetBlendShapeCount(reference.GetRid())
                        || built.BlendShapeMode != reference.BlendShapeMode || !SameAabb(built.GetAabb(), reference.GetAabb()))
                    {
                        why = $"{sample.Name}: blend shapes or bounds differ after the one-call build";
                        return false;
                    }
                }
                finally
                {
                    Release(ours);
                }
            }
            why = "";
            return true;
        }
        finally
        {
            if (_state == 3)
                _state = 2;
        }
    }

    // the format version bits Godot stamps on a surface it packs
    private static bool ReadVersionBits(out string why)
    {
        using var mesh = new ArrayMesh();
        using var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { Vector3.Zero, Vector3.Right, Vector3.Up };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2 };
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods, 0);
        using var surfaces = mesh.Get(_surfacesName!).AsGodotArray();
        if (surfaces.Count != 1)
        {
            why = "the version sample made no surface";
            return false;
        }
        using var first = surfaces[0].AsGodotDictionary();
        _versionBits = first["format"].AsInt64() & ~ChannelMask;
        _writesUVScale = first.ContainsKey("uv_scale");
        why = "";
        return true;
    }

    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> NoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary NoLods = new();

    private sealed class SampleMesh
    {
        public string Name = "";
        public List<SurfaceArrays> Surfaces = new();
        public string[]? ShapeNames;
    }

    // what the hooks would hand AddSurfaceFromArrays for the same surfaces
    private static ArrayMesh Reference(SampleMesh sample)
    {
        var mesh = new ArrayMesh();
        if (sample.ShapeNames != null)
        {
            mesh.BlendShapeMode = Mesh.BlendShapeMode.Relative;
            foreach (var name in sample.ShapeNames)
                mesh.AddBlendShape(name);
        }
        for (int si = 0; si < sample.Surfaces.Count; si++)
        {
            var s = sample.Surfaces[si];
            using var arrays = new global::Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = s.Vertex;
            if (s.Normal != null)
                arrays[(int)Mesh.ArrayType.Normal] = s.Normal;
            if (s.Tangent != null)
                arrays[(int)Mesh.ArrayType.Tangent] = s.Tangent;
            if (s.Color != null)
                arrays[(int)Mesh.ArrayType.Color] = s.Color;
            if (s.UV != null)
                arrays[(int)Mesh.ArrayType.TexUV] = s.UV;
            if (s.UV2 != null)
                arrays[(int)Mesh.ArrayType.TexUV2] = s.UV2;
            if (s.Custom1 != null)
                arrays[(int)Mesh.ArrayType.Custom1] = s.Custom1;
            if (s.Bones != null)
                arrays[(int)Mesh.ArrayType.Bones] = s.Bones;
            if (s.Weights != null)
                arrays[(int)Mesh.ArrayType.Weights] = s.Weights;
            arrays[(int)Mesh.ArrayType.Index] = s.Index.AsSpan(0, s.IndexCount).ToArray();
            using var lods = s.Lods?.ToGodot();
            if (s.Shapes == 0)
            {
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, lods ?? NoLods, (Mesh.ArrayFormat)s.Flags);
                continue;
            }
            var shapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var deltas = new Vector3[s.Count];
            for (int shape = 0; shape < s.Shapes; shape++)
            {
                var one = new global::Godot.Collections.Array();
                one.Resize((int)Mesh.ArrayType.Max);
                var (normal, tangent) = s.Shape!(shape, deltas);
                one[(int)Mesh.ArrayType.Vertex] = deltas;
                if (s.Normal != null)
                    one[(int)Mesh.ArrayType.Normal] = normal ?? s.Normal;
                if (s.Tangent != null)
                    one[(int)Mesh.ArrayType.Tangent] = tangent ?? s.Tangent;
                shapes.Add(one);
            }
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes, lods ?? NoLods, (Mesh.ArrayFormat)s.Flags);
            foreach (var one in shapes)
                one.Dispose();
            ((global::Godot.Collections.Array)shapes).Dispose();
        }
        return mesh;
    }

    private static IEnumerable<SampleMesh> Samples()
    {
        // a static model surface with every channel and LOD levels out of order. Godot moans with an error for a
        // level it drops so none is given here
        var everything = new SampleMesh { Name = "every channel" };
        everything.Surfaces.Add(Surface(10, normals: true, tangents: true, colors: true, uvs: 2, custom: true, bones: false,
            lods: new MeshSurfaceLods { Sizes = new[] { 0.5f, 2.25f, 0.125f }, Indices = new[] { new[] { 0, 1, 2 }, Tri(12), new[] { 3, 4, 5, 5, 4, 3 } } }));
        everything.Surfaces.Add(Surface(7, normals: true, tangents: true, colors: false, uvs: 1, custom: false, bones: false, lods: null));
        yield return everything;

        // normals with no tangents which godot makes, no normals at all, one point, a flat axis
        var bare = new SampleMesh { Name = "normals, no tangents" };
        bare.Surfaces.Add(Surface(9, normals: true, tangents: false, colors: false, uvs: 0, custom: false, bones: false, lods: null));
        bare.Surfaces.Add(Surface(6, normals: false, tangents: false, colors: true, uvs: 1, custom: false, bones: false, lods: null));
        bare.Surfaces.Add(Flat());
        yield return bare;

        // a skinned surface with blend shapes, zero weights and repeated bones
        var skinned = new SampleMesh { Name = "skinned with shapes", ShapeNames = new[] { "a", "b", "a" } };
        foreach (int count in new[] { 10, 8 })
        {
            var s = Surface(count, normals: true, tangents: count == 10, colors: false, uvs: 2, custom: count == 8, bones: true, lods: null);
            var deltas = new Vector3[3][];
            for (int shape = 0; shape < 3; shape++)
            {
                deltas[shape] = new Vector3[count];
                for (int k = 0; k < count; k++)
                    deltas[shape][k] = shape == 1 && k % 3 == 0 ? Vector3.Zero : new Vector3(0.013f * (k + 1) * (shape - 1), -0.0071f * k, 3.5f * shape - k * 0.25f);
            }
            s.Shapes = 3;
            var normals = (Vector3[])s.Normal!.Clone();
            normals[1] = Vector3.Right;
            var tangents = (float[]?)s.Tangent?.Clone();
            if (tangents != null)
                tangents[0] = -0.35f;
            s.Shape = (shape, into) =>
            {
                Array.Copy(deltas[shape], into, count);
                return (shape == 0 ? normals : null, shape == 1 ? tangents : null);
            };
            skinned.Surfaces.Add(s);
        }
        yield return skinned;

        // the index size switch, 65536 vertices still 16 bits, 65537 takes 32
        var big = new SampleMesh { Name = "index sizes" };
        foreach (int count in new[] { 65536, 65537 })
        {
            var s = Surface(count, normals: true, tangents: true, colors: false, uvs: 1, custom: false, bones: true, lods: null);
            s.Index = new[] { 0, count - 1, count / 2, 1, count - 2, 7 };
            s.IndexCount = 6;
            s.Lods = new MeshSurfaceLods { Sizes = new[] { 1.5f }, Indices = new[] { new[] { count - 1, 0, 1 } } };
            big.Surfaces.Add(s);
        }
        yield return big;
    }

    private static int[] Tri(int n)
    {
        var t = new int[n];
        for (int i = 0; i < n; i++)
            t[i] = (i * 7 + 3) % 10;
        return t;
    }

    private static SurfaceArrays Flat()
    {
        return new SurfaceArrays
        {
            Count = 4,
            Vertex = new[] { new Vector3(1f, 0f, 3f), new Vector3(1f, -0f, 3f), new Vector3(1f, 5f, -0f), new Vector3(1f, 2f, 0f) },
            Normal = new[] { Vector3.Up, Vector3.Up, new Vector3(0f, 0f, 0f), new Vector3(-0f, 0f, -1f) },
            Tangent = new[] { 1f, 0f, 0f, 1f, 1f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, -1f },
            Index = new[] { 0, 1, 2, 3, 3, 3 },
            IndexCount = 6,
        };
    }

    private static SurfaceArrays Surface(int count, bool normals, bool tangents, bool colors, int uvs, bool custom, bool bones, MeshSurfaceLods? lods)
    {
        var s = new SurfaceArrays { Count = count, Vertex = new Vector3[count] };
        if (normals) s.Normal = new Vector3[count];
        if (tangents) s.Tangent = new float[count * 4];
        if (colors) s.Color = new Color[count];
        if (uvs > 0) s.UV = new Vector2[count];
        if (uvs > 1) s.UV2 = new Vector2[count];
        if (custom)
        {
            s.Custom1 = new float[count * 4];
            s.Flags = Custom1Format;
        }
        if (bones)
        {
            s.Bones = new int[count * 4];
            s.Weights = new float[count * 4];
        }
        for (int k = 0; k < count; k++)
        {
            int m = k % 10;
            s.Vertex[k] = new Vector3(-0.0013f * (m + 1) + k * 1e-5f, 2.5f - m * 431.27f, 0.3333333f * m - (k & 7));
            if (normals)
            {
                s.Normal![k] = m switch
                {
                    0 => new Vector3(0f, 0f, -1f),
                    1 => new Vector3(0.267f, -0.535f, 0.802f),
                    2 => new Vector3(-0.6f, 0f, -0.8f),
                    3 => new Vector3(5f, 3f, -2f),
                    4 => new Vector3(-0.0001f, 0.9999f, 0.0001f),
                    5 => new Vector3(0.577f, 0.577f, -0.577f),
                    6 => new Vector3(0f, -1f, 0f),
                    7 => new Vector3(-0.3f, -0.4f, -0.5f),
                    8 => new Vector3(1f, 0f, 0f),
                    _ => new Vector3(0f, 0f, 0f),
                };
            }
            if (tangents)
            {
                float[] t = m switch
                {
                    0 => new[] { 1f, 0f, 0f, -1f },
                    1 => new[] { 0.8f, 0.6f, 0f, 1f },
                    2 => new[] { 0f, 0f, 1f, -1f },
                    3 => new[] { -2f, 0.5f, 0.25f, 0f },
                    4 => new[] { 0f, 1f, 0f, -1f },
                    5 => new[] { -0.7f, -0.7f, 0.1f, 1f },
                    6 => new[] { 0f, 0f, -1f, 1f },
                    7 => new[] { 0.3f, -0.9f, -0.2f, -1f },
                    8 => new[] { -1f, 0f, 0f, 1f },
                    _ => new[] { 0f, 0f, 0f, 0f },
                };
                Array.Copy(t, 0, s.Tangent!, k * 4, 4);
            }
            if (colors)
                s.Color![k] = new Color(0.5f + 0.05f * m, 1.2f - 0.2f * m, 0.0039215f * m, 0.999f - 0.1f * m);
            if (uvs > 0)
                s.UV![k] = new Vector2(0.1234567f * m - 0.5f, 2.125f - 0.75f * m);
            if (uvs > 1)
                s.UV2![k] = new Vector2(9f - m, 0.02f * m);
            if (custom)
            {
                for (int c = 0; c < 4; c++)
                    s.Custom1![k * 4 + c] = (c - 1.5f) * (m + 0.25f);
            }
            if (bones)
            {
                for (int j = 0; j < 4; j++)
                {
                    s.Bones![k * 4 + j] = j == 3 ? 0 : (m * 3 + j * 5) % 12;
                    s.Weights![k * 4 + j] = j switch { 0 => 0.61f - 0.01f * m, 1 => m % 4 == 0 ? 0f : 0.3f, 2 => 0.09f + 0.001f * m, _ => 0f };
                }
            }
        }
        int triangles = Math.Max(1, count / 2);
        s.Index = new int[triangles * 3];
        for (int t = 0; t < triangles; t++)
        {
            s.Index[t * 3] = t % count;
            s.Index[t * 3 + 1] = (t * 3 + 1) % count;
            s.Index[t * 3 + 2] = (t * 5 + 2) % count;
        }
        s.IndexCount = s.Index.Length;
        s.Lods = lods;
        return s;
    }

    private static bool Same(global::Godot.Collections.Dictionary ours, global::Godot.Collections.Dictionary theirs, out string why)
    {
        foreach (var key in theirs.Keys)
        {
            string name = key.AsString();
            var value = theirs[key];
            if (!ours.ContainsKey(key))
            {
                if (IsEmpty(value))
                    continue;
                why = $"Godot keeps '{name}', the packing has none";
                return false;
            }
            if (!SameValue(ours[key], value))
            {
                why = $"'{name}' differs";
                return false;
            }
        }
        foreach (var key in ours.Keys)
        {
            if (!theirs.ContainsKey(key) && !IsEmpty(ours[key]))
            {
                why = $"the packing writes '{key.AsString()}', Godot keeps none";
                return false;
            }
        }
        why = "";
        return true;
    }

    private static bool IsEmpty(Variant value) => value.VariantType switch
    {
        global::Godot.Variant.Type.Nil => true,
        global::Godot.Variant.Type.PackedByteArray => value.AsByteArray().Length == 0,
        global::Godot.Variant.Type.Array => value.AsGodotArray().Count == 0,
        global::Godot.Variant.Type.Dictionary => value.AsGodotDictionary().Count == 0,
        _ => false,
    };

    // bit for bit, bytes, integers, every float of a box or a levels distance
    private static bool SameValue(Variant a, Variant b)
    {
        if (a.VariantType == global::Godot.Variant.Type.PackedByteArray && b.VariantType == global::Godot.Variant.Type.PackedByteArray)
            return a.AsByteArray().AsSpan().SequenceEqual(b.AsByteArray());
        if (a.VariantType == global::Godot.Variant.Type.Aabb && b.VariantType == global::Godot.Variant.Type.Aabb)
            return SameAabb(a.AsAabb(), b.AsAabb());
        if (IsInteger(a) && IsInteger(b))
            return a.AsInt64() == b.AsInt64();
        if (a.VariantType == global::Godot.Variant.Type.Float && b.VariantType == global::Godot.Variant.Type.Float)
            return BitConverter.DoubleToInt64Bits(a.AsDouble()) == BitConverter.DoubleToInt64Bits(b.AsDouble());
        if (a.VariantType == global::Godot.Variant.Type.Vector4 && b.VariantType == global::Godot.Variant.Type.Vector4)
        {
            var x = a.AsVector4();
            var y = b.AsVector4();
            return Bits(x.X, y.X) && Bits(x.Y, y.Y) && Bits(x.Z, y.Z) && Bits(x.W, y.W);
        }
        if (a.VariantType == global::Godot.Variant.Type.Array && b.VariantType == global::Godot.Variant.Type.Array)
        {
            using var x = a.AsGodotArray();
            using var y = b.AsGodotArray();
            if (x.Count != y.Count)
                return false;
            for (int i = 0; i < x.Count; i++)
            {
                if (!SameValue(x[i], y[i]))
                    return false;
            }
            return true;
        }
        return false;
    }

    private static bool IsInteger(Variant v) => v.VariantType is global::Godot.Variant.Type.Int or global::Godot.Variant.Type.Bool;

    private static bool SameAabb(Aabb x, Aabb y)
        => Bits(x.Position.X, y.Position.X) && Bits(x.Position.Y, y.Position.Y) && Bits(x.Position.Z, y.Position.Z)
           && Bits(x.Size.X, y.Size.X) && Bits(x.Size.Y, y.Size.Y) && Bits(x.Size.Z, y.Size.Z);

    private static bool Bits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
}
