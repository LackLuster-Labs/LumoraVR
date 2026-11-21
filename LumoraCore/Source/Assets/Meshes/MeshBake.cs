// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets;

// copy mesh inputs on the world thread and merge and save off-thread - xlinka
internal static class MeshBake
{
    public sealed class Piece
    {
        public float3[] Positions = Array.Empty<float3>();
        public float3[]? Normals;
        public float4[]? Tangents;
        public color[]? Colors;
        public float2[]? Uv0;
        public float2[]? Uv1;
        public float4x4 Matrix;
        public readonly List<(int[] Indices, IAssetProvider<MaterialAsset>? Material)> Parts = new();

        // set on skinned pieces until Pose bakes the pose into the arrays above
        public float4x4[]? Bones;
        public PhosBoneBinding[]? Bindings;
        public readonly List<(PhosBlendShapeFrame Frame, float Weight)> Shapes = new();
        public bool Mirrored;

        public int VertexCount => Positions.Length;

        // shapes first, then bones, same order as the renderer. arrays end up in bake space
        public void Pose()
        {
            foreach (var (frame, weight) in Shapes)
            {
                frame.AddPositionsTo(Positions, weight);
                if (Normals != null)
                    frame.AddNormalsTo(Normals, weight);
                if (Tangents != null)
                    frame.AddTangentsTo(Tangents, weight);
            }
            Shapes.Clear();
            if (Bones == null || Bindings == null)
                return;

            var turns = new float3x3[Bones.Length];
            for (int b = 0; b < Bones.Length; b++)
                turns[b] = NormalTurn(Linear(Bones[b]));
            bool measured = false;
            for (int v = 0; v < Positions.Length; v++)
            {
                ref readonly var binding = ref Bindings[v];
                var position = float3.Zero;
                var normal = float3.Zero;
                var tangent = float3.Zero;
                var source = Positions[v];
                var sourceNormal = Normals != null ? Normals[v] : float3.Up;
                var sourceTangent = Tangents != null ? new float3(Tangents[v].x, Tangents[v].y, Tangents[v].z) : float3.Right;
                float total = 0f;
                for (int k = 0; k < 4; k++)
                {
                    float weight = Channel(binding.boneWeights, k);
                    int bone = (int)Channel(binding.boneIndices, k);
                    if (weight <= 0f || bone < 0 || bone >= Bones.Length)
                        continue;
                    if (!measured)
                    {
                        measured = true;
                        Mirrored = Linear(Bones[bone]).Determinant < 0f;
                    }
                    position += Bones[bone].MultiplyPoint(source) * weight;
                    normal += turns[bone] * sourceNormal * weight;
                    tangent += Bones[bone].MultiplyVector(sourceTangent) * weight;
                    total += weight;
                }
                if (total <= 0f)
                {
                    position = Matrix.MultiplyPoint(source);
                    normal = NormalTurn(Linear(Matrix)) * sourceNormal;
                    tangent = Matrix.MultiplyVector(sourceTangent);
                }
                else
                {
                    position /= total;
                }
                Positions[v] = position;
                if (Normals != null)
                    Normals[v] = Unit(normal);
                if (Tangents != null)
                {
                    var along = Unit(tangent);
                    Tangents[v] = new float4(along.x, along.y, along.z, Tangents[v].w);
                }
            }
            Matrix = float4x4.Identity;
            Bones = null;
            Bindings = null;
        }

        private static float Channel(in float4 value, int index) => index switch
        {
            0 => value.x,
            1 => value.y,
            2 => value.z,
            _ => value.w,
        };
    }

    public sealed record Result(string? Url, List<IAssetProvider<MaterialAsset>?> Materials, string Error);

    public static Piece? Copy(PhosMesh mesh, MeshRenderer renderer, in float4x4 toSpace)
    {
        var piece = CopyArrays(mesh);
        if (piece == null)
            return null;
        piece.Matrix = toSpace;
        int materials = renderer.Materials.Count;
        // surfaces past the end of the material list use the last one, same as the renderer
        return AddParts(piece, mesh, i => materials == 0 ? null : renderer.Materials[System.Math.Min(i, materials - 1)]);
    }

