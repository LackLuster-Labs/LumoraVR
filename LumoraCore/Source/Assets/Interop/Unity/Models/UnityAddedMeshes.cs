// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

// mirror X and flip V while retaining index order
// built-in planes are 10 units square facing up and quads are 1 unit facing -Z - xlinka
internal static class UnityAddedMeshes
{
    private const string BuiltinMeshes = "0000000000000000e000000000000000";

    private enum Builtin { None, Cube = 10202, Cylinder = 10206, Sphere = 10207, Capsule = 10208, Plane = 10209, Quad = 10210 }

    private static Builtin BuiltinOf(UnityMeshRef mesh)
        => IsBuiltin(mesh.MeshGuid) && Enum.IsDefined(typeof(Builtin), (int)mesh.MeshFileId)
            ? (Builtin)(int)mesh.MeshFileId
            : Builtin.None;

    internal static bool IsBuiltin(string? guid) => string.Equals(guid, BuiltinMeshes, StringComparison.OrdinalIgnoreCase);

    // off the world thread. bakes the meshes every plane, quad and mesh asset needs, keyed by mesh ref
    public static async Task<Dictionary<UnityMeshRef, Uri>> BakeAsync(UnityPackageArchive archive, UnityImportCandidate candidate,
        LocalDB? localDB, List<string> notes)
    {
        var baked = new Dictionary<UnityMeshRef, Uri>();
        if (localDB == null || candidate.Meshes.Count == 0)
            return baked;
        NameBones(candidate);
        var byKey = new Dictionary<string, Uri?>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, (List<string> Names, int Surfaces, float BindScale)>(StringComparer.Ordinal);
        var unread = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mesh in candidate.Meshes)
        {
            var builtin = BuiltinOf(mesh);
            if (builtin is Builtin.Cube or Builtin.Cylinder or Builtin.Sphere or Builtin.Capsule)
                continue;
            // bones are names baked into the mesh, so one mesh asset under two bone lists is two meshes
            string key = builtin != Builtin.None ? builtin.ToString() : mesh.MeshGuid + ":" + mesh.MeshFileId
                + (mesh.BoneNames != null ? "|" + string.Join('|', mesh.BoneNames) : "") + (mesh.Skinned ? "|skinned" : "");
            if (!byKey.TryGetValue(key, out var uri))
            {
                PhosMesh? phos = null;
                if (builtin == Builtin.Plane)
                    phos = Plane();
                else if (builtin == Builtin.Quad)
                    phos = Quad();
                else if (archive.Find(mesh.MeshGuid) is { File: not null } asset)
                {
                    try
                    {
                        phos = UnityMeshAsset.ReadFile(archive, asset, mesh.MeshFileId, mesh.BoneNames);
                    }
                    catch (Exception ex)
                    {
                        notes.Add($"{asset.Path}: the mesh could not be read ({ex.Message}).");
                    }
                    if (phos == null)
                        unread.Add(asset.Path);
                    else
                    {
                        // indexed as the renderer saved its weights, before flat shapes are stripped
                        shapes[key] = (phos.BlendShapes.ConvertAll(s => s.Name), phos.Submeshes.Count, BindScaleOf(mesh, phos));
                        ModelImporter.StripFlatShapes(phos, null, asset.Path);
                    }
                }
                uri = null;
                if (phos != null)
                {
                    var local = await localDB.SaveMeshAsync(phos).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(local))
                        uri = new Uri(local);
                }
                byKey[key] = uri;
            }
            if (shapes.TryGetValue(key, out var read))
            {
                mesh.ShapeNames = read.Names;
                mesh.Surfaces = read.Surfaces;
                mesh.BindScale = read.BindScale;
            }
            if (uri != null)
                baked[mesh] = uri;
        }
        if (unread.Count > 0)
            notes.Add("Meshes on added objects that could not be read: " + string.Join(", ", unread) + ".");
        return baked;
    }

    private static float BindScaleOf(UnityMeshRef mesh, PhosMesh phos)
    {
        int bone = mesh.Bones?.FindIndex(b => b != null) ?? -1;
        if (bone < 0 || bone >= phos.BoneCount)
            return 1f;
        var column = phos.GetBoneBindPose(bone).c0;
        return MathF.Sqrt(column.x * column.x + column.y * column.y + column.z * column.z);
    }

    // skeletons look bones up by name and the project doesnt bother keeping names unique, so each bone object gets a unique name
    private static void NameBones(UnityImportCandidate candidate)
    {
        var names = new Dictionary<UnityNodeRef, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mesh in candidate.Meshes)
        {
            if (mesh.Bones == null)
                continue;
            mesh.BoneNames = new List<string>(mesh.Bones.Count);
            for (int i = 0; i < mesh.Bones.Count; i++)
            {
                if (mesh.Bones[i] is not { } node)
                {
                    mesh.BoneNames.Add("Lost bone " + i.ToString(CultureInfo.InvariantCulture));
                    continue;
                }
                if (!names.TryGetValue(node, out var name))
                {
                    string plain = string.IsNullOrEmpty(node.Name) ? "Bone" : node.Name;
                    name = plain;
                    for (int n = 1; !used.Add(name); n++)
                        name = plain + "." + n.ToString(CultureInfo.InvariantCulture);
                    names[node] = name;
                }
                mesh.BoneNames.Add(name);
            }
        }
    }

    // world thread. one skeleton for every skinned mesh asset
    // when a model file brought the avatar rig, the meshes get their own skeleton over the same bones. with no model
    // file this is the rig too
    public static SkeletonBuilder? BuildSkeleton(UnityImportCandidate candidate, UnityAvatarBuilder.Assembly assembly, Slot model, bool asAvatar, UnityModelMeta meta)
    {
        var names = new List<string>();
        var bones = new Dictionary<string, Slot>(StringComparer.Ordinal);
        foreach (var mesh in candidate.Meshes)
        {
            if (mesh.Bones == null || mesh.BoneNames == null)
                continue;
            for (int i = 0; i < mesh.Bones.Count; i++)
                if (mesh.Bones[i] is { } node && assembly.Nodes.Resolve(node) is { } slot && bones.TryAdd(mesh.BoneNames[i], slot))
                    names.Add(mesh.BoneNames[i]);
        }
        if (candidate.OwnObjects)
        {
            // the humanoid table can point at an object no mesh is weighted to
            foreach (var node in candidate.AddedObjects)
                if (assembly.Nodes.Resolve(node) is { } slot)
                    bones.TryAdd(node.Name, slot);
            var settings = new ModelImportSettings
            {
                IsAvatarImport = asAvatar,
                SetupIK = asAvatar,
                GenerateColliders = !asAvatar,
                Rescale = false,
                Center = false,
            };
            var map = asAvatar && meta.HumanBones.Count > 0 ? meta.HumanoidMap() : null;
            var rig = ModelImporter.BuildSkeletonAndRig(names, model, bones, settings, new ModelImportResult(), map);
            SettleRest(rig);
            return rig;
        }
        if (names.Count == 0)
            return null;
        var skeleton = model.AddSlot("Mesh Skeleton").AttachComponent<SkeletonBuilder>();
        foreach (var name in names)
            skeleton.AddBone(name, bones[name], LocalPose(bones[name]));
        skeleton.RootBone.Target = names.Select(n => bones[n]).FirstOrDefault(b => !names.Any(o => !ReferenceEquals(bones[o], b) && b.IsDescendantOf(bones[o])))!;
        skeleton.IsBuilt.Value = true;
        return skeleton;
    }

    // turning the avatar to face front rotated the root's direct children. a model file has its own node there, here
    // a bone can be that child, so the rig's rest pose has to be its current pose
    private static void SettleRest(SkeletonBuilder? skeleton)
    {
        if (skeleton == null)
            return;
        int count = System.Math.Min(skeleton.BoneSlots.Count, skeleton.RestPoseTransforms.Count);
        for (int i = 0; i < count; i++)
            if (skeleton.BoneSlots[i] is { } bone && ReferenceEquals(bone.Parent, skeleton.Slot))
                skeleton.RestPoseTransforms[i] = LocalPose(bone);
    }

    private static float4x4 LocalPose(Slot slot)
        => float4x4.Translate(slot.LocalPosition.Value) * float4x4.Rotate(slot.LocalRotation.Value) * float4x4.Scale(slot.LocalScale.Value);

    // world thread. each mesh goes on its object's slot with the renderer's materials
    public static int Build(UnityImportCandidate candidate, UnityAvatarBuilder.Assembly assembly, Dictionary<UnityMeshRef, Uri> baked,
        Func<string, MaterialProvider?> materialFor, SkeletonBuilder? skeleton = null, UnityImportResult? result = null, bool colliders = false)
    {
        int built = 0;
        foreach (var mesh in candidate.Meshes)
        {
            if (assembly.Nodes.Resolve(mesh.Node) is not { } slot)
                continue;
            if (mesh.Skinned && BuiltinOf(mesh) == Builtin.None)
            {
                if (baked.TryGetValue(mesh, out var skin))
                {
                    BuildSkinned(mesh, slot, skin, skeleton, assembly, SurfaceMaterials(mesh, materialFor, result));
                    built++;
                }
                continue;
            }
            // one project unit in the slot's local units
            float size = 1f / MathF.Max(1e-6f, assembly.Nodes.UnitOf(slot));
            Component? source = BuiltinOf(mesh) switch
            {
                Builtin.Cube => Box(slot, size),
                Builtin.Sphere => Sphere(slot, size),
                Builtin.Capsule => Capsule(slot, size),
                Builtin.Cylinder => Cylinder(slot, size),
                _ => baked.TryGetValue(mesh, out var uri) ? Baked(slot, uri, size) : null,
            };
            if (source == null)
                continue;
            var renderer = slot.AttachComponent<MeshRenderer>();
            renderer.Mesh.Target = source;
            var materials = SurfaceMaterials(mesh, materialFor, result);
            if (materials.Count == 1 && materials[0] != null)
                renderer.Material.Target = materials[0]!;
            else if (materials.Count > 1)
                foreach (var material in materials)
                    renderer.Materials.Add(material!);
            renderer.Enabled.Value = mesh.Enabled;
            if (colliders)
                slot.AttachComponent<MeshCollider>().Mesh.Target = source;
            built++;
        }
        return built;
    }

    // one material per surface in order, null where the material isn't in the package
    // extra materials draw as more passes over the last surface, that surface's own material is the look
    private static List<MaterialProvider?> SurfaceMaterials(UnityMeshRef mesh, Func<string, MaterialProvider?> materialFor, UnityImportResult? result)
    {
        var materials = new List<MaterialProvider?>();
        for (int i = 0; i < mesh.Materials.Count && i < System.Math.Max(1, mesh.Surfaces); i++)
            materials.Add(mesh.Materials[i] is { } guid ? materialFor(guid) : null);
        if (result != null)
        {
            int matched = materials.Count(m => m != null);
            result.SurfacesMatched += matched;
            result.SurfacesUnmatched += System.Math.Max(1, mesh.Surfaces) - matched;
        }
        return materials;
    }

    private static void BuildSkinned(UnityMeshRef mesh, Slot slot, Uri uri, SkeletonBuilder? skeleton, UnityAvatarBuilder.Assembly assembly, List<MaterialProvider?> materials)
    {
        var provider = slot.AttachComponent<MeshProvider>();
        provider.URL.Value = uri;
        // mesh lengths are in project units, a model file's bones can be in its own unit, so the mesh is scaled by
        // the difference to bring the skin back to import size
        if (mesh.Bones is { Count: > 0 } && mesh.Bones.Find(b => b != null) is { } first && assembly.Nodes.Resolve(first) is { } bone)
        {
            float there = MathF.Abs(bone.GlobalScale.x) * mesh.BindScale;
            float wanted = MathF.Abs(assembly.Model.Parent?.GlobalScale.x ?? 1f);
            if (there > 1e-6f && MathF.Abs(wanted / there - 1f) > 1e-3f)
                provider.ImportScale.Value = wanted / there;
        }
        var renderer = slot.AttachComponent<SkinnedMeshRenderer>();
        renderer.MeshAsset.Target = provider;
        if (skeleton != null && mesh.Bones is { Count: > 0 })
            renderer.Skeleton.Target = skeleton;
        if (materials.Count > 0 && materials[0] != null)
            renderer.Material.Target = materials[0]!;
        if (materials.Count > 1)
            foreach (var material in materials)
                renderer.Materials.Add(material!);
        renderer.Enabled.Value = mesh.Enabled;
    }

    // saved renderer blendshape weights, written once the meshes load and the shapes have indices
    public static List<(SkinnedMeshRenderer Renderer, List<(string Name, string Shape, float Weight)> Shapes)> ShapeWeights(UnityImportCandidate candidate, UnityAvatarBuilder.Assembly assembly)
    {
        var result = new List<(SkinnedMeshRenderer, List<(string, string, float)>)>();
        foreach (var mesh in candidate.Meshes)
        {
            if (mesh.ShapeWeights == null || mesh.ShapeNames == null || assembly.Nodes.Resolve(mesh.Node)?.GetComponent<SkinnedMeshRenderer>() is not { } renderer)
                continue;
            var wanted = new List<(string, string, float)>();
            for (int i = 0; i < mesh.ShapeWeights.Count && i < mesh.ShapeNames.Count; i++)
                if (MathF.Abs(mesh.ShapeWeights[i]) > 1e-4f)
                    wanted.Add((mesh.ShapeNames[i], mesh.ShapeNames[i], mesh.ShapeWeights[i] / 100f));
            if (wanted.Count > 0)
                result.Add((renderer, wanted));
        }
        return result;
    }

    private static Component Box(Slot slot, float size)
    {
        var box = slot.AttachComponent<BoxMesh>();
        box.Size.Value = new float3(size, size, size);
        return box;
    }

    private static Component Sphere(Slot slot, float size)
    {
        var sphere = slot.AttachComponent<SphereMesh>();
        sphere.Radius.Value = 0.5f * size;
        return sphere;
    }

    private static Component Capsule(Slot slot, float size)
    {
        var capsule = slot.AttachComponent<CapsuleMesh>();
        capsule.Radius.Value = 0.5f * size;
        capsule.Height.Value = 2f * size;
        return capsule;
    }

    private static Component Cylinder(Slot slot, float size)
    {
        var cylinder = slot.AttachComponent<CylinderMesh>();
        cylinder.Radius.Value = 0.5f * size;
        cylinder.Height.Value = 2f * size;
        return cylinder;
    }

    private static Component Baked(Slot slot, Uri uri, float size)
    {
        var provider = slot.AttachComponent<MeshProvider>();
        provider.URL.Value = uri;
        if (MathF.Abs(size - 1f) > 1e-5f)
            provider.ImportScale.Value = size;
        return provider;
    }

    // ten units square, 11 x 11 verts, facing up. texture origin at the +X +Z corner in project space, -X +Z here
    internal static PhosMesh Plane()
    {
        var mesh = NewMesh(121);
        for (int j = 0; j <= 10; j++)
        {
            for (int i = 0; i <= 10; i++)
            {
                int at = j * 11 + i;
                mesh.RawPositions[at] = new float3(-5f + i, 0f, -5f + j);
                mesh.RawNormals[at] = float3.Up;
                mesh.RawTangents[at] = new float4(1f, 0f, 0f, 1f);
                mesh.SetUV(0, at, new float2(i / 10f, j / 10f));
            }
        }
        var submesh = new PhosTriangleSubmesh(mesh);
        mesh.Submeshes.Add(submesh);
        for (int j = 0; j < 10; j++)
        {
            for (int i = 0; i < 10; i++)
            {
                int a = j * 11 + i, b = a + 1, c = a + 11, d = c + 1;
                submesh.AddTriangle(a, b, c);
                submesh.AddTriangle(b, d, c);
            }
        }
        return mesh;
    }

    // one unit square facing -Z, texture upright and unmirrored from the front
    internal static PhosMesh Quad()
    {
        var mesh = NewMesh(4);
        var corners = new[]
        {
            (new float3(0.5f, -0.5f, 0f), new float2(0f, 1f)),
            (new float3(-0.5f, -0.5f, 0f), new float2(1f, 1f)),
            (new float3(0.5f, 0.5f, 0f), new float2(0f, 0f)),
            (new float3(-0.5f, 0.5f, 0f), new float2(1f, 0f)),
        };
        for (int i = 0; i < 4; i++)
        {
            mesh.RawPositions[i] = corners[i].Item1;
            mesh.RawNormals[i] = new float3(0f, 0f, -1f);
            mesh.RawTangents[i] = new float4(-1f, 0f, 0f, 1f);
            mesh.SetUV(0, i, corners[i].Item2);
        }
        var submesh = new PhosTriangleSubmesh(mesh);
        mesh.Submeshes.Add(submesh);
        submesh.AddTriangle(0, 3, 1);
        submesh.AddTriangle(3, 0, 2);
        return mesh;
    }

    internal static PhosMesh NewMesh(int vertices)
    {
        var mesh = new PhosMesh { HasNormals = true, HasTangents = true };
        mesh.HasUV0s = true;
        mesh.IncreaseVertexCount(vertices);
        return mesh;
    }
}
