// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Phos;

namespace Helio.UI;

[ComponentCategory("Hidden")]
public sealed class LocalMeshSource : ProceduralMesh
{
    private PhosMesh? _source;

    // what the renderer built from _source on the graphics worker in SurfacePacking, held for the hook. a rebuild
    // that didnt come with one drops it so the hook never shows a build of other geometry -xlinka
    private object? _incoming;
    private object? _built;

    public void SetMesh(PhosMesh mesh, object? built = null)
    {
        _source = mesh;
        SurfacePacking.Drop(_incoming);
        _incoming = null;
        // the wireframe bake rewrites the mesh after the copy, the build would show the unbaked one
        if (WireframeBarycentrics.Value)
            SurfacePacking.Drop(built);
        else
            _incoming = built;
        RegenerateMesh();
        // the batch's mesh is the graphics worker's again from here, reading it any later can catch it half rebuilt
        _source = null;
    }

    // for the hook, take once. the build of the mesh this holds now, or null
    public object? TakeBuilt()
    {
        var built = _built;
        _built = null;
        return built;
    }

    protected override void PrepareAssetUpdateData()
    {
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        if (_source == null)
        {
            // no new mesh was handed over, like on the build at start, so keep the copy thats already here - xlinka
            if (WireframeBarycentrics.Value)
            {
                SurfacePacking.Drop(_built);
                _built = null;
            }
            return;
        }
        CopyMesh(_source, mesh);
        SurfacePacking.Drop(_built);
        _built = _incoming;
        _incoming = null;
    }

    protected override void ClearMeshData()
    {
        _source = null;
        SurfacePacking.Drop(_incoming);
        SurfacePacking.Drop(_built);
        _incoming = null;
        _built = null;
    }

    private static void CopyMesh(PhosMesh source, PhosMesh target)
    {
        target.Clear();
        target.HasNormals = source.HasNormals;
        target.HasTangents = source.HasTangents;
        target.HasColors = source.HasColors;
        target.HasBoneBindings = source.HasBoneBindings;
        target.HasFlags = source.HasFlags;

        for (int channel = 0; channel < source.UVChannelCount; channel++)
        {
            target.SetHasUV(channel, true);
        }

        target.IncreaseVertexCount(source.VertexCount);

        CopyVertices(source, target);
        CopySubmeshes(source, target);
    }

    // whole channels at a time, not vertex by vertex, heavy panels copy big canvas meshes on submit
    private static void CopyVertices(PhosMesh source, PhosMesh target)
    {
        int count = source.VertexCount;
        Array.Copy(source.RawPositions, target.RawPositions, count);
        if (source.HasNormals)
            Array.Copy(source.RawNormals, target.RawNormals, count);
        if (source.HasTangents)
            Array.Copy(source.RawTangents, target.RawTangents, count);
        if (source.HasColors)
            Array.Copy(source.RawColors, target.RawColors, count);
        if (source.HasUV0s)
            Array.Copy(source.RawUV0s, target.RawUV0s, count);
        if (source.UVChannelCount > 1 && source.RawUV1s.Length >= count)
            Array.Copy(source.RawUV1s, target.RawUV1s, count);
        if (source.UVChannelCount > 2 && source.RawUV2s.Length >= count)
            Array.Copy(source.RawUV2s, target.RawUV2s, count);
        if (source.UVChannelCount > 3 && source.RawUV3s.Length >= count)
            Array.Copy(source.RawUV3s, target.RawUV3s, count);
    }

    private static void CopySubmeshes(PhosMesh source, PhosMesh target)
    {
        foreach (var submesh in source.Submeshes)
        {
            if (submesh is not PhosTriangleSubmesh sourceTriangleSubmesh)
            {
                continue;
            }

            var targetTriangleSubmesh = new PhosTriangleSubmesh(target);
            target.Submeshes.Add(targetTriangleSubmesh);

            int triangles = sourceTriangleSubmesh.Count;
            if (triangles == 0)
                continue;
            targetTriangleSubmesh.IncreaseCount(triangles);
            Array.Copy(sourceTriangleSubmesh.RawIndices, targetTriangleSubmesh.RawIndices, sourceTriangleSubmesh.IndexCount);
        }
    }
}
