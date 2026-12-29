// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using Helio.UI;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

// packs on the canvas worker, android waits for main to allocate the gpu buffers
// has to match the hooks SurfaceSubset split and AABB rule and godots 16 bit octahedral normal and tangent
// packing. checked once before switching on, an unsupported layout uses the hook upload - xlinka
#nullable enable
internal sealed class UISurfacePacker : IChunkMeshBuilder
{
    private const long VertexBit = 1L << (int)Mesh.ArrayType.Vertex;
    private const long NormalBit = 1L << (int)Mesh.ArrayType.Normal;
    private const long TangentBit = 1L << (int)Mesh.ArrayType.Tangent;
    private const long ColorBit = 1L << (int)Mesh.ArrayType.Color;
    private const long UVBit = 1L << (int)Mesh.ArrayType.TexUV;
    private const long UV2Bit = 1L << (int)Mesh.ArrayType.TexUV2;
    private const long IndexBit = 1L << (int)Mesh.ArrayType.Index;
    private const long ChannelMask = (1L << (int)Mesh.ArrayType.Max) - 1L;

    // 16-bit indices, the only index layout the check covers. a bigger surface goes to the hook
    private const int MaxSurfaceVertices = 65535;
    private const int MaxSurfaces = 256;

    private static bool _installTried;
    private static StringName? _surfacesName;

    // the bits past the channel bits godot sticks on a surface it made, the format version, read off the sample
    private long _formatExtra;
    private Vector4 _uvScale;
    private bool _writesUVScale;

