// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop;

// header is plain, only the body is compressed, codec byte at the end of the header
// layout is version-gated, v4 to v8 seen, one wrong conditional shifts every later field and it all decodes to shit -xlinka
public static class PackageMeshReader
{
    private const string Tag = "MeshX";
    private const int MaxSupportedVersion = 8;

    private enum BodyEncoding
    {
        Plain = 0,
        LZ4 = 1,
        LZMA = 2,
    }

    public static PhosMesh Read(byte[] asset)
    {
        var head = new Reader(asset);

        if (!string.Equals(head.String(), Tag, StringComparison.Ordinal))
            throw new InvalidDataException("Not a package mesh (bad tag).");

        int version = head.Int32();
        if (version > MaxSupportedVersion)
            throw new NotSupportedException($"Package mesh version {version} is newer than supported ({MaxSupportedVersion}).");

        uint flagBits = head.UInt32();
        int vertexCount = (int)head.VarInt();

        var mesh = new PhosMesh();
        if (vertexCount == 0)
            return mesh;

        int submeshCount = 0;
        int legacyTriangles = 0;
        if (version >= 3)
            submeshCount = (int)head.VarInt();
        else
            legacyTriangles = (int)head.VarInt();

        int boneCount = (int)head.VarInt();
        int blendShapeCount = version >= 4 ? (int)head.VarInt() : 0;

        // v1 and v2 have a submesh-kind count here, later versions dropped it
        if (version >= 1 && version < 3)
            head.VarInt();

        int[] uvDimensions;
        if (version >= 6)
        {
            int channels = (int)head.VarInt();
            uvDimensions = new int[channels];
            for (int i = 0; i < channels; i++)
                uvDimensions[i] = head.Byte();
        }
        else
        {
            uvDimensions = Array.Empty<int>();
        }

        bool hasNormals = ReadFlag(ref flagBits);
        bool hasTangents = ReadFlag(ref flagBits);
        bool hasColors = ReadFlag(ref flagBits);
        bool hasBoneBindings = ReadFlag(ref flagBits);

        // below v6 the UV channels are four more bits in the same flag word, always 2D
        if (version < 6)
        {
            var legacy = new System.Collections.Generic.List<int>(4);
            for (int i = 0; i < 4; i++)
            {
                if (ReadFlag(ref flagBits))
                    legacy.Add(2);
            }
            uvDimensions = legacy.ToArray();
        }

        if (version > 6)
            head.String();   // colour profile, carried on the material side here

        var encoding = version >= 2 ? (BodyEncoding)head.Byte() : BodyEncoding.Plain;
        byte[] body = DecodeBody(asset, head.Offset, encoding);
        var r = new Reader(body);

        mesh.HasNormals = hasNormals;
        mesh.HasTangents = hasTangents;
        mesh.HasColors = hasColors;
        mesh.HasBoneBindings = hasBoneBindings;
        mesh.IncreaseVertexCount(vertexCount);
        for (int i = 0; i < uvDimensions.Length && i < 4; i++)
        {
            if (uvDimensions[i] > 0)
                mesh.SetHasUV(i, true);
        }

        var positions = mesh.RawPositions;
        for (int i = 0; i < vertexCount; i++)
            positions[i] = PackageHandedness.Point(r.Float3());   // reflected on the way in, see PackageHandedness

        if (hasNormals)
        {
            var normals = mesh.RawNormals;
            for (int i = 0; i < vertexCount; i++)
                normals[i] = PackageHandedness.Point(r.Float3());
        }
        if (hasTangents)
        {
            // W is bitangent handedness, mirroring V and reflecting the geometry each flip it and cancel so the
            // stored sign carries over UNCHANGED, direction reflected. blend-shape tangents are direction deltas only
            var tangents = mesh.RawTangents;
            for (int i = 0; i < vertexCount; i++)
            {
                var t = r.Float4();
                var direction = PackageHandedness.Point(new float3(t.x, t.y, t.z));
                tangents[i] = new float4(direction.x, direction.y, direction.z, t.w);
            }
        }
        if (hasColors)
        {
            var colors = mesh.RawColors;
            for (int i = 0; i < vertexCount; i++)
                colors[i] = new color(r.Single(), r.Single(), r.Single(), r.Single());
        }
        if (hasBoneBindings)
        {
            var bindings = mesh.RawBoneBindings;
            for (int i = 0; i < vertexCount; i++)
            {
                // indices are signed varints, weights plain floats. unused influence is -1 cast unsigned,
                // 0xFFFF_FFFF_FFFF_FFFF
                // renderer sizes per-bone bounds from it and spams "mesh_get_aabb: bs > sbs" like mad. zero weight so
                // safe to fold to bone 0 -xlinka
                var indices = new float4(
                    BoneIndex(r.VarInt()), BoneIndex(r.VarInt()),
                    BoneIndex(r.VarInt()), BoneIndex(r.VarInt()));
                var weights = new float4(r.Single(), r.Single(), r.Single(), r.Single());
                bindings[i] = new PhosBoneBinding(indices, weights);
            }
        }

        // UV channels are 2D but a 3D or 4D channel is still READ in full or every later field shifts, extras dropped
        // V is MIRRORED, this engine has V=0 at image row 0 and this bloody format counts V up from the bottom left -xlinka
        for (int channel = 0; channel < uvDimensions.Length; channel++)
        {
            int dimension = uvDimensions[channel];
            if (dimension <= 0)
                continue;

            bool storable = channel < 4;
            for (int i = 0; i < vertexCount; i++)
            {
                float u = r.Single();
                float v = dimension >= 2 ? r.Single() : 0f;
                for (int extra = 2; extra < dimension; extra++)
                    r.Single();
                if (storable)
                    mesh.SetUV(channel, i, new float2(u, 1f - v));
            }
        }

        if (version >= 3)
        {
            for (int s = 0; s < submeshCount; s++)
            {
                string topology = r.String();
                // keep empty submeshes so later material indices do not shift - xlinka
                if (topology.Length == 0)
                {
                    mesh.Submeshes.Add(new PhosTriangleSubmesh(mesh));
                    continue;
                }
                ReadSubmesh(mesh, topology, ref r);
            }
        }
        else if (legacyTriangles > 0)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            submesh.IncreaseCount(legacyTriangles);
            var indices = submesh.RawIndices;
            for (int i = 0; i < legacyTriangles * 3; i++)
                indices[i] = r.Int32();
            mesh.Submeshes.Add(submesh);
        }

