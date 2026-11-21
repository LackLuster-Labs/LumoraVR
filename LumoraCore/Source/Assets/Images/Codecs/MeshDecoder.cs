// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using Assimp;
using Lumora.Core.Phos;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

// asset decoding runs off the main thread - xlinka
public static class MeshDecoder
{
    public static PhosMesh? Decode(byte[] fileData, string extension, int meshIndex = -1)
    {
        if (fileData == null || fileData.Length == 0)
        {
            LumoraLogger.Warn("MeshDecoder: Empty file data");
            return null;
        }

        string ext = extension?.ToLowerInvariant() ?? "";

        try
        {
            return ext switch
            {
                ".lmesh" => PhosMeshSerializer.Deserialize(fileData),
                ".glb" or ".gltf" => DecodeAssimp(fileData, ext, meshIndex),
                ".vrm" => DecodeAssimp(fileData, ".glb", meshIndex),
                ".obj" => DecodeObj(fileData),
                ".fbx" or ".dae" or ".3ds" or ".blend" or ".stl" or ".ply" or ".x" or ".ase" => DecodeAssimp(fileData, ext, meshIndex),
                _ => throw new NotSupportedException($"Unsupported mesh format: {ext}")
            };
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"MeshDecoder: Failed to decode mesh ({ext}, index {meshIndex}) - {ex}");
            return null;
        }
    }

    // the format the bytes name themselves, null when theres no signature to go by like obj, stl, text gltf or ascii fbx
    public static string? FormatOf(ReadOnlySpan<byte> data) => data switch
    {
        [(byte)'L', (byte)'M', (byte)'S', (byte)'H', ..] => ".lmesh",
        [(byte)'g', (byte)'l', (byte)'T', (byte)'F', ..] => ".glb",
        _ when data.StartsWith("Kaydara FBX Binary"u8) => ".fbx",
        _ => null,
    };

    public static void ScaleMesh(PhosMesh mesh, float scale)
    {
        var positions = mesh.RawPositions;
        if (positions != null && positions.Length > 0)
        {
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] *= scale;
            }
        }
        // skinned meshes carry lengths in bind poses and shapes too, scale those or the skin pulls it back to the old size
        for (int b = 0; b < mesh.BoneCount; b++)
        {
            var bind = mesh.GetBoneBindPose(b);
            bind.c3 = new float4(bind.c3.x * scale, bind.c3.y * scale, bind.c3.z * scale, bind.c3.w);
            mesh.GetBone(b).BindPose = bind;
        }
        foreach (var shape in mesh.BlendShapes)
            foreach (var frame in shape.Frames)
                for (int i = 0; i < frame.positions.Length; i++)
                    frame.positions[i] *= scale;
    }

    // AssimpNetter copies row-major aiMatrix4x4 by field name ffs, translation lands in M14/M24/M34, basis as rows
    // transpose or bind poses lose translation. ModelImporter.WalkAssimpNode's Decompose has to transpose exactly the same -xlinka
    private static float4x4 ToFloat4x4(System.Numerics.Matrix4x4 m)
    {
        m = System.Numerics.Matrix4x4.Transpose(m);
        return FromTransposed(m);
    }

    // matrix already transposed, translation in M41..M43
    private static float4x4 FromTransposed(System.Numerics.Matrix4x4 m) =>
        new float4x4(
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44);

    // a non-invertible inverse bind collapses every vertex it weighs
    // some shit exporters, mostly mobile and Quest conversions, drop the skin clusters transform link and write all zeros -xlinka
    private static bool IsUsableBind(System.Numerics.Matrix4x4 m)
    {
        var basis = new System.Numerics.Matrix4x4(
            m.M11, m.M12, m.M13, 0f,
            m.M21, m.M22, m.M23, 0f,
            m.M31, m.M32, m.M33, 0f,
            0f, 0f, 0f, 1f);
        float det = basis.GetDeterminant();
        return System.Math.Abs(det) > 1e-6f && !float.IsNaN(det);
    }

    // model-space transform of every named node, transposed so translation sits where Decompose and the engine expect
    // fallback inverse bind comes from this, bind = inverse(global rest)
    private static Dictionary<string, System.Numerics.Matrix4x4> BuildGlobalNodeTransforms(Assimp.Node? root)
    {
        var map = new Dictionary<string, System.Numerics.Matrix4x4>(StringComparer.Ordinal);
        void Walk(Assimp.Node? node, System.Numerics.Matrix4x4 parent)
        {
            if (node == null)
                return;
            var local = System.Numerics.Matrix4x4.Transpose(node.Transform);
            var global = local * parent;
            if (!string.IsNullOrEmpty(node.Name))
                map[node.Name] = global;
            for (int i = 0; i < node.ChildCount; i++)
                Walk(node.Children[i], global);
        }
        Walk(root, System.Numerics.Matrix4x4.Identity);
        return map;
    }

    // weights should sum to 1 but exporters bloody drift, renormalize so the GPU skin doesnt shrink or grow verts
    internal static float4 NormalizeWeights(float4 w)
    {
        float sum = w.x + w.y + w.z + w.w;
        if (sum <= 1e-6f)
            return new float4(1f, 0f, 0f, 0f);
        float inv = 1f / sum;
        return new float4(w.x * inv, w.y * inv, w.z * inv, w.w * inv);
    }

    private static PhosMesh DecodeObj(byte[] fileData)
    {
        var text = System.Text.Encoding.UTF8.GetString(fileData);
        var lines = text.Split('\n');

        var positions = new List<float3>();
        var normals = new List<float3>();
        var uvs = new List<float2>();
        var faceIndices = new List<(int v, int vt, int vn)>();

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;

            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    positions.Add(new float3(
                        float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)));
                    break;

                case "vn" when parts.Length >= 4:
                    normals.Add(new float3(
                        float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture),
                        float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture)));
                    break;

                case "vt" when parts.Length >= 3:
                    // OBJ V counts up from the bottom left and we sample from the top left so mirror V
                    // Assimp formats get this via FlipUVs, this parser is hand written so it does it itself -xlinka
                    uvs.Add(new float2(
                        float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                        1f - float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)));
                    break;

                case "f" when parts.Length >= 4:
                    var faceVerts = new List<(int v, int vt, int vn)>();
                    for (int i = 1; i < parts.Length; i++)
                    {
                        faceVerts.Add(ParseObjFaceVertex(parts[i]));
                    }
                    // flip winding like every other format on import, our front faces are clockwise
                    for (int i = 1; i < faceVerts.Count - 1; i++)
                    {
                        faceIndices.Add(faceVerts[0]);
                        faceIndices.Add(faceVerts[i + 1]);
                        faceIndices.Add(faceVerts[i]);
                    }
                    break;
            }
        }

        var phosMesh = new PhosMesh();
        phosMesh.HasNormals = normals.Count > 0;
        phosMesh.HasUV0s = uvs.Count > 0;

        phosMesh.IncreaseVertexCount(faceIndices.Count);

        for (int i = 0; i < faceIndices.Count; i++)
        {
            var (v, vt, vn) = faceIndices[i];

            phosMesh.RawPositions[i] = v > 0 && v <= positions.Count ? positions[v - 1] : float3.Zero;

            if (phosMesh.HasNormals)
                phosMesh.RawNormals[i] = vn > 0 && vn <= normals.Count ? normals[vn - 1] : float3.Up;
        }

        if (phosMesh.HasUV0s)
        {
            phosMesh.SetHasUV(0, true);
            for (int i = 0; i < faceIndices.Count; i++)
            {
                var vt = faceIndices[i].vt;
                var uv = vt > 0 && vt <= uvs.Count ? uvs[vt - 1] : float2.Zero;
                phosMesh.SetUV(0, i, uv);
            }
        }

        var submesh = new PhosTriangleSubmesh(phosMesh);
        phosMesh.Submeshes.Add(submesh);

        for (int i = 0; i < faceIndices.Count; i += 3)
        {
            submesh.AddTriangle(i, i + 1, i + 2);
        }

        LumoraLogger.Debug($"MeshDecoder: Decoded OBJ with {faceIndices.Count} vertices, {faceIndices.Count / 3} triangles");
        return phosMesh;
    }

    private static PhosMesh DecodeAssimp(byte[] fileData, string extension, int meshIndex = -1)
    {
        if (extension.Equals(".fbx", StringComparison.OrdinalIgnoreCase))
            fileData = FbxImportLayers.Prepare(fileData);
        // bytes only, no folder here to fetch companions from and it must not try
        using var access = new ModelFileAccess(fileData, "model" + (extension.Equals(".vrm", StringComparison.OrdinalIgnoreCase) ? ".glb" : extension), folder: null);
        using var context = new AssimpContext();
        context.SetIOSystem(access);
        KeepConstantUVs(context);

        // meshIndex >= 0 is a single mesh for a skinned/per-mesh import, DONT pre-transform, that flattens the
        // hierarchy and bakes world transforms into verts and fucks the skinning
        // meshIndex -1 is the legacy whole-file concat, keep pre-transform so a standalone static mesh lands in place -xlinka
        bool perMesh = meshIndex >= 0;
        var scene = context.ImportFile(access.MainName, GetAssimpPostProcessSteps(perMesh, extension));
        if (scene == null || !scene.HasMeshes || scene.MeshCount == 0)
            throw new InvalidOperationException($"Assimp could not decode mesh data for '{extension}'");

        return ConvertScene(scene, meshIndex, extension);
    }

    // rest pose of every named node, for bones with no usable inverse bind
    // exposed so an importer converting many meshes from ONE parse walks the tree once, not per mesh
    internal static Dictionary<string, System.Numerics.Matrix4x4> BuildNodeRestMap(Assimp.Scene scene)
        => BuildGlobalNodeTransforms(scene?.RootNode);

    internal static PhosMesh ConvertScene(Assimp.Scene scene, int meshIndex, string? label = null,
        Dictionary<string, System.Numerics.Matrix4x4>? nodeRest = null)
    {
        if (scene == null)
            throw new ArgumentNullException(nameof(scene));

        string extension = label ?? "";
        // restore glTF UVs after Assimp post-processing so tangent generation keeps its basis - xlinka
        bool flipV = IsGltf(extension);
        var phosMesh = new PhosMesh();
        phosMesh.HasNormals = true;
        phosMesh.HasUV0s = true;

        // for bones with no usable inverse bind, an empty walk costs nothing
        var globalNodeRest = nodeRest ?? BuildGlobalNodeTransforms(scene.RootNode);
        int rebuiltBinds = 0;

        var allPositions = new List<float3>();
        var allNormals = new List<float3>();
        var allUVs = new List<float2>();
        var allUVs1 = new List<float2>();
        var allUVs2 = new List<float2>();
        var allUVs3 = new List<float2>();
        bool hasUV1 = false, hasUV2 = false, hasUV3 = false;
        var allIndices = new List<int>();

        // skinning accumulators, parallel to allPositions. bone table deduped by name across meshes
        var allBoneIndices = new List<float4>();
        var allBoneWeights = new List<float4>();
        var boneSlotsUsed = new List<int>();
        bool anySkin = false;
        var boneIndexByName = new Dictionary<string, int>();

        // blendshape accumulators parallel to allPositions. Assimp attachment verts are bloody ABSOLUTE positions,
        // stored delta = attachment - base -xlinka
        var morphNames = new List<string>();
        var morphPos = new List<List<float3>>();
        var morphNorm = new List<List<float3>>();
        var morphTang = new List<List<float3>>();
        var morphHasNorm = new List<bool>();
        var morphHasTang = new List<bool>();

        // tangents with xyz + handedness sign in w and vertex colors, parallel to allPositions
        var allTangents = new List<float4>();
        var allColors = new List<color>();
        bool anyTangents = false;
        bool anyColors = false;

        for (int mi = 0; mi < scene.MeshCount; mi++)
        {
            if (meshIndex >= 0 && mi != meshIndex)
                continue;
            var mesh = scene.Meshes[mi];
            if (mesh == null || !mesh.HasVertices || mesh.VertexCount == 0)
                continue;

            int baseVert = allPositions.Count;
            int vcount = mesh.VertexCount;

            // first mesh with attachments sets the global morph set, back-fill zero deltas for verts already added so
            // the per-morph arrays stay aligned to allPositions -xlinka
            var attachments = mesh.MeshAnimationAttachments;
            if (mesh.HasMeshAnimationAttachments && attachments.Count > 0 && morphNames.Count == 0)
            {
                int already = allPositions.Count;
                for (int a = 0; a < attachments.Count; a++)
                {
                    morphNames.Add(ShapeName(attachments[a], a));
                    var pl = new List<float3>();
                    var nl = new List<float3>();
                    var tl = new List<float3>();
                    for (int k = 0; k < already; k++) { pl.Add(float3.Zero); nl.Add(float3.Zero); tl.Add(float3.Zero); }
                    morphPos.Add(pl);
                    morphNorm.Add(nl);
                    morphTang.Add(tl);
                    morphHasNorm.Add(false);
                    morphHasTang.Add(false);
                }
            }

            for (int i = 0; i < vcount; i++)
            {
                var position = mesh.Vertices[i];
                allPositions.Add(new float3(position.X, position.Y, position.Z));

                if (mesh.HasNormals && i < mesh.Normals.Count)
                {
                    var normal = mesh.Normals[i];
                    allNormals.Add(new float3(normal.X, normal.Y, normal.Z));
                }
                else
                {
                    allNormals.Add(float3.Up);
                }

                if (mesh.TextureCoordinateChannelCount > 0 &&
                    mesh.TextureCoordinateChannels[0] != null &&
                    i < mesh.TextureCoordinateChannels[0].Count)
                {
                    var uv = mesh.TextureCoordinateChannels[0][i];
                    allUVs.Add(ConvertUV(uv, flipV));
                }
                else
                {
                    allUVs.Add(float2.Zero);
                }

                // extra UV channels 1-3, same as channel 0. zero-filled when this mesh lacks one so every channel
                // stays aligned to allPositions
                ReadExtraUV(mesh, 1, i, allUVs1, ref hasUV1, flipV);
                ReadExtraUV(mesh, 2, i, allUVs2, ref hasUV2, flipV);
                ReadExtraUV(mesh, 3, i, allUVs3, ref hasUV3, flipV);

                // tangent xyz + handedness w = sign(dot(cross(N, T), B))
                if (mesh.HasTangentBasis && i < mesh.Tangents.Count && i < mesh.BiTangents.Count)
                {
                    var t = mesh.Tangents[i];
                    var b = mesh.BiTangents[i];
                    var n = (mesh.HasNormals && i < mesh.Normals.Count) ? mesh.Normals[i] : new System.Numerics.Vector3(0, 1, 0);
                    float cx = n.Y * t.Z - n.Z * t.Y, cy = n.Z * t.X - n.X * t.Z, cz = n.X * t.Y - n.Y * t.X;
                    float sign = (cx * b.X + cy * b.Y + cz * b.Z) < 0f ? -1f : 1f;
                    allTangents.Add(new float4(t.X, t.Y, t.Z, sign));
                    anyTangents = true;
                }
                else allTangents.Add(new float4(1f, 0f, 0f, 1f));

                if (mesh.HasVertexColors(0) && mesh.VertexColorChannels[0] != null && i < mesh.VertexColorChannels[0].Count)
                {
                    var vc = mesh.VertexColorChannels[0][i];
                    allColors.Add(new color(vc.X, vc.Y, vc.Z, vc.W));
                    anyColors = true;
                }
                else allColors.Add(color.White);

                allBoneIndices.Add(new float4(0f, 0f, 0f, 0f));
                allBoneWeights.Add(new float4(0f, 0f, 0f, 0f));
                boneSlotsUsed.Add(0);

                // morph deltas for this vertex, attachment absolute - base, zero for morphs this mesh lacks so arrays
                // stay aligned -xlinka
                for (int m = 0; m < morphNames.Count; m++)
                {
                    var att = (mesh.HasMeshAnimationAttachments && m < attachments.Count) ? attachments[m] : null;
                    if (att != null && att.HasVertices && i < att.Vertices.Count)
                    {
                        var ap = att.Vertices[i];
                        morphPos[m].Add(new float3(ap.X - position.X, ap.Y - position.Y, ap.Z - position.Z));
                    }
                    else morphPos[m].Add(float3.Zero);

                    if (att != null && att.HasNormals && i < att.Normals.Count && mesh.HasNormals && i < mesh.Normals.Count)
                    {
                        var an = att.Normals[i];
                        var bn = mesh.Normals[i];
                        morphNorm[m].Add(new float3(an.X - bn.X, an.Y - bn.Y, an.Z - bn.Z));
                        morphHasNorm[m] = true;
                    }
                    else morphNorm[m].Add(float3.Zero);

                    // tangent delta = normalized morph tangent - normalized base tangent in xyz, keeps normal-mapped
                    // morphs from shifting the basis
                    // base tangent is the float4 just added for this vertex
                    if (att != null && att.HasTangentBasis && i < att.Tangents.Count)
                    {
                        var at = att.Tangents[i];
                        var baseT = allTangents[allTangents.Count - 1];
                        var atn = Normalize3(at.X, at.Y, at.Z);
                        var btn = Normalize3(baseT.x, baseT.y, baseT.z);
                        morphTang[m].Add(new float3(atn.x - btn.x, atn.y - btn.y, atn.z - btn.z));
                        morphHasTang[m] = true;
                    }
                    else morphTang[m].Add(float3.Zero);
                }
            }

            // bones -> mesh bone table (name + inverse bind = OffsetMatrix) plus per-vertex (index, weight), max 4
            // influences per vertex
            if (mesh.HasBones)
            {
                anySkin = true;
                foreach (var bone in mesh.Bones)
                {
                    if (bone == null) continue;
                    string bname = string.IsNullOrEmpty(bone.Name) ? $"Bone{phosMesh.BoneCount}" : bone.Name;
                    if (!boneIndexByName.TryGetValue(bname, out int bIdx))
                    {
                        var pb = phosMesh.AddBone(bname);
                        var offset = System.Numerics.Matrix4x4.Transpose(bone.OffsetMatrix);
                        if (IsUsableBind(offset))
                        {
                            pb.BindPose = FromTransposed(offset);
                        }
                        else if (globalNodeRest.TryGetValue(bname, out var rest)
                            && System.Numerics.Matrix4x4.Invert(rest, out var derived))
                        {
                            // rebuild from the joint's actual rest so rest * bind is identity, not vertices collapsed
                            // to a point
                            pb.BindPose = FromTransposed(derived);
                            rebuiltBinds++;
                        }
                        else
                        {
                            pb.BindPose = float4x4.Identity;
                            rebuiltBinds++;
                        }
                        bIdx = phosMesh.BoneCount - 1;
                        boneIndexByName[bname] = bIdx;
                    }
                    if (!bone.HasVertexWeights) continue;
                    foreach (var vw in bone.VertexWeights)
                    {
                        int gv = baseVert + vw.VertexID;
                        if (gv < 0 || gv >= allBoneWeights.Count) continue;
                        int slot = boneSlotsUsed[gv];
                        if (slot < 4)
                        {
                            allBoneIndices[gv] = WithComponent(allBoneIndices[gv], slot, bIdx);
                            allBoneWeights[gv] = WithComponent(allBoneWeights[gv], slot, vw.Weight);
                            boneSlotsUsed[gv] = slot + 1;
                        }
                        else
                        {
                            // already 4 influences, replace the weakest if this one is bigger
                            var w = allBoneWeights[gv];
                            int minSlot = 0; float minW = w.x;
                            if (w.y < minW) { minW = w.y; minSlot = 1; }
                            if (w.z < minW) { minW = w.z; minSlot = 2; }
                            if (w.w < minW) { minW = w.w; minSlot = 3; }
                            if (vw.Weight > minW)
                            {
                                allBoneIndices[gv] = WithComponent(allBoneIndices[gv], minSlot, bIdx);
                                allBoneWeights[gv] = WithComponent(allBoneWeights[gv], minSlot, vw.Weight);
                            }
                        }
                    }
                }
            }

            foreach (var face in mesh.Faces)
            {
                if (!face.HasIndices || face.IndexCount < 3)
                    continue;

                for (int i = 0; i + 2 < face.Indices.Count; i += 3)
                {
                    allIndices.Add(baseVert + face.Indices[i]);
                    allIndices.Add(baseVert + face.Indices[i + 2]);
                    allIndices.Add(baseVert + face.Indices[i + 1]);
                }
            }
        }

        if (allPositions.Count == 0)
        {
            LumoraLogger.Warn($"MeshDecoder: Assimp import produced no vertices for '{extension}'");
            return phosMesh;
        }

        // flag tangents/colors BEFORE IncreaseVertexCount or it wont bloody allocate those arrays
        phosMesh.HasTangents = anyTangents && allTangents.Count == allPositions.Count;
        phosMesh.HasColors = anyColors && allColors.Count == allPositions.Count;
        phosMesh.IncreaseVertexCount(allPositions.Count);
        phosMesh.SetHasUV(0, true);

        for (int i = 0; i < allPositions.Count; i++)
        {
            phosMesh.RawPositions[i] = allPositions[i];
            phosMesh.RawNormals[i] = allNormals[i];
            phosMesh.SetUV(0, i, allUVs[i]);
        }

        WriteExtraUV(phosMesh, 1, hasUV1, allUVs1);
        WriteExtraUV(phosMesh, 2, hasUV2, allUVs2);
        WriteExtraUV(phosMesh, 3, hasUV3, allUVs3);

        if (phosMesh.HasTangents)
            for (int i = 0; i < allPositions.Count; i++)
                phosMesh.RawTangents[i] = allTangents[i];
        if (phosMesh.HasColors)
            for (int i = 0; i < allPositions.Count; i++)
                phosMesh.RawColors[i] = allColors[i];

        if (anySkin && allBoneWeights.Count == allPositions.Count)
        {
            phosMesh.EnsureBoneBindings();
            phosMesh.HasBoneBindings = true;
            var bindings = phosMesh.RawBoneBindings;
            for (int i = 0; i < allPositions.Count; i++)
                bindings[i] = new PhosBoneBinding(allBoneIndices[i], NormalizeWeights(allBoneWeights[i]));
        }

        // morph targets -> PhosMesh blendshapes, position deltas plus normal deltas when present so lighting follows
        // the shape
        // SkinnedMeshHook.ApplyMeshFromAsset consumes these
        for (int m = 0; m < morphNames.Count; m++)
        {
            if (morphPos[m].Count != phosMesh.VertexCount)
                continue;
            var bs = phosMesh.GetBlendShape(morphNames[m]);
            bool withNormals = morphHasNorm[m] && morphNorm[m].Count == phosMesh.VertexCount;
            bool withTangents = morphHasTang[m] && morphTang[m].Count == phosMesh.VertexCount;

            var frame = bs.Frames[0];
            frame.Allocate(phosMesh.VertexCount, withNormals, withTangents);
            morphPos[m].CopyTo(frame.positions);
            if (withNormals)
                morphNorm[m].CopyTo(frame.normals);
            if (withTangents)
                morphTang[m].CopyTo(frame.tangents);
        }

        var submesh = new PhosTriangleSubmesh(phosMesh);
        phosMesh.Submeshes.Add(submesh);
        for (int i = 0; i + 2 < allIndices.Count; i += 3)
        {
            submesh.AddTriangle(allIndices[i], allIndices[i + 1], allIndices[i + 2]);
        }

        LumoraLogger.Debug($"MeshDecoder: Decoded {extension} (mesh {meshIndex}) - {allPositions.Count} verts, {allIndices.Count / 3} tris, {phosMesh.BoneCount} bones, skinned={phosMesh.HasBoneBindings}");
        if (rebuiltBinds > 0)
            LumoraLogger.Warn($"MeshDecoder: {extension} (mesh {meshIndex}) shipped {rebuiltBinds}/{phosMesh.BoneCount} bones with no usable inverse bind; rebuilt them from the rest pose.");
        return phosMesh;
    }

    internal static int CountTriangles(Assimp.Mesh mesh)
    {
        if (mesh == null || !mesh.HasFaces)
            return 0;
        int triangles = 0;
        foreach (var face in mesh.Faces)
        {
            if (face != null && face.HasIndices && face.IndexCount >= 3)
                triangles += face.IndexCount / 3;
        }
        return triangles;
    }

    // keep skinned and unskinned parts in separate calls, an unweighted vertex in a skinned mesh just rides bone 0
    // a part whose bind disagrees gets its own bone entry under that name, bound to the same joint -xlinka
    internal static PhosMesh ConvertMeshGroup(Assimp.Scene scene, IReadOnlyList<int> meshIndices, string? label,
        Dictionary<string, System.Numerics.Matrix4x4>? nodeRest, out int[] submeshParts)
    {
        if (scene == null)
            throw new ArgumentNullException(nameof(scene));
        if (meshIndices == null)
            throw new ArgumentNullException(nameof(meshIndices));

        string extension = label ?? "";
        bool flipV = IsGltf(extension);
        var globalNodeRest = nodeRest ?? BuildGlobalNodeTransforms(scene.RootNode);

        var parts = new List<(int Index, Assimp.Mesh Mesh, int Base, int Triangles)>(meshIndices.Count);
        long total = 0;
        bool anyTangents = false, anyColors = false, anySkin = false;
        bool hasUV1 = false, hasUV2 = false, hasUV3 = false;
        var shapeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var shapeNames = new List<string>();
        var shapeHasNormals = new List<bool>();
        var shapeHasTangents = new List<bool>();

        foreach (int mi in meshIndices)
        {
            if (mi < 0 || mi >= scene.MeshCount)
                continue;
            var mesh = scene.Meshes[mi];
            if (mesh == null || !mesh.HasVertices || mesh.VertexCount == 0)
                continue;
            int triangles = CountTriangles(mesh);
            if (triangles == 0)
                continue;

            parts.Add((mi, mesh, (int)total, triangles));
            total += mesh.VertexCount;
            if (total > int.MaxValue)
                throw new InvalidOperationException($"MeshDecoder: merged meshes of {extension} pass {int.MaxValue} vertices.");

            anyTangents |= mesh.HasTangentBasis;
            anyColors |= ColorChannel(mesh) != null;
            anySkin |= mesh.HasBones;
            hasUV1 |= UVChannel(mesh, 1) != null;
            hasUV2 |= UVChannel(mesh, 2) != null;
            hasUV3 |= UVChannel(mesh, 3) != null;

            if (!mesh.HasMeshAnimationAttachments)
                continue;
            var attachments = mesh.MeshAnimationAttachments;
            for (int a = 0; a < attachments.Count; a++)
            {
                var att = attachments[a];
                if (att == null)
                    continue;
                string name = ShapeName(att, a);
                if (!shapeIndex.TryGetValue(name, out int s))
                {
                    s = shapeNames.Count;
                    shapeIndex[name] = s;
                    shapeNames.Add(name);
                    shapeHasNormals.Add(false);
                    shapeHasTangents.Add(false);
                }
                if (att.HasNormals && mesh.HasNormals)
                    shapeHasNormals[s] = true;
                if (att.HasTangentBasis)
                    shapeHasTangents[s] = true;
            }
        }

        submeshParts = new int[parts.Count];
        var phosMesh = new PhosMesh();
        if (parts.Count == 0)
        {
            LumoraLogger.Warn($"MeshDecoder: none of meshes {string.Join(", ", meshIndices)} of {extension} has a triangle");
            return phosMesh;
        }

        int vertexCount = (int)total;
        phosMesh.HasNormals = true;
        phosMesh.HasTangents = anyTangents;
        phosMesh.HasColors = anyColors;
        phosMesh.IncreaseVertexCount(vertexCount);
        phosMesh.SetHasUV(0, true);
        if (hasUV1) phosMesh.SetHasUV(1, true);
        if (hasUV2) phosMesh.SetHasUV(2, true);
        if (hasUV3) phosMesh.SetHasUV(3, true);

        var positions = phosMesh.RawPositions;
        var normals = phosMesh.RawNormals;
        var tangents = anyTangents ? phosMesh.RawTangents : null;
        var colors = anyColors ? phosMesh.RawColors : null;
        var uv0 = phosMesh.RawUV0s;
        var uv1 = hasUV1 ? phosMesh.RawUV1s : null;
        var uv2 = hasUV2 ? phosMesh.RawUV2s : null;
        var uv3 = hasUV3 ? phosMesh.RawUV3s : null;

        var boneIndices = anySkin ? new float4[vertexCount] : null;
        var boneWeights = anySkin ? new float4[vertexCount] : null;
        var boneSlots = anySkin ? new byte[vertexCount] : null;
        var bonesByName = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        int rebuiltBinds = 0;

        int shapeCount = shapeNames.Count;
        var shapePositions = new float3[shapeCount][];
        var shapeNormals = new float3[]?[shapeCount];
        var shapeTangents = new float3[]?[shapeCount];
        for (int s = 0; s < shapeCount; s++)
        {
            shapePositions[s] = new float3[vertexCount];
            if (shapeHasNormals[s])
                shapeNormals[s] = new float3[vertexCount];
            if (shapeHasTangents[s])
                shapeTangents[s] = new float3[vertexCount];
        }

        int triangleTotal = 0;
        for (int p = 0; p < parts.Count; p++)
        {
            var (partIndex, mesh, baseVert, partTriangles) = parts[p];
            int vcount = mesh.VertexCount;
            var mv = mesh.Vertices;
            var mn = mesh.HasNormals ? mesh.Normals : null;
            var mt = mesh.HasTangentBasis ? mesh.Tangents : null;
            var mb = mesh.HasTangentBasis ? mesh.BiTangents : null;
            var mc = ColorChannel(mesh);
            var t0 = UVChannel(mesh, 0);
            var t1 = UVChannel(mesh, 1);
            var t2 = UVChannel(mesh, 2);
            var t3 = UVChannel(mesh, 3);

            for (int i = 0; i < vcount; i++)
            {
                int v = baseVert + i;
                var position = mv[i];
                positions[v] = new float3(position.X, position.Y, position.Z);

                bool hasNormal = mn != null && i < mn.Count;
                var n = hasNormal ? mn![i] : new System.Numerics.Vector3(0f, 1f, 0f);
                normals[v] = hasNormal ? new float3(n.X, n.Y, n.Z) : float3.Up;

                uv0[v] = UVAt(t0, i, flipV);
                if (uv1 != null) uv1[v] = UVAt(t1, i, flipV);
                if (uv2 != null) uv2[v] = UVAt(t2, i, flipV);
                if (uv3 != null) uv3[v] = UVAt(t3, i, flipV);

                if (tangents != null)
                {
                    if (mt != null && mb != null && i < mt.Count && i < mb.Count)
                    {
                        var t = mt[i];
                        var b = mb[i];
                        float cx = n.Y * t.Z - n.Z * t.Y, cy = n.Z * t.X - n.X * t.Z, cz = n.X * t.Y - n.Y * t.X;
                        float sign = (cx * b.X + cy * b.Y + cz * b.Z) < 0f ? -1f : 1f;
                        tangents[v] = new float4(t.X, t.Y, t.Z, sign);
                    }
                    else tangents[v] = new float4(1f, 0f, 0f, 1f);
                }

                if (colors != null)
                {
                    if (mc != null && i < mc.Count)
                    {
                        var c = mc[i];
                        colors[v] = new color(c.X, c.Y, c.Z, c.W);
                    }
                    else colors[v] = color.White;
                }
            }

            if (mesh.HasBones && boneIndices != null && boneWeights != null && boneSlots != null)
            {
                foreach (var bone in mesh.Bones)
                {
                    if (bone == null)
                        continue;
                    string bname = string.IsNullOrEmpty(bone.Name) ? $"Bone{phosMesh.BoneCount}" : bone.Name;
                    var bind = BindPoseFor(bone, bname, globalNodeRest, out bool rebuilt);
                    if (!bonesByName.TryGetValue(bname, out var entries))
                    {
                        entries = new List<int>(1);
                        bonesByName[bname] = entries;
                    }
                    int bIdx = -1;
                    foreach (int e in entries)
                    {
                        if (SameBind(phosMesh.GetBoneBindPose(e), bind))
                        {
                            bIdx = e;
                            break;
                        }
                    }
                    if (bIdx < 0)
                    {
                        phosMesh.AddBone(bname).BindPose = bind;
                        bIdx = phosMesh.BoneCount - 1;
                        entries.Add(bIdx);
                        if (rebuilt)
                            rebuiltBinds++;
                    }

                    if (!bone.HasVertexWeights)
                        continue;
                    foreach (var vw in bone.VertexWeights)
                    {
                        if (vw.VertexID < 0 || vw.VertexID >= vcount)
                            continue;
                        int gv = baseVert + vw.VertexID;
                        int slot = boneSlots[gv];
                        if (slot < 4)
                        {
                            boneIndices[gv] = WithComponent(boneIndices[gv], slot, bIdx);
                            boneWeights[gv] = WithComponent(boneWeights[gv], slot, vw.Weight);
                            boneSlots[gv] = (byte)(slot + 1);
                        }
                        else
                        {
                            var w = boneWeights[gv];
                            int minSlot = 0; float minW = w.x;
                            if (w.y < minW) { minW = w.y; minSlot = 1; }
                            if (w.z < minW) { minW = w.z; minSlot = 2; }
                            if (w.w < minW) { minW = w.w; minSlot = 3; }
                            if (vw.Weight > minW)
                            {
                                boneIndices[gv] = WithComponent(boneIndices[gv], minSlot, bIdx);
                                boneWeights[gv] = WithComponent(boneWeights[gv], minSlot, vw.Weight);
                            }
                        }
                    }
                }
            }

            if (mesh.HasMeshAnimationAttachments)
            {
                var attachments = mesh.MeshAnimationAttachments;
                for (int a = 0; a < attachments.Count; a++)
                {
                    var att = attachments[a];
                    if (att == null)
                        continue;
                    int s = shapeIndex[ShapeName(att, a)];

                    if (att.HasVertices)
                    {
                        var dp = shapePositions[s];
                        var av = att.Vertices;
                        int count = System.Math.Min(vcount, av.Count);
                        for (int i = 0; i < count; i++)
                        {
                            var ap = av[i];
                            var bp = mv[i];
                            dp[baseVert + i] = new float3(ap.X - bp.X, ap.Y - bp.Y, ap.Z - bp.Z);
                        }
                    }

                    if (shapeNormals[s] is { } dn && att.HasNormals && mn != null)
                    {
                        var an = att.Normals;
                        int count = System.Math.Min(vcount, System.Math.Min(an.Count, mn.Count));
                        for (int i = 0; i < count; i++)
                        {
                            var x = an[i];
                            var y = mn[i];
                            dn[baseVert + i] = new float3(x.X - y.X, x.Y - y.Y, x.Z - y.Z);
                        }
                    }

                    if (shapeTangents[s] is { } dt && att.HasTangentBasis)
                    {
                        var at = att.Tangents;
                        int count = System.Math.Min(vcount, at.Count);
                        for (int i = 0; i < count; i++)
                        {
                            var baseT = tangents != null ? tangents[baseVert + i] : new float4(1f, 0f, 0f, 1f);
                            var atn = Normalize3(at[i].X, at[i].Y, at[i].Z);
                            var btn = Normalize3(baseT.x, baseT.y, baseT.z);
                            dt[baseVert + i] = new float3(atn.x - btn.x, atn.y - btn.y, atn.z - btn.z);
                        }
                    }
                }
            }

            // same winding as ConvertScene, offset into this part's range
            var submesh = new PhosTriangleSubmesh(phosMesh);
            submesh.IncreaseCount(partTriangles);
            var indices = submesh.RawIndices;
            int write = 0;
            foreach (var face in mesh.Faces)
            {
                if (face == null || !face.HasIndices || face.IndexCount < 3)
                    continue;
                var fi = face.Indices;
                for (int i = 0; i + 2 < fi.Count; i += 3)
                {
                    indices[write++] = baseVert + fi[i];
                    indices[write++] = baseVert + fi[i + 2];
                    indices[write++] = baseVert + fi[i + 1];
                }
            }
            phosMesh.Submeshes.Add(submesh);
            submeshParts[p] = partIndex;
            triangleTotal += partTriangles;
        }

        if (anySkin && boneIndices != null && boneWeights != null)
        {
            phosMesh.EnsureBoneBindings();
            phosMesh.HasBoneBindings = true;
            var bindings = phosMesh.RawBoneBindings;
            for (int i = 0; i < vertexCount; i++)
                bindings[i] = new PhosBoneBinding(boneIndices[i], NormalizeWeights(boneWeights[i]));
        }

        for (int s = 0; s < shapeCount; s++)
        {
            var frame = phosMesh.AddBlendShape(shapeNames[s], 1).Frames[0];
            frame.positions = shapePositions[s];
            if (shapeNormals[s] is { } dn)
                frame.normals = dn;
            if (shapeTangents[s] is { } dt)
                frame.tangents = dt;
        }

        LumoraLogger.Debug($"MeshDecoder: Merged meshes {string.Join(", ", submeshParts)} of {extension} - {vertexCount} verts, {triangleTotal} tris, {phosMesh.BoneCount} bones, {shapeCount} shapes, skinned={phosMesh.HasBoneBindings}");
        if (rebuiltBinds > 0)
            LumoraLogger.Warn($"MeshDecoder: {extension} (meshes {string.Join(", ", submeshParts)}) shipped {rebuiltBinds}/{phosMesh.BoneCount} bones with no usable inverse bind; rebuilt them from the rest pose.");
        return phosMesh;
    }

    // bone's own inverse bind when usable, else rebuilt from the joint's rest, else identity. same as ConvertScene
    // rebuilt = the file's bind was unusable -xlinka
    private static float4x4 BindPoseFor(Assimp.Bone bone, string name,
        Dictionary<string, System.Numerics.Matrix4x4> nodeRest, out bool rebuilt)
    {
        var offset = System.Numerics.Matrix4x4.Transpose(bone.OffsetMatrix);
        if (IsUsableBind(offset))
        {
            rebuilt = false;
            return FromTransposed(offset);
        }
        rebuilt = true;
        if (nodeRest.TryGetValue(name, out var rest) && System.Numerics.Matrix4x4.Invert(rest, out var derived))
            return FromTransposed(derived);
        return float4x4.Identity;
    }

    // parts cut from one object share a bind bit for bit, the tolerance only covers exporters that recompute it per part -xlinka
    private static bool SameBind(float4x4 a, float4x4 b) =>
        Close(a.c0, b.c0) && Close(a.c1, b.c1) && Close(a.c2, b.c2) && Close(a.c3, b.c3);

    private static bool Close(float4 a, float4 b) =>
        Close(a.x, b.x) && Close(a.y, b.y) && Close(a.z, b.z) && Close(a.w, b.w);

    private static bool Close(float a, float b) =>
        System.Math.Abs(a - b) <= 1e-5f * System.Math.Max(1f, System.Math.Max(System.Math.Abs(a), System.Math.Abs(b)));

    // assimps invalid data step drops a UV channel holding one value across the mesh AND every fucking channel after
    // it
    // a flat channel is how a surface sits in one tile of a tile-switching material and the channel its toggles read
    // comes after
    // so clothes and body parts on it lose their toggles and can never come on
    internal static void KeepConstantUVs(AssimpContext context)
        => context.SetConfig(new Assimp.Configs.IgnoreTextureCoordinatesConfig(true));

    private static List<System.Numerics.Vector3>? UVChannel(Assimp.Mesh mesh, int channel)
    {
        if (mesh.TextureCoordinateChannelCount <= channel)
            return null;
        var list = mesh.TextureCoordinateChannels[channel];
        return list != null && list.Count > 0 ? list : null;
    }

    private static float2 ConvertUV(System.Numerics.Vector3 uv, bool flipV)
        => new float2(uv.X, flipV ? 1f - uv.Y : uv.Y);

    private static float2 UVAt(List<System.Numerics.Vector3>? channel, int i, bool flipV) =>
        channel != null && i < channel.Count ? ConvertUV(channel[i], flipV) : float2.Zero;

    private static List<System.Numerics.Vector4>? ColorChannel(Assimp.Mesh mesh)
    {
        if (!mesh.HasVertexColors(0))
            return null;
        var list = mesh.VertexColorChannels[0];
        return list != null && list.Count > 0 ? list : null;
    }

    private static float4 WithComponent(float4 v, int i, float val) => i switch
    {
        0 => new float4(val, v.y, v.z, v.w),
        1 => new float4(v.x, val, v.z, v.w),
        2 => new float4(v.x, v.y, val, v.w),
        _ => new float4(v.x, v.y, v.z, val),
    };

    // appends one vertex UV for an extra channel, zero if the mesh lacks it. has tracks real data so the channel only
    // gets written when present
    private static void ReadExtraUV(Assimp.Mesh mesh, int channel, int i, List<float2> dst, ref bool has, bool flipV)
    {
        if (mesh.TextureCoordinateChannelCount > channel &&
            mesh.TextureCoordinateChannels[channel] != null &&
            i < mesh.TextureCoordinateChannels[channel].Count)
        {
            var uv = mesh.TextureCoordinateChannels[channel][i];
            dst.Add(ConvertUV(uv, flipV));
            has = true;
        }
        else dst.Add(float2.Zero);
    }

    // only when it carried data and the count lines up
    private static void WriteExtraUV(PhosMesh mesh, int channel, bool has, List<float2> uvs)
    {
        if (!has || uvs.Count != mesh.VertexCount) return;
        mesh.SetHasUV(channel, true);
        for (int i = 0; i < uvs.Count; i++)
            mesh.SetUV(channel, i, uvs[i]);
    }

    // zero for a degenerate vector
    private static float3 Normalize3(float x, float y, float z)
    {
        float len = (float)System.Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-8f) return float3.Zero;
        return new float3(x / len, y / len, z / len);
    }

    private static (int v, int vt, int vn) ParseObjFaceVertex(string vertex)
    {
        var parts = vertex.Split('/');
        int v = 0, vt = 0, vn = 0;

        if (parts.Length >= 1 && !string.IsNullOrEmpty(parts[0]))
            int.TryParse(parts[0], out v);
        if (parts.Length >= 2 && !string.IsNullOrEmpty(parts[1]))
            int.TryParse(parts[1], out vt);
        if (parts.Length >= 3 && !string.IsNullOrEmpty(parts[2]))
            int.TryParse(parts[2], out vn);

        return (v, vt, vn);
    }

    // FBX nests shape in channel so the reader joins same names into "Smile.Smile" ffs, avatar setups expect "Smile" -xlinka
    public static string ShapeName(Assimp.MeshAnimationAttachment? attachment, int index)
    {
        var name = attachment?.Name;
        if (string.IsNullOrEmpty(name))
            return $"Morph{index}";
        int half = name.Length / 2;
        if (name.Length % 2 == 1 && name[half] == '.' && string.CompareOrdinal(name, 0, name, half + 1, half) == 0)
            return name[..half];
        return name;
    }

    private static bool IsGltf(string? extension)
        => extension?.Trim().TrimStart('.').ToLowerInvariant() is "gltf" or "glb" or "vrm";

    internal static PostProcessSteps GetAssimpPostProcessSteps(bool perMesh = false, string? extension = null)
    {
        var steps = PostProcessSteps.Triangulate
            | PostProcessSteps.JoinIdenticalVertices
            | PostProcessSteps.GenerateSmoothNormals
            // generates tangents when the file has none, no-op otherwise. without it a normal-mapped mesh gets a
            // constant (1,0,0,1) tangent and looks like shit
            // needs UVs + normals, the steps above provide them -xlinka
            | PostProcessSteps.CalculateTangentSpace
            | PostProcessSteps.SortByPrimitiveType
            | PostProcessSteps.ImproveCacheLocality
            | PostProcessSteps.FindInvalidData
            | PostProcessSteps.ValidateDataStructure;

        // glTF UVs flip when copied into PhosMesh after tangent generation
        // other formats keep the top-left conversion here - xlinka
        if (!IsGltf(extension) && !string.IsNullOrWhiteSpace(extension))
            steps |= PostProcessSteps.FlipUVs;

        // per-mesh skinned import keeps the hierarchy, no PreTransformVertices, and caps influences at 4
        // legacy whole-file path pre-transforms so a standalone static mesh lands at its world position
        if (perMesh)
            steps |= PostProcessSteps.LimitBoneWeights;
        else
            steps |= PostProcessSteps.PreTransformVertices;
        return steps;
    }
}