    public static void Install()
    {
        if (_installTried)
            return;
        _installTried = true;
        try
        {
            _surfacesName = new StringName("_surfaces");
            var packer = new UISurfacePacker();
            if (packer.Check(out string why))
                SurfacePacking.Builder ??= packer;
            else
                LumoraLogger.Warn($"UISurfacePacker: off, UI meshes upload on the main thread ({why})");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"UISurfacePacker: off, UI meshes upload on the main thread ({ex.Message})");
        }
    }

    public void Drop(object built)
    {
        if (built is PreparedSurfaces prepared)
            prepared.Dispose();
        else if (built is ArrayMesh mesh)
        {
            if (OS.GetThreadCallerId() == OS.GetMainThreadId())
                mesh.Dispose();
            else
                MainThreadWork.Post("UI mesh release", mesh.Dispose);
        }
    }

    private sealed class PreparedSurfaces : IDisposable
    {
        private global::Godot.Collections.Array? _surfaces;

        public PreparedSurfaces(global::Godot.Collections.Array surfaces) => _surfaces = surfaces;

        public global::Godot.Collections.Array? Take() => System.Threading.Interlocked.Exchange(ref _surfaces, null);

        public void Dispose() => Take()?.Dispose();
    }

    internal static ArrayMesh? Materialize(object? built)
    {
        if (built is ArrayMesh mesh)
            return mesh;
        if (built is not PreparedSurfaces prepared)
            return null;
        using var surfaces = prepared.Take();
        if (surfaces == null)
            return null;
        try
        {
            return CreateMesh(surfaces);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"UISurfacePacker: packed upload failed, rebuilding the mesh: {ex.Message}");
            return null;
        }
    }

    private static ArrayMesh? CreateMesh(global::Godot.Collections.Array surfaces)
    {
        var mesh = new ArrayMesh();
        try
        {
            mesh.Set(_surfacesName!, surfaces);
            if (mesh.GetSurfaceCount() == surfaces.Count)
                return mesh;
        }
        catch
        {
            mesh.Dispose();
            throw;
        }
        mesh.Dispose();
        return null;
    }

    [ThreadStatic] private static Scratch? _scratch;

    private sealed class Scratch
    {
        public readonly SurfaceSubset Subset = new();
        public byte[] Vertex = Array.Empty<byte>();
        public byte[] Attribute = Array.Empty<byte>();
        public byte[] Index = Array.Empty<byte>();
    }

    public object? Build(PhosMesh mesh, IReadOnlyList<PhosTriangleSubmesh> order)
    {
        if (!Covers(mesh) || order.Count == 0 || order.Count > MaxSurfaces)
            return null;
        var scratch = _scratch ??= new Scratch();
        scratch.Subset.Reset(mesh.VertexCount);
        var surfaces = new global::Godot.Collections.Array();
        bool transferred = false;
        try
        {
            for (int i = 0; i < order.Count; i++)
            {
                var surface = Pack(mesh, order[i], scratch);
                if (surface == null)
                    return null;
                surfaces.Add(surface);
                surface.Dispose();
            }
            if (OperatingSystem.IsAndroid())
            {
                var prepared = new PreparedSurfaces(surfaces);
                transferred = true;
                return prepared;
            }
            return CreateMesh(surfaces);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (!transferred)
                surfaces.Dispose();
        }
    }

    // the channels the hook would upload for this mesh, and nothing the packing here doesn't write
    private static bool Covers(PhosMesh mesh)
    {
        int n = mesh.VertexCount;
        // normals ride with tangents in one stream, a mesh with one and not the other is a layout the check never saw
        if (n <= 0 || mesh.HasNormals != mesh.HasTangents || mesh.UVChannelCount > 2)
            return false;
        if (mesh.HasNormals && (mesh.RawNormals.Length < n || mesh.RawTangents.Length < n))
            return false;
        if (mesh.RawUV2s.Length > 0 || mesh.RawUV3s.Length > 0)
            return false;
        if (mesh.HasColors && mesh.RawColors.Length < n)
            return false;
        if (mesh.HasUV0s && mesh.RawUV0s.Length < n)
            return false;
        if (mesh.HasUV1s && mesh.RawUV1s.Length < n)
            return false;
        var positions = mesh.RawPositions;
        for (int i = 0; i < n; i++)
        {
            var p = positions[i];
            if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z))
                return false;
        }
        return true;
    }

    private global::Godot.Collections.Dictionary? Pack(PhosMesh mesh, PhosTriangleSubmesh submesh, Scratch scratch)
    {
        int vertexCount = mesh.VertexCount;
        int count = submesh.IndexCount;
        var indices = submesh.RawIndices;
        if (indices == null || count <= 0 || count > indices.Length)
            return null;
        for (int i = 0; i < count; i++)
        {
            if ((uint)indices[i] >= (uint)vertexCount)
                return null;
        }

        bool part = scratch.Subset.Take(indices, count);
        ReadOnlySpan<int> used = part ? scratch.Subset.Vertices : default;
        int n = part ? used.Length : vertexCount;
        if (n > MaxSurfaceVertices)
            return null;

        bool colors = mesh.HasColors;
        bool uv0 = mesh.HasUV0s;
        bool uv1 = mesh.HasUV1s;
        bool normals = mesh.HasNormals;
        int stride = (colors ? 4 : 0) + (uv0 ? 8 : 0) + (uv1 ? 8 : 0);
        // positions for every vertex first, then a normal and a tangent per vertex, 16-bit octahedral pairs
        int vertexBytes = n * (normals ? 20 : 12);

        var vertex = Grow(ref scratch.Vertex, vertexBytes);
        var attribute = Grow(ref scratch.Attribute, n * stride);
        var index = Grow(ref scratch.Index, count * 2);

        var positions = mesh.RawPositions;
        var rawColors = mesh.RawColors;
        var rawUV0 = uv0 ? mesh.RawUV0s : null;
        var rawUV1 = uv1 ? mesh.RawUV1s : null;
        var rawNormals = normals ? mesh.RawNormals : null;
        var rawTangents = normals ? mesh.RawTangents : null;
        Aabb aabb = default;
        for (int k = 0; k < n; k++)
        {
            int v = part ? used[k] : k;
            var p = positions[v];
            WriteFloat(vertex, k * 12, p.x);
            WriteFloat(vertex, k * 12 + 4, p.y);
            WriteFloat(vertex, k * 12 + 8, p.z);
            aabb = k == 0 ? new Aabb(new Vector3(p.x, p.y, p.z), Vector3.Zero) : ExpandTo(aabb, new Vector3(p.x, p.y, p.z));
            if (normals)
            {
                int nt = n * 12 + k * 8;
                var normal = rawNormals![v];
                Octahedral(normal.x, normal.y, normal.z, out float ox, out float oy);
                WriteUShort(vertex, nt, Unorm16(ox));
                WriteUShort(vertex, nt + 2, Unorm16(oy));
                var tangent = rawTangents![v];
                OctahedralTangent(tangent.x, tangent.y, tangent.z, tangent.w, out float tx, out float ty);
                int ex = Unorm16(tx), ey = Unorm16(ty);
                // godots own sanitising, (0, 1) decodes like (1, 1) but trips its compression detection ffs
                if (ex == 0 && ey == 65535)
                    ex = 65535;
                WriteUShort(vertex, nt + 4, ex);
                WriteUShort(vertex, nt + 6, ey);
            }

            int at = k * stride;
            if (colors)
            {
                var c = rawColors[v];
                attribute[at] = Unorm8(c.r);
                attribute[at + 1] = Unorm8(c.g);
                attribute[at + 2] = Unorm8(c.b);
                attribute[at + 3] = Unorm8(c.a);
                at += 4;
            }
            if (uv0)
            {
                var uv = rawUV0![v];
                WriteFloat(attribute, at, uv.x);
                WriteFloat(attribute, at + 4, uv.y);
                at += 8;
            }
            if (uv1)
            {
                var uv = rawUV1![v];
                WriteFloat(attribute, at, uv.x);
                WriteFloat(attribute, at + 4, uv.y);
            }
        }

        if (!PadFlat(ref aabb))
            return null;

        if (part)
        {
            var remapped = scratch.Subset.Indices;
            for (int i = 0; i < count; i++)
                WriteUShort(index, i * 2, remapped[i]);
        }
        else
        {
            for (int i = 0; i < count; i++)
                WriteUShort(index, i * 2, indices[i]);
        }

        long format = VertexBit | IndexBit | (normals ? NormalBit | TangentBit : 0) | (colors ? ColorBit : 0) | (uv0 ? UVBit : 0)
            | (uv1 ? UV2Bit : 0) | _formatExtra;
        var d = new global::Godot.Collections.Dictionary();
        d["format"] = format;
        d["primitive"] = (int)Mesh.PrimitiveType.Triangles;
        using (var data = Variant.CreateFrom(vertex.AsSpan(0, vertexBytes)))
            d["vertex_data"] = data;
        d["vertex_count"] = n;
        if (stride > 0)
        {
            using var data = Variant.CreateFrom(attribute.AsSpan(0, n * stride));
            d["attribute_data"] = data;
        }
        d["aabb"] = aabb;
        if (_writesUVScale)
            d["uv_scale"] = _uvScale;
        using (var data = Variant.CreateFrom(index.AsSpan(0, count * 2)))
            d["index_data"] = data;
        d["index_count"] = count;
        return d;
    }

    // bounds godot culls the surface by, float for float, grown from the first vertex with AABB::expand_to and a flat
    // axis given CMP_EPSILON. an axis thinner than that but not flat is a case the check never saw so the hook takes it
    private const float FlatAxis = 0.00001f;

    private static bool PadFlat(ref Aabb box)
    {
        var size = box.Size;
        if (size.X > 0f && size.X < FlatAxis || size.Y > 0f && size.Y < FlatAxis || size.Z > 0f && size.Z < FlatAxis)
            return false;
        if (size.X == 0f) size.X = FlatAxis;
        if (size.Y == 0f) size.Y = FlatAxis;
        if (size.Z == 0f) size.Z = FlatAxis;
        box.Size = size;
        return true;
    }

    internal static Aabb ExpandTo(Aabb box, Vector3 p)
    {
        var begin = box.Position;
        var end = box.Position + box.Size;
        if (p.X < begin.X) begin.X = p.X;
        if (p.Y < begin.Y) begin.Y = p.Y;
        if (p.Z < begin.Z) begin.Z = p.Z;
        if (p.X > end.X) end.X = p.X;
        if (p.Y > end.Y) end.Y = p.Y;
        if (p.Z > end.Z) end.Z = p.Z;
        return new Aabb(begin, end - begin);
    }

    // Vector3::octahedron_encode float for float. a zero vector divides to NaN and lands on 0 same as godots
    internal static void Octahedral(float x, float y, float z, out float ox, out float oy)
    {
        float sum = MathF.Abs(x) + MathF.Abs(y) + MathF.Abs(z);
        x /= sum;
        y /= sum;
        z /= sum;
        if (z >= 0f)
        {
            ox = x;
            oy = y;
        }
        else
        {
            ox = (1f - MathF.Abs(y)) * (x >= 0f ? 1f : -1f);
            oy = (1f - MathF.Abs(x)) * (y >= 0f ? 1f : -1f);
        }
        ox = ox * 0.5f + 0.5f;
        oy = oy * 0.5f + 0.5f;
    }

    // Vector3::octahedron_tangent_encode, bitangent sign folded into the second half of y
    internal static void OctahedralTangent(float x, float y, float z, float sign, out float ox, out float oy)
    {
        const float bias = 1f / 32767f;
        Octahedral(x, y, z, out ox, out oy);
        oy = oy > bias ? oy : bias;
        oy = oy * 0.5f + 0.5f;
        oy = sign >= 0f ? oy : 1f - oy;
    }

    // (uint16_t)CLAMP(v * 65535, 0, 65535), truncated, NaN to 0
    internal static int Unorm16(float value)
    {
        float scaled = value * 65535f;
        if (float.IsNaN(scaled))
            return 0;
        return scaled < 0f ? 0 : scaled > 65535f ? 65535 : (int)scaled;
    }

    // truncated, as Godot writes an 8-bit colour channel
    internal static byte Unorm8(float value)
    {
        double scaled = value * 255.0;
        return scaled < 0.0 ? (byte)0 : scaled > 255.0 ? (byte)255 : double.IsNaN(scaled) ? (byte)0 : (byte)scaled;
    }

    internal static void WriteFloat(byte[] into, int at, float value)
        => BitConverter.TryWriteBytes(into.AsSpan(at, 4), value);

    internal static void WriteUShort(byte[] into, int at, int value)
    {
        into[at] = (byte)value;
        into[at + 1] = (byte)(value >> 8);
    }

    private static byte[] Grow(ref byte[] buffer, int length)
    {
        if (buffer.Length < length)
            buffer = new byte[Math.Max(length, buffer.Length + buffer.Length / 2)];
        return buffer;
    }

    // THE CHECK
    // a sample with every channel set, out of order and run-shaped subsets and a whole-buffer surface, packed here and
    // by godot from the arrays the hook would hand it. every field godot keeps has to match. main thread, once
    private bool Check(out string why)
    {
        var sample = Sample();
        foreach (bool normals in new[] { false, true })
            foreach (bool colors in new[] { true, false })
                foreach (int uvs in new[] { 0, 1, 2 })
                {
                    var mesh = SampleMesh(sample, colors, uvs, normals);
                    var order = new List<PhosTriangleSubmesh>();
                    foreach (var submesh in mesh.Submeshes)
                        order.Add((PhosTriangleSubmesh)submesh);

                    using var reference = Reference(mesh, order);
                    using var godotSurfaces = reference.Get(_surfacesName!).AsGodotArray();
                    if (godotSurfaces.Count != order.Count)
                    {
                        why = $"sample made {godotSurfaces.Count} surfaces, wanted {order.Count}";
                        return false;
                    }

                    using (var first = godotSurfaces[0].AsGodotDictionary())
                    {
                        long format = first["format"].AsInt64();
                        long extra = format & ~ChannelMask;
                        if (colors && uvs == 0 && !normals)
                            _formatExtra = extra;
                        else if (extra != _formatExtra)
                        {
                            why = $"format bits {extra:X} for one channel set, {_formatExtra:X} for another";
                            return false;
                        }
                        _writesUVScale = first.ContainsKey("uv_scale");
                        if (_writesUVScale)
                            _uvScale = first["uv_scale"].AsVector4();
                    }

                    var scratch = new Scratch();
                    scratch.Subset.Reset(mesh.VertexCount);
                    for (int i = 0; i < order.Count; i++)
                    {
                        using var ours = Pack(mesh, order[i], scratch);
                        using var theirs = godotSurfaces[i].AsGodotDictionary();
                        if (ours == null)
                        {
                            why = $"sample surface {i} not packed";
                            return false;
                        }
                        if (!Same(ours, theirs, out why))
                        {
                            why = $"normals {normals} colors {colors} uvs {uvs} surface {i}: {why}";
                            return false;
                        }
                    }

                    // and the one-call path takes the result whole
                    var built = Build(mesh, order) as ArrayMesh;
                    if (built == null)
                    {
                        why = $"normals {normals} colors {colors} uvs {uvs}: the packed sample made no mesh";
                        return false;
                    }
                    int got = built.GetSurfaceCount();
                    built.Dispose();
                    if (got != order.Count)
                    {
                        why = $"packed sample made {got} surfaces";
                        return false;
                    }
                }
        why = "";
        return true;
    }

    // where the first differing byte sits, so the log line shows which channel the packing got wrong
    private static string FirstDifference(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            if (a[i] != b[i])
                return $"byte {i}: {a[i]} vs {b[i]}";
        }
        return $"lengths {a.Length} vs {b.Length}";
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
            var mine = ours[key];
            if (!SameValue(mine, value))
            {
                string where = mine.VariantType == global::Godot.Variant.Type.PackedByteArray && value.VariantType == global::Godot.Variant.Type.PackedByteArray
                    ? ", " + FirstDifference(mine.AsByteArray(), value.AsByteArray())
                    : "";
                why = $"'{name}' differs ({Describe(mine)} vs {Describe(value)}{where})";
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

    private static bool SameValue(Variant a, Variant b)
    {
        if (a.VariantType == global::Godot.Variant.Type.PackedByteArray && b.VariantType == global::Godot.Variant.Type.PackedByteArray)
            return a.AsByteArray().AsSpan().SequenceEqual(b.AsByteArray());
        if (a.VariantType == global::Godot.Variant.Type.Aabb && b.VariantType == global::Godot.Variant.Type.Aabb)
        {
            var x = a.AsAabb();
            var y = b.AsAabb();
            return Bits(x.Position, y.Position) && Bits(x.Size, y.Size);
        }
        if (IsInteger(a) && IsInteger(b))
            return a.AsInt64() == b.AsInt64();
        if (a.VariantType == global::Godot.Variant.Type.Vector4 && b.VariantType == global::Godot.Variant.Type.Vector4)
            return a.AsVector4() == b.AsVector4();
        return a.VariantType == b.VariantType && a.ToString() == b.ToString();
    }

    private static bool IsInteger(Variant v) => v.VariantType is global::Godot.Variant.Type.Int or global::Godot.Variant.Type.Bool;

    private static bool Bits(Vector3 a, Vector3 b)
        => BitConverter.SingleToInt32Bits(a.X) == BitConverter.SingleToInt32Bits(b.X)
           && BitConverter.SingleToInt32Bits(a.Y) == BitConverter.SingleToInt32Bits(b.Y)
           && BitConverter.SingleToInt32Bits(a.Z) == BitConverter.SingleToInt32Bits(b.Z);

    private static string Describe(Variant v) => v.VariantType == global::Godot.Variant.Type.PackedByteArray
        ? $"{v.AsByteArray().Length} bytes"
        : v.ToString();

    private readonly struct SampleData
    {
        public readonly float3[] Positions;
        public readonly color[] Colors;
        public readonly float2[] UV0;
        public readonly float2[] UV1;
        public readonly float3[] Normals;
        public readonly float4[] Tangents;
        public readonly int[][] Surfaces;

        public SampleData(float3[] positions, color[] colors, float2[] uv0, float2[] uv1, float3[] normals, float4[] tangents, int[][] surfaces)
        {
            Positions = positions;
            Colors = colors;
            UV0 = uv0;
            UV1 = uv1;
            Normals = normals;
            Tangents = tangents;
            Surfaces = surfaces;
        }
    }

    private static SampleData Sample()
    {
        var positions = new[]
        {
            new float3(-0.0013f, 2.5f, 0.125f), new float3(431.27f, -12.5f, 0f), new float3(0.3333333f, 0.1f, -7f),
            new float3(-250.75f, 99.99f, 0.0001f), new float3(1e-7f, -0f, 12345.678f), new float3(17f, 3.25f, -0.5f),
            new float3(10f, 20f, 0f), new float3(30.5f, 40.25f, 0f), new float3(900f, 900f, 900f), new float3(-1f, -2f, -3f),
        };
        var colors = new[]
        {
            new color(0.5f, 0.25f, 1f, 0.999f), new color(1.2f, -0.1f, 0.0039215f, 0.003f), new color(0.1f, 0.2f, 0.3f, 0.4f),
            new color(0f, 1f, 0.501961f, 0.75f), new color(0.0019f, 0.99f, 0.6666667f, 1f), new color(2f, 0.333f, 0.123f, 0.5f),
            new color(1f, 1f, 1f, 1f), new color(0f, 0f, 0f, 0f), new color(0.25f, 0.5f, 0.75f, 0.125f), new color(0.9f, 0.8f, 0.7f, 0.6f),
        };
        var uv0 = new[]
        {
            new float2(0f, 1f), new float2(0.25f, 0.75f), new float2(-1.5f, 2.125f), new float2(0.3f, 0.7f), new float2(1f, 0f),
            new float2(0.1234567f, 0.7654321f), new float2(0.5f, 0.5f), new float2(0.75f, 0.25f), new float2(1f, 1f), new float2(0f, 0f),
        };
        var uv1 = new[]
        {
            new float2(0.02f, 0f), new float2(0f, 0.5f), new float2(3f, -2f), new float2(0.001f, 0f), new float2(0.5f, 0.5f),
            new float2(9f, 8f), new float2(0f, 0f), new float2(1f, 0f), new float2(0f, 1f), new float2(0.5f, 0.25f),
        };
        var surfaces = new[]
        {
            new[] { 4, 1, 5, 1, 4, 2 },
            new[] { 0, 1, 2, 2, 3, 0 },
            new[] { 0, 1, 2, 3, 4, 5, 5, 4, 0, 6, 7, 8, 9, 8, 7 },
            new[] { 3, 3, 3 },
            new[] { 6, 7, 6 },
            new[] { 8, 2, 9, 9, 2, 1 },
        };
        var normals = new[]
        {
            new float3(0f, 0f, -1f), new float3(0f, 0f, 0f), new float3(0.267f, -0.535f, 0.802f), new float3(-0.6f, 0.0f, -0.8f),
            new float3(1f, 0f, 0f), new float3(-0.3f, -0.4f, -0.5f), new float3(0f, -1f, 0f), new float3(5f, 3f, -2f),
            new float3(-0.0001f, 0.9999f, 0.0001f), new float3(0.577f, 0.577f, -0.577f),
        };
        var tangents = new[]
        {
            new float4(1f, 0f, 0f, -1f), new float4(0f, 0f, 0f, 0f), new float4(0.8f, 0.6f, 0f, 1f), new float4(0f, 0f, 1f, -1f),
            new float4(-1f, 0f, 0f, 1f), new float4(0.3f, -0.9f, -0.2f, -1f), new float4(0f, 0f, -1f, 1f), new float4(-2f, 0.5f, 0.25f, 0f),
            new float4(0f, 1f, 0f, -1f), new float4(-0.7f, -0.7f, 0.1f, 1f),
        };
        return new SampleData(positions, colors, uv0, uv1, normals, tangents, surfaces);
    }

    private static PhosMesh SampleMesh(in SampleData sample, bool colors, int uvs, bool normals)
    {
        var mesh = new PhosMesh { HasColors = colors, HasNormals = normals, HasTangents = normals };
        if (uvs > 0)
            mesh.SetHasUV(0, true);
        if (uvs > 1)
            mesh.SetHasUV(1, true);
        mesh.IncreaseVertexCount(sample.Positions.Length);
        for (int i = 0; i < sample.Positions.Length; i++)
        {
            mesh.RawPositions[i] = sample.Positions[i];
            if (colors)
                mesh.RawColors[i] = sample.Colors[i];
            if (uvs > 0)
                mesh.RawUV0s[i] = sample.UV0[i];
            if (uvs > 1)
                mesh.RawUV1s[i] = sample.UV1[i];
            if (normals)
            {
                mesh.RawNormals[i] = sample.Normals[i];
                mesh.RawTangents[i] = sample.Tangents[i];
            }
        }
        foreach (var indices in sample.Surfaces)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);
            submesh.IncreaseCount(indices.Length / 3);
            Array.Copy(indices, submesh.RawIndices, indices.Length);
        }
        return mesh;
    }

    // what MeshHook hands Godot for this mesh, built the hook's way
    private static ArrayMesh Reference(PhosMesh mesh, List<PhosTriangleSubmesh> order)
    {
        var reference = new ArrayMesh();
        var subset = new SurfaceSubset(mesh.VertexCount);
        int n = mesh.VertexCount;
        var positions = new Vector3[n];
        var colors = new Color[n];
        var uv0 = new Vector2[n];
        var uv1 = new Vector2[n];
        var normals = new Vector3[n];
        var tangents = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            var p = mesh.RawPositions[i];
            positions[i] = new Vector3(p.x, p.y, p.z);
            if (mesh.HasNormals)
            {
                var nv = mesh.RawNormals[i];
                normals[i] = new Vector3(nv.x, nv.y, nv.z);
                var t = mesh.RawTangents[i];
                tangents[i * 4] = t.x;
                tangents[i * 4 + 1] = t.y;
                tangents[i * 4 + 2] = t.z;
                tangents[i * 4 + 3] = t.w;
            }
            if (mesh.HasColors)
            {
                var c = mesh.RawColors[i];
                colors[i] = new Color(c.r, c.g, c.b, c.a);
            }
            if (mesh.HasUV0s)
                uv0[i] = new Vector2(mesh.RawUV0s[i].x, mesh.RawUV0s[i].y);
            if (mesh.HasUV1s)
                uv1[i] = new Vector2(mesh.RawUV1s[i].x, mesh.RawUV1s[i].y);
        }
        foreach (var submesh in order)
        {
            var arrays = new global::Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            int count = submesh.IndexCount;
            if (subset.Take(submesh.RawIndices, count))
            {
                var used = subset.Vertices.ToArray();
                arrays[(int)Mesh.ArrayType.Vertex] = SurfaceSubset.Gather(positions, used);
                if (mesh.HasNormals)
                {
                    arrays[(int)Mesh.ArrayType.Normal] = SurfaceSubset.Gather(normals, used);
                    arrays[(int)Mesh.ArrayType.Tangent] = SurfaceSubset.Gather4(tangents, used);
                }
                if (mesh.HasColors)
                    arrays[(int)Mesh.ArrayType.Color] = SurfaceSubset.Gather(colors, used);
                if (mesh.HasUV0s)
                    arrays[(int)Mesh.ArrayType.TexUV] = SurfaceSubset.Gather(uv0, used);
                if (mesh.HasUV1s)
                    arrays[(int)Mesh.ArrayType.TexUV2] = SurfaceSubset.Gather(uv1, used);
                arrays[(int)Mesh.ArrayType.Index] = subset.Indices.ToArray();
            }
            else
            {
                arrays[(int)Mesh.ArrayType.Vertex] = positions;
                if (mesh.HasNormals)
                {
                    arrays[(int)Mesh.ArrayType.Normal] = normals;
                    arrays[(int)Mesh.ArrayType.Tangent] = tangents;
                }
                if (mesh.HasColors)
                    arrays[(int)Mesh.ArrayType.Color] = colors;
                if (mesh.HasUV0s)
                    arrays[(int)Mesh.ArrayType.TexUV] = uv0;
                if (mesh.HasUV1s)
                    arrays[(int)Mesh.ArrayType.TexUV2] = uv1;
                arrays[(int)Mesh.ArrayType.Index] = submesh.RawIndices.AsSpan(0, count).ToArray();
            }
            reference.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods, 0);
            arrays.Dispose();
        }
        return reference;
    }

    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> NoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary NoLods = new();
}