    // current look as a static mesh, pose and shape weights baked in, no bones
    public static Piece? CopyPosed(SkinnedMeshRenderer renderer, in float4x4 worldToSpace)
    {
        var slot = renderer.Slot;
        var mesh = renderer.MeshAsset.Asset?.MeshData;
        if (slot == null || mesh == null)
            return null;
        var piece = CopyArrays(mesh);
        if (piece == null)
            return null;
        piece.Matrix = worldToSpace * slot.LocalToWorld;

        for (int s = 0; s < mesh.BlendShapes.Count; s++)
        {
            float weight = s < renderer.BlendShapeWeights.Count ? renderer.GetEffectiveBlendShapeWeight(s) : 0f;
            var frames = mesh.BlendShapes[s].Frames;
            if (weight != 0f && frames.Length > 0)
                piece.Shapes.Add((frames[0], weight));
        }

        int count = mesh.VertexCount;
        if (mesh.HasBoneBindings && mesh.BoneCount > 0 && mesh.RawBoneBindings.Length >= count)
        {
            var bones = new float4x4[mesh.BoneCount];
            for (int b = 0; b < bones.Length; b++)
            {
                var bone = BoneSlot(renderer, mesh, b);
                bones[b] = bone is { IsDestroyed: false } ? worldToSpace * bone.LocalToWorld * mesh.GetBoneBindPose(b) : piece.Matrix;
            }
            piece.Bones = bones;
            piece.Bindings = mesh.RawBoneBindings.AsSpan(0, count).ToArray();
        }
        return AddParts(piece, mesh, renderer.MaterialFor);
    }

    // same order the renderer hook maps a mesh bone, by name then the bone list then skeleton order
    private static Slot? BoneSlot(SkinnedMeshRenderer renderer, PhosMesh mesh, int index)
    {
        var skeleton = renderer.Skeleton.Target;
        if (index < renderer.BoneNames.Count)
            return Named(skeleton, renderer.BoneNames[index]);
        if (index < renderer.Bones.Count)
            return renderer.Bones[index];
        return Named(skeleton, mesh.GetBoneName(index)) ?? (skeleton != null && index < skeleton.BoneSlots.Count ? skeleton.BoneSlots[index] : null);
    }

    private static Slot? Named(SkeletonBuilder? skeleton, string? name)
    {
        if (skeleton == null || string.IsNullOrEmpty(name))
            return null;
        for (int i = 0; i < skeleton.BoneNames.Count && i < skeleton.BoneSlots.Count; i++)
        {
            if (string.Equals(skeleton.BoneNames[i], name, StringComparison.Ordinal))
                return skeleton.BoneSlots[i];
        }
        return null;
    }

    private static Piece? CopyArrays(PhosMesh mesh)
    {
        int count = mesh.VertexCount;
        if (count == 0 || mesh.RawPositions.Length < count)
            return null;
        return new Piece
        {
            Positions = mesh.RawPositions.AsSpan(0, count).ToArray(),
            Normals = mesh.HasNormals && mesh.RawNormals.Length >= count ? mesh.RawNormals.AsSpan(0, count).ToArray() : null,
            Tangents = mesh.HasTangents && mesh.RawTangents.Length >= count ? mesh.RawTangents.AsSpan(0, count).ToArray() : null,
            Colors = mesh.HasColors && mesh.RawColors.Length >= count ? mesh.RawColors.AsSpan(0, count).ToArray() : null,
            Uv0 = mesh.HasUV0s && mesh.RawUV0s.Length >= count ? mesh.RawUV0s.AsSpan(0, count).ToArray() : null,
            Uv1 = mesh.HasUV1s && mesh.RawUV1s.Length >= count ? mesh.RawUV1s.AsSpan(0, count).ToArray() : null,
        };
    }

    private static Piece? AddParts(Piece piece, PhosMesh mesh, Func<int, IAssetProvider<MaterialAsset>?> materialOf)
    {
        for (int i = 0; i < mesh.Submeshes.Count; i++)
        {
            if (mesh.Submeshes[i] is not PhosTriangleSubmesh triangles || triangles.Count == 0 || triangles.RawIndices.Length < triangles.IndexCount)
                continue;
            piece.Parts.Add((triangles.RawIndices.AsSpan(0, triangles.IndexCount).ToArray(), materialOf(i)));
        }
        return piece.Parts.Count > 0 ? piece : null;
    }

    public static async Task<Result> SaveAsync(List<Piece> pieces, LocalDB store)
    {
        var materials = new List<IAssetProvider<MaterialAsset>?>();
        var mesh = Merge(pieces, materials);
        var url = await store.SaveMeshAsync(mesh).ConfigureAwait(false);
        return new Result(url, materials, url == null ? "the baked mesh could not be saved" : string.Empty);
    }

