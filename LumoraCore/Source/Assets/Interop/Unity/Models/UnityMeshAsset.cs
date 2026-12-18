// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

// streams align to 16 bytes and channel format numbers depend on the mesh version
// modern channels are position normal tangent colour 8 UV weights indices - xlinka
internal static class UnityMeshAsset
{
    private const int MeshClass = 43;

    private readonly record struct Channel(int Stream, int Offset, int Format, int Dimension);

    // bones = a skinned renderers list by mesh bone index, also reads the skin and shapes. null reads it plain
    public static PhosMesh? Read(string? text, long fileId, IReadOnlyList<string>? bones = null)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("%YAML", StringComparison.Ordinal))
            return null;
        UnityDocument? doc = null;
        foreach (var d in UnityYaml.Parse(text))
        {
            if (d.ClassId != MeshClass)
                continue;
            if (doc == null || d.FileId == fileId)
                doc = d;
        }
        return doc == null ? null : Read(doc.Body, bones);
    }

    public static PhosMesh? ReadFile(UnityPackageArchive archive, UnityPackageAsset asset, long fileId, IReadOnlyList<string>? bones = null)
    {
        // just the one mesh out of a text file, a bake keeps all its meshes and much more in the same file
        if (!UnitySerializedFile.LooksBinary(asset.File))
            return Read(archive.ObjectText(asset, fileId), fileId, bones);
        // a binary one in the text form when its field layouts are kept, so it reads exactly like a text one
        if (archive.Index(asset) is { Readable: true } index && index.Document(asset.File!, fileId, MeshClass) is { ClassId: MeshClass } doc)
            return Read(doc.Body, bones);
        var obj = new UnityLightingObjects(archive).Read(asset, fileId, MeshClass);
        return obj == null ? null : Read(obj.Body, bones);
    }

    internal static PhosMesh? Read(UnityNode doc, IReadOnlyList<string>? bones = null)
    {
        if ((doc["m_MeshCompression"]?.Int() ?? 0) != 0)
            return null;
        var vertexData = doc["m_VertexData"];
        int count = vertexData?["m_VertexCount"]?.Int() ?? 0;
        var bytes = Bytes(vertexData?["_typelessdata"] ?? vertexData?["m_DataSize"]);
        var indexBytes = Bytes(doc["m_IndexBuffer"]);
        if (vertexData == null || count <= 0 || count > 16_000_000 || bytes == null || indexBytes == null)
            return null;

        var channels = new List<Channel>();
        if (vertexData["m_Channels"] is UnitySeq list)
            foreach (var item in list.Items)
                channels.Add(new Channel(item["stream"]?.Int() ?? 0, item["offset"]?.Int() ?? 0, item["format"]?.Int() ?? 0, (item["dimension"]?.Int() ?? 0) & 0xF));
        bool newer = channels.Count >= 14;
        if (channels.Count < 8)
            return null;

        var strides = new int[4];
        foreach (var c in channels)
            if (c.Dimension > 0 && c.Stream is >= 0 and < 4)
                strides[c.Stream] = System.Math.Max(strides[c.Stream], c.Offset + Size(c.Format, newer) * c.Dimension);
        var starts = new int[4];
        int at = 0;
        for (int s = 0; s < 4; s++)
        {
            starts[s] = at;
            if (strides[s] > 0)
                at = (at + strides[s] * count + 15) & ~15;
        }

        Channel? Find(int newIndex, int oldIndex)
        {
            int index = newer ? newIndex : oldIndex;
            return index < channels.Count && channels[index].Dimension > 0 ? channels[index] : null;
        }
        var position = Find(0, 0);
        if (position == null)
            return null;
        var normal = Find(1, 1);
        var tangent = Find(2, 7);
        var colour = Find(3, 2);
        var uv0 = Find(4, 3);
        var uv1 = Find(5, 4);

        var mesh = new PhosMesh { HasNormals = normal != null, HasTangents = tangent != null, HasColors = colour != null, HasBoneBindings = bones is { Count: > 0 } };
        if (uv0 != null)
            mesh.HasUV0s = true;
        if (uv1 != null)
            mesh.HasUV1s = true;
        mesh.IncreaseVertexCount(count);
        var v = new float[4];
        for (int i = 0; i < count; i++)
        {
            ReadVertex(bytes, position.Value, i, starts, strides, newer, v);
            mesh.RawPositions[i] = new float3(-v[0], v[1], v[2]);
            if (normal is { } n)
            {
                ReadVertex(bytes, n, i, starts, strides, newer, v);
                mesh.RawNormals[i] = new float3(-v[0], v[1], v[2]);
            }
            if (tangent is { } t)
            {
                ReadVertex(bytes, t, i, starts, strides, newer, v);
                mesh.RawTangents[i] = new float4(-v[0], v[1], v[2], t.Dimension >= 4 ? -v[3] : -1f);
            }
            if (colour is { } c)
            {
                ReadVertex(bytes, c, i, starts, strides, newer, v);
                mesh.RawColors[i] = new color(v[0], v[1], v[2], c.Dimension >= 4 ? v[3] : 1f);
            }
            if (uv0 is { } a)
            {
                ReadVertex(bytes, a, i, starts, strides, newer, v);
                mesh.SetUV(0, i, new float2(v[0], 1f - v[1]));
            }
            if (uv1 is { } b)
            {
                ReadVertex(bytes, b, i, starts, strides, newer, v);
                mesh.SetUV(1, i, new float2(v[0], 1f - v[1]));
            }
        }
        if (bones != null)
        {
            if (bones.Count > 0)
                ReadSkin(doc, mesh, bones, newer ? channels : null, bytes, starts, strides);
            ReadShapes(doc, mesh);
        }

        bool wide = (doc["m_IndexFormat"]?.Int() ?? 0) == 1;
        int indexSize = wide ? 4 : 2;
        int Index(int byteAt) => wide ? (int)BinaryPrimitives.ReadUInt32LittleEndian(indexBytes.AsSpan(byteAt)) : BinaryPrimitives.ReadUInt16LittleEndian(indexBytes.AsSpan(byteAt));
        if (doc["m_SubMeshes"] is UnitySeq submeshes)
        {
            foreach (var item in submeshes.Items)
            {
                int first = item["firstByte"]?.Int() ?? 0;
                int indices = item["indexCount"]?.Int() ?? 0;
                int topology = item["topology"]?.Int() ?? 0;
                int baseVertex = item["baseVertex"]?.Int() ?? 0;
                var submesh = new PhosTriangleSubmesh(mesh);
                mesh.Submeshes.Add(submesh);
                int corners = topology == 2 ? 4 : topology == 0 ? 3 : 0;
                if (corners == 0 || first < 0 || first + indices * indexSize > indexBytes.Length)
                    continue;
                for (int k = 0; k + corners <= indices; k += corners)
                {
                    int p0 = Index(first + k * indexSize) + baseVertex;
                    int p1 = Index(first + (k + 1) * indexSize) + baseVertex;
                    int p2 = Index(first + (k + 2) * indexSize) + baseVertex;
                    if (p0 >= count || p1 >= count || p2 >= count)
                        continue;
                    submesh.AddTriangle(p0, p1, p2);
                    if (corners == 4)
                    {
                        int p3 = Index(first + (k + 3) * indexSize) + baseVertex;
                        if (p3 < count)
                            submesh.AddTriangle(p0, p2, p3);
                    }
                }
            }
        }
        return mesh.Submeshes.Count > 0 ? mesh : null;
    }

    // bone table in the renderer's order, each bind pose mirrored into our space, four influences per vertex
    // weights and indices come from the vertex streams, or their own list in the older layout
    private static void ReadSkin(UnityNode doc, PhosMesh mesh, IReadOnlyList<string> bones, List<Channel>? channels, byte[] bytes, int[] starts, int[] strides)
    {
        int table = doc["m_BindPose"] is UnitySeq binds ? binds.Items.Count : bones.Count;
        for (int b = 0; b < table; b++)
        {
            var bone = mesh.AddBone(b < bones.Count ? bones[b] : "Bone" + b.ToString(CultureInfo.InvariantCulture));
            if (doc["m_BindPose"] is UnitySeq list && b < list.Items.Count)
                bone.BindPose = BindPose(list.Items[b]);
        }

        var bindings = mesh.RawBoneBindings;
        var w = new float[4];
        var i = new float[4];
        var skin = doc["m_Skin"] as UnitySeq;
        bool inStreams = channels != null && channels.Count > 13 && channels[12].Dimension > 0 && channels[13].Dimension > 0;
        for (int v = 0; v < mesh.VertexCount; v++)
        {
            Array.Clear(w);
            Array.Clear(i);
            if (inStreams)
            {
                ReadVertex(bytes, channels![12], v, starts, strides, true, w);
                ReadVertex(bytes, channels[13], v, starts, strides, true, i);
            }
            else if (skin != null && v < skin.Items.Count)
            {
                var item = skin.Items[v];
                for (int k = 0; k < 4; k++)
                {
                    w[k] = item[InfluenceKeys[k]]?.Float() ?? 0f;
                    i[k] = item[InfluenceKeys[k + 4]]?.Float() ?? 0f;
                }
            }
            for (int k = 0; k < 4; k++)
                if (i[k] < 0f || i[k] >= table)
                {
                    i[k] = 0f;
                    w[k] = 0f;
                }
            bindings[v] = new PhosBoneBinding(new float4(i[0], i[1], i[2], i[3]), MeshDecoder.NormalizeWeights(new float4(w[0], w[1], w[2], w[3])));
        }
    }

    private static readonly string[] InfluenceKeys =
    {
        "weight[0]", "weight[1]", "weight[2]", "weight[3]", "boneIndex[0]", "boneIndex[1]", "boneIndex[2]", "boneIndex[3]",
    };

    private static float4x4 BindPose(UnityNode m)
    {
        float E(string key) => m[key]?.Float() ?? 0f;
        // rows and columns as written, the X mirror flips the sign of every term between X and another axis
        return new float4x4(
            E("e00"), -E("e10"), -E("e20"), -E("e30"),
            -E("e01"), E("e11"), E("e21"), E("e31"),
            -E("e02"), E("e12"), E("e22"), E("e32"),
            -E("e03"), E("e13"), E("e23"), E("e33"));
    }

    // a channels frames become one shape at its last frame. our shapes have one frame so in-betweens are lost, the
    // full weight isnt. empty ones stay for the caller to count and drop
    private static void ReadShapes(UnityNode doc, PhosMesh mesh)
    {
        var shapes = doc["m_Shapes"];
        if (shapes?["channels"] is not UnitySeq channels || channels.Items.Count == 0 || shapes["shapes"] is not UnitySeq frames)
            return;
        var deltas = shapes["vertices"] as UnitySeq;
        var full = shapes["fullWeights"] as UnitySeq;
        foreach (var channel in channels.Items)
        {
            int at = (channel["frameIndex"]?.Int() ?? 0) + System.Math.Max(1, channel["frameCount"]?.Int() ?? 1) - 1;
            if (at < 0 || at >= frames.Items.Count)
                continue;
            var frame = frames.Items[at];
            bool normals = (frame["hasNormals"]?.Int() ?? 0) != 0, tangents = (frame["hasTangents"]?.Int() ?? 0) != 0;
            var shape = mesh.AddBlendShape(channel["name"]?.Text ?? "Shape" + at.ToString(CultureInfo.InvariantCulture));
            var target = shape.Frames[0];
            target.Allocate(mesh.VertexCount, normals, tangents);
            if (deltas == null)
                continue;
            float weight = full != null && at < full.Items.Count ? full.Items[at].Float(100f) : 100f;
            float scale = weight > 1e-4f ? 100f / weight : 1f;
            int first = frame["firstVertex"]?.Int() ?? 0, count = frame["vertexCount"]?.Int() ?? 0;
            for (int d = first; d < first + count && d >= 0 && d < deltas.Items.Count; d++)
            {
                var item = deltas.Items[d];
                int index = item["index"]?.Int(-1) ?? -1;
                if (index < 0 || index >= mesh.VertexCount)
                    continue;
                target.positions[index] = Delta(item["vertex"]) * scale;
                if (normals)
                    target.normals[index] = Delta(item["normal"]) * scale;
                if (tangents)
                    target.tangents[index] = Delta(item["tangent"]) * scale;
            }
        }
    }

    private static float3 Delta(UnityNode? v) => v == null ? float3.Zero : new float3(-(v["x"]?.Float() ?? 0f), v["y"]?.Float() ?? 0f, v["z"]?.Float() ?? 0f);

    private static byte[]? Bytes(UnityNode? node)
    {
        if (node is UnityBlob blob && blob.ElementSize == 1) return blob.Bytes.ToArray();
        string? text = node?.Text;
        if (string.IsNullOrEmpty(text) || (text.Length & 1) != 0)
            return null;
        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    internal static float2[]? ReadUv2(UnityNode doc, int vertexCount)
    {
        var data = doc["m_VertexData"];
        if (data?["m_VertexCount"]?.Int() != vertexCount || data["m_Channels"] is not UnitySeq list
            || Bytes(data["_typelessdata"] ?? data["m_DataSize"]) is not { } bytes) return null;
        var channels = new List<Channel>();
        foreach (var item in list.Items)
            channels.Add(new(item["stream"]?.Int() ?? 0, item["offset"]?.Int() ?? 0,
                item["format"]?.Int() ?? 0, (item["dimension"]?.Int() ?? 0) & 15));
        bool newer = channels.Count >= 14;
        int channelIndex = newer ? 5 : 4;
        if (channels.Count <= channelIndex || channels[channelIndex].Dimension < 2) return null;
        var strides = new int[4]; var starts = new int[4];
        foreach (var c in channels)
        {
            if (c.Dimension == 0) continue;
            if (c.Stream is < 0 or > 3 || c.Offset < 0 || c.Offset > 4096 || c.Dimension > 4) return null;
            strides[c.Stream] = System.Math.Max(strides[c.Stream], c.Offset + Size(c.Format, newer) * c.Dimension);
        }
        long at = 0;
        for (int s = 0; s < 4; s++)
        {
            if (strides[s] == 0) continue;
            if (at > bytes.Length) return null;
            starts[s] = (int)at;
            long end = at + (long)strides[s] * vertexCount;
            if (end > bytes.Length) return null;
            at = (end + 15) & ~15L;
        }
        var result = new float2[vertexCount]; var v = new float[4];
        for (int i = 0; i < vertexCount; i++)
        {
            ReadVertex(bytes, channels[channelIndex], i, starts, strides, newer, v);
            if (!float.IsFinite(v[0]) || !float.IsFinite(v[1])) return null;
            result[i] = new(v[0], 1f - v[1]);
        }
        return result;
    }

    // bytes per component. newer numbering = float, half, unorm8, snorm8, unorm16, snorm16, uint8, sint8,
    // uint16, sint16, uint32, sint32. older = float, half, colour (unorm8), byte, uint32
    private static int Size(int format, bool newer) => newer
        ? format switch { 0 or 10 or 11 => 4, 1 or 4 or 5 or 8 or 9 => 2, _ => 1 }
        : format switch { 0 or 4 => 4, 1 => 2, _ => 1 };

    private static void ReadVertex(byte[] data, Channel channel, int vertex, int[] starts, int[] strides, bool newer, float[] into)
    {
        int size = Size(channel.Format, newer);
        int at = starts[channel.Stream] + strides[channel.Stream] * vertex + channel.Offset;
        for (int i = 0; i < 4; i++)
            into[i] = 0f;
        for (int i = 0; i < channel.Dimension && i < 4; i++)
        {
            int p = at + i * size;
            if (p + size > data.Length)
                break;
            var span = data.AsSpan(p);
            into[i] = newer
                ? channel.Format switch
                {
                    0 => BinaryPrimitives.ReadSingleLittleEndian(span),
                    1 => (float)BinaryPrimitives.ReadHalfLittleEndian(span),
                    2 => span[0] / 255f,
                    3 => System.Math.Max((sbyte)span[0] / 127f, -1f),
                    4 => BinaryPrimitives.ReadUInt16LittleEndian(span) / 65535f,
                    5 => System.Math.Max(BinaryPrimitives.ReadInt16LittleEndian(span) / 32767f, -1f),
                    6 => span[0],
                    7 => (sbyte)span[0],
                    8 => BinaryPrimitives.ReadUInt16LittleEndian(span),
                    9 => BinaryPrimitives.ReadInt16LittleEndian(span),
                    10 => BinaryPrimitives.ReadUInt32LittleEndian(span),
                    _ => BinaryPrimitives.ReadInt32LittleEndian(span),
                }
                : channel.Format switch
                {
                    0 => BinaryPrimitives.ReadSingleLittleEndian(span),
                    1 => (float)BinaryPrimitives.ReadHalfLittleEndian(span),
                    2 => span[0] / 255f,
                    3 => span[0],
                    _ => BinaryPrimitives.ReadUInt32LittleEndian(span),
                };
        }
    }
}