        for (int i = 0; i < boneCount; i++)
        {
            string boneName = r.String();
            var bindPose = PackageHandedness.Matrix(r.Float4x4());
            mesh.AddBone(boneName).BindPose = bindPose;
        }

        for (int i = 0; i < blendShapeCount; i++)
            ReadBlendShape(mesh, vertexCount, version, ref r);

        KeepPointData(mesh);
        return mesh;
    }

    // billboard points, the normal holds width, height and roll and UV1 holds the atlas cell size
    // neither is a position or a texture row so undo the mirror and V flip on the vertices points use. UV0 stays flipped
    private static void KeepPointData(PhosMesh mesh)
    {
        HashSet<int>? used = null;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh is not PhosPointSubmesh points)
                continue;
            used ??= new HashSet<int>();
            var indices = points.RawIndices;
            for (int i = 0; i < points.Count * points.IndicesPerElement && i < indices.Length; i++)
                used.Add(indices[i]);
        }
        if (used == null)
            return;
        var normals = mesh.HasNormals ? mesh.RawNormals : null;
        var cells = mesh.HasUV1s ? mesh.RawUV1s : null;
        foreach (int v in used)
        {
            if (normals != null && v >= 0 && v < normals.Length)
                normals[v] = PackageHandedness.Point(normals[v]);
            if (cells != null && v >= 0 && v < cells.Length)
                cells[v] = new float2(cells[v].x, 1f - cells[v].y);
        }
    }

    private static void ReadSubmesh(PhosMesh mesh, string topology, ref Reader r)
    {
        int count = (int)r.VarInt();

        // lines must be CONSUMED at real stride or the bone table decodes to shit
        // empty submesh holds the place so later materials stay on the right submeshes -xlinka
        if (topology == "Lines")
        {
            for (int i = 0; i < count * 2; i++)
                r.Int32();
            mesh.Submeshes.Add(new PhosTriangleSubmesh(mesh));
            return;
        }

        if (topology == "Quads")
        {
            var quads = new PhosTriangleSubmesh(mesh);
            if (count > 0)
                quads.IncreaseCount(count * 2);
            var corners = quads.RawIndices;
            for (int q = 0; q < count; q++)
            {
                int a = r.Int32(), b = r.Int32(), c = r.Int32(), d = r.Int32();
                int o = q * 6;
                corners[o] = a;
                corners[o + 1] = b;
                corners[o + 2] = c;
                corners[o + 3] = a;
                corners[o + 4] = c;
                corners[o + 5] = d;
            }
            mesh.Submeshes.Add(quads);
            return;
        }

        PhosSubmesh submesh = topology == "Points"
            ? new PhosPointSubmesh(mesh)
            : new PhosTriangleSubmesh(mesh);
        if (count > 0)
            submesh.IncreaseCount(count);

        var indices = submesh.RawIndices;
        int total = count * submesh.IndicesPerElement;
        for (int i = 0; i < total; i++)
            indices[i] = r.Int32();
        mesh.Submeshes.Add(submesh);
    }

    // uncalled, the reflection at the top of this reader flips winding on its own
    // reversing on top turns every fucking mesh inside-out. check cross(v1-v0, v2-v0) against the vertex normals -xlinka
    private static void ReverseWinding(int[] indices, int count)
    {
        for (int i = 0; i + 2 < count; i += 3)
            (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
    }

    private static void ReadBlendShape(PhosMesh mesh, int vertexCount, int version, ref Reader r)
    {
        string name = r.String();
        // v8 tags each shape, 0 every vertex stored, 1 only the runs of vertices it moves -xlinka
        ulong layout = version >= 8 ? r.VarInt() : 0;
        if (layout > 1)
            throw new InvalidDataException($"Blend shape '{name}' uses layout {layout}, which this importer does not read.");
        uint flags = (uint)r.VarInt();
        bool hasNormals = ReadFlag(ref flags);
        bool hasTangents = ReadFlag(ref flags);
        int frameCount = (int)r.VarInt();

        var shape = new PhosBlendShape(name, frameCount);
        for (int f = 0; f < frameCount; f++)
        {
            var frame = shape.Frames[f];
            // per-frame weight is read and dropped, our blend shapes are single-frame with the weight on the renderer
            // still has to come off the stream here
            r.Single();
            if (layout == 1)
            {
                ReadSparseFrame(frame, vertexCount, hasNormals, hasTangents, ref r);
                continue;
            }
            frame.positions = new float3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                frame.positions[i] = PackageHandedness.Point(r.Float3());

            if (hasNormals)
            {
                frame.normals = new float3[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                    frame.normals[i] = PackageHandedness.Point(r.Float3());
            }
            if (hasTangents)
            {
                frame.tangents = new float3[vertexCount];
                for (int i = 0; i < vertexCount; i++)
                    frame.tangents[i] = PackageHandedness.Point(r.Float3());
            }
        }
        mesh.BlendShapes.Add(shape);
    }

    // sparse frame: the stored deltas packed together, then runs of (data start, first vertex, length) laying them
    // back over the mesh. short zero gaps ride along inside a run. same handedness flip as the dense path -xlinka
    private static void ReadSparseFrame(PhosBlendShapeFrame frame, int vertexCount, bool hasNormals, bool hasTangents,
        ref Reader r)
    {
        int stored = (int)r.VarInt();
        if (stored < 0 || stored > vertexCount)
            throw new InvalidDataException($"Sparse blend shape frame stores {stored} deltas for {vertexCount} vertices.");

        var positions = new float3[stored];
        for (int i = 0; i < stored; i++)
            positions[i] = PackageHandedness.Point(r.Float3());
        float3[]? normals = null;
        if (hasNormals)
        {
            normals = new float3[stored];
            for (int i = 0; i < stored; i++)
                normals[i] = PackageHandedness.Point(r.Float3());
        }
        float3[]? tangents = null;
        if (hasTangents)
        {
            tangents = new float3[stored];
            for (int i = 0; i < stored; i++)
                tangents[i] = PackageHandedness.Point(r.Float3());
        }

        int runs = (int)r.VarInt();
        var vertices = new List<int>(stored);
        var sources = new List<int>(stored);
        for (int run = 0; run < runs; run++)
        {
            long dataStart = (long)r.VarInt();
            long firstVertex = (long)r.VarInt();
            long length = (long)r.VarInt();
            if (dataStart + length > stored || firstVertex + length > vertexCount)
                throw new InvalidDataException("Sparse blend shape run points past its data or the mesh.");
            for (int k = 0; k < length; k++)
            {
                vertices.Add((int)(firstVertex + k));
                sources.Add((int)(dataStart + k));
            }
        }

        var order = vertices.ToArray();
        var from = sources.ToArray();
        for (int i = 1; i < order.Length; i++)
        {
            if (order[i] <= order[i - 1])
            {
                Array.Sort(order, from);
                break;
            }
        }

        var p = new float3[order.Length];
        var n = normals != null ? new float3[order.Length] : null;
        var t = tangents != null ? new float3[order.Length] : null;
        for (int i = 0; i < order.Length; i++)
        {
            p[i] = positions[from[i]];
            if (n != null)
                n[i] = normals![from[i]];
            if (t != null)
                t[i] = tangents![from[i]];
        }
        if (!frame.SetFromSparse(vertexCount, order, p, n, t))
            throw new InvalidDataException("Sparse blend shape runs overlap or fall outside the mesh.");
    }

    // bodies over 1 MiB split into chunks so always loop, first-only decode passes on small meshes and dies on big
    // ones
    // PackageLz4 handles the framing
    private static byte[] DecodeBody(byte[] asset, int offset, BodyEncoding encoding) => encoding switch
    {
        BodyEncoding.Plain => asset[offset..],
        BodyEncoding.LZ4 => PackageLz4.Decode(asset.AsSpan(offset)),
        _ => throw new NotSupportedException($"Package mesh body uses the {encoding} codec, which this importer does not decode."),
    };

    // unsigned varint back to the signed index it was written from, negative = unused influence, clamped
    private static float BoneIndex(ulong raw)
    {
        long signed = unchecked((long)raw);
        return signed < 0 ? 0f : signed;
    }

    private static bool ReadFlag(ref uint data)
    {
        bool flag = (data & 1) != 0;
        data >>= 1;
        return flag;
    }

    // strings are a 7-bit length prefix then UTF-8, everything else plain little-endian
    private ref struct Reader
    {
        private readonly byte[] _b;
        public int Offset;

        public Reader(byte[] buffer)
        {
            _b = buffer;
            Offset = 0;
        }

        public byte Byte() => _b[Offset++];

        public int Int32()
        {
            int v = BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(Offset, 4));
            Offset += 4;
            return v;
        }

        public uint UInt32()
        {
            uint v = BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(Offset, 4));
            Offset += 4;
            return v;
        }

        public float Single()
        {
            float v = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(_b.AsSpan(Offset, 4)));
            Offset += 4;
            return v;
        }

        public float3 Float3() => new float3(Single(), Single(), Single());

        public float4 Float4() => new float4(Single(), Single(), Single(), Single());

        public float4x4 Float4x4()
        {
            var m = new float4x4();
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                    m[row, col] = Single();
            }
            return m;
        }

        public ulong VarInt()
        {
            ulong value = 0;
            int shift = 0;
            while (true)
            {
                byte b = _b[Offset++];
                value |= (ulong)(b & 0x7F) << shift;
                if ((b & 0x80) == 0)
                    return value;
                shift += 7;
                if (shift > 63)
                    throw new InvalidDataException("Malformed varint in package mesh.");
            }
        }

        public string String()
        {
            int length = (int)VarInt();
            if (length == 0)
                return string.Empty;
            if (Offset + length > _b.Length)
                throw new InvalidDataException("Package mesh string runs past the buffer.");
            string s = Encoding.UTF8.GetString(_b, Offset, length);
            Offset += length;
            return s;
        }
    }
}