    // one vertex list, one part per material. mirrored pieces get their winding flipped back, faces pointing at a
    // vertex the piece lacks are dropped
    private static PhosMesh Merge(List<Piece> pieces, List<IAssetProvider<MaterialAsset>?> materials)
    {
        foreach (var piece in pieces)
            piece.Pose();

        bool normals = false, colors = false, uv0 = false, uv1 = false, tangents = true;
        int total = 0;
        foreach (var piece in pieces)
        {
            normals |= piece.Normals != null;
            colors |= piece.Colors != null;
            uv0 |= piece.Uv0 != null;
            uv1 |= piece.Uv1 != null;
            tangents &= piece.Tangents != null;
            total += piece.Positions.Length;
        }
        tangents &= normals;

        var mesh = new PhosMesh { HasNormals = normals, HasColors = colors, HasTangents = tangents };
        if (uv0)
            mesh.SetHasUV(0, true);
        if (uv1)
            mesh.SetHasUV(1, true);
        mesh.IncreaseVertexCount(total);

        var parts = new Dictionary<IAssetProvider<MaterialAsset>, PhosTriangleSubmesh>(ReferenceEqualityComparer.Instance);
        PhosTriangleSubmesh? unset = null;
        int start = 0;
        foreach (var piece in pieces)
        {
            var m = piece.Matrix;
            var linear = Linear(m);
            bool mirrored = linear.Determinant < 0f || piece.Mirrored;
            var turnNormals = NormalTurn(linear);
            int count = piece.Positions.Length;
            for (int v = 0; v < count; v++)
            {
                int at = start + v;
                mesh.RawPositions[at] = m.MultiplyPoint(piece.Positions[v]);
                if (normals)
                    mesh.RawNormals[at] = piece.Normals != null ? Unit(turnNormals * piece.Normals[v]) : float3.Up;
                if (tangents)
                {
                    var tangent = piece.Tangents![v];
                    var along = Unit(linear * new float3(tangent.x, tangent.y, tangent.z));
                    mesh.RawTangents[at] = new float4(along.x, along.y, along.z, mirrored ? -tangent.w : tangent.w);
                }
                if (colors)
                    mesh.RawColors[at] = piece.Colors != null ? piece.Colors[v] : color.White;
                if (uv0)
                    mesh.RawUV0s[at] = piece.Uv0 != null ? piece.Uv0[v] : float2.Zero;
                if (uv1)
                    mesh.RawUV1s[at] = piece.Uv1 != null ? piece.Uv1[v] : float2.Zero;
            }

            foreach (var (indices, material) in piece.Parts)
            {
                PhosTriangleSubmesh part;
                if (material == null)
                {
                    part = unset ??= Part(mesh, materials, null);
                }
                else if (!parts.TryGetValue(material, out part!))
                {
                    part = Part(mesh, materials, material);
                    parts.Add(material, part);
                }
                int triangles = indices.Length / 3;
                int first = part.Count;
                part.IncreaseCount(triangles);
                int written = 0;
                for (int t = 0; t < triangles; t++)
                {
                    int a = indices[t * 3], b = indices[t * 3 + 1], c = indices[t * 3 + 2];
                    if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count)
                        continue;
                    if (mirrored)
                        (b, c) = (c, b);
                    part.SetTriangle(first + written++, start + a, start + b, start + c);
                }
                if (written < triangles)
                    part.RemoveFromEnd(triangles - written);
            }
            start += count;
        }
        return mesh;
    }

    private static PhosTriangleSubmesh Part(PhosMesh mesh, List<IAssetProvider<MaterialAsset>?> materials, IAssetProvider<MaterialAsset>? material)
    {
        var part = new PhosTriangleSubmesh(mesh);
        mesh.Submeshes.Add(part);
        materials.Add(material);
        return part;
    }

    private static float3x3 Linear(in float4x4 m)
        => new(new float3(m.c0.x, m.c0.y, m.c0.z), new float3(m.c1.x, m.c1.y, m.c1.z), new float3(m.c2.x, m.c2.y, m.c2.z));

    private static float3x3 NormalTurn(in float3x3 linear)
        => MathF.Abs(linear.Determinant) > 1e-12f ? linear.Inverse.Transposed : linear;

    private static float3 Unit(float3 value)
    {
        float length = value.Length;
        return length > 1e-12f && float.IsFinite(length) ? value / length : float3.Up;
    }
}
