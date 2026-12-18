// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Phos;
using LumoraMeshes = Lumora.Core.Components.Meshes;

namespace Lumora.Godot.Hooks;

// materials, renderer position and per submesh UV density go to texture streaming after a material change
// loaded meshes get measured once on a worker, settled generated ones only get measured here if they have
// streamable textures - xlinka
public abstract partial class MeshRendererHookBase<T, U> : ITextureStreamShape
{
    private const int GeneratedTriangleLimit = 4096;

    private readonly List<(MaterialAssetHook Material, int Submesh)> _streamSurfaces = new();
    private Aabb _streamBox;
    private bool _streamBoxKnown;
    private double[]? _generatedDensity;
    private long _generatedPrint;
    private bool _generatedWanted;
    private bool _generatedRefused;
    private bool _generatedAsked;

    // the materials without keeping their pictures whole, the sweep places this renderer for them
    private static object? DrawnOf(MaterialAsset? material)
        => material == null ? null : material.Hook is MaterialAssetHook hook ? hook.DrawnMaterial : material.GodotMaterial;

    private static object? SharedOf(MaterialAsset? material)
        => material == null ? null : material.Hook is MaterialAssetHook hook ? hook.DrawnSharedMaterial : material.SharedGodotMaterial;

    private void TellStreaming(int count)
    {
        if (!TextureStreaming.On || meshInstance == null)
            return;
        _streamSurfaces.Clear();
        for (int i = 0; i < count; i++)
        {
            int index = _surfaceSource?.SubmeshForSurface(i) ?? i;
            if (GetMaterialAsset(index)?.Hook is MaterialAssetHook material)
                _streamSurfaces.Add((material, index));
        }
        // the extra passes over the last surface sample pictures on that surface too
        if ((_extraPasses.Active || _extraOverlay != null) && _passFirst >= 0 && _passSubmesh >= 0)
        {
            for (int index = _passFirst; index < Owner.Materials.Count; index++)
            {
                if (GetMaterialAsset(index)?.Hook is MaterialAssetHook pass)
                    _streamSurfaces.Add((pass, _passSubmesh));
            }
        }
        if (meshInstance.Mesh is { } mesh)
        {
            _streamBox = mesh.GetAabb();
            _streamBoxKnown = true;
        }
        TextureStreaming.Wear(this, _streamSurfaces);
    }

    TextureStreamShow ITextureStreamShape.StreamShow
    {
        get
        {
            var instance = meshInstance;
            var owner = Owner;
            if (instance == null || !GodotObject.IsInstanceValid(instance) || owner == null || owner.IsDestroyed
                || owner.World is not { } world || world.Focus == Lumora.Core.World.WorldFocus.Background)
                return TextureStreamShow.Hidden;
            // drawn as one instance per surface, the split copies are what's visible
            if (owner.PerSurfaceOrdering || _perSurfaceInstances.Count > 0)
                return owner.Enabled ? TextureStreamShow.Whole : TextureStreamShow.Hidden;
            if (!instance.IsInsideTree() || !instance.IsVisibleInTree())
                return TextureStreamShow.Hidden;
            return world.IsUserspace || world.Focus != Lumora.Core.World.WorldFocus.Focused ? TextureStreamShow.Whole : TextureStreamShow.Shown;
        }
    }

    bool ITextureStreamShape.StreamBounds(long frame, out Vector3 low, out Vector3 high, out float areaScale)
    {
        low = high = default;
        areaScale = 0f;
        var instance = meshInstance;
        if (instance == null || !GodotObject.IsInstanceValid(instance) || (!_hasPlaced && !instance.IsInsideTree()))
            return false;
        Aabb box;
        if (_customBounds.Size != Vector3.Zero)
            box = _customBounds;
        else if (_streamBoxKnown)
            box = _streamBox;
        else
            return false;
        var placed = _hasPlaced ? _placed : instance.GlobalTransform;
        var world = placed * box;
        low = world.Position;
        high = world.End;
        var b = placed.Basis;
        areaScale = (float)TextureStreamMath.SmallestAreaScale(b.X.X, b.Y.X, b.Z.X, b.X.Y, b.Y.Y, b.Z.Y, b.X.Z, b.Y.Z, b.Z.Z);
        return true;
    }

    double ITextureStreamShape.StreamDensity(int submesh)
    {
        switch (Owner?.Mesh.Target)
        {
            case MeshProvider provider:
                return provider.Asset?.MeshData is { } mesh ? UvDensityCache.Get(mesh).Of(submesh) : double.NaN;
            case LumoraMeshes.ProceduralMesh:
                if (_generatedRefused)
                    return double.NaN;
                if (_generatedDensity != null)
                    return (uint)submesh < (uint)_generatedDensity.Length ? _generatedDensity[submesh] : double.NaN;
                AskForDensity();
                return -1.0;
            default:
                return double.NaN;
        }
    }

    // the measure happens in this renderer's next hook pass
    private void AskForDensity()
    {
        _generatedWanted = true;
        if (_generatedAsked)
            return;
        _generatedAsked = true;
        var owner = Owner;
        if (owner == null || owner.IsDestroyed)
            return;
        if (owner.World is { } world)
            world.RunSynchronously(() =>
            {
                if (!owner.IsDestroyed)
                    owner.MarkChangeDirty();
            });
        else
            owner.MarkChangeDirty();
    }

    // hook pass. a generated mesh is re-measured only when its data changed, spotted from a few of its values
    private void RefreshStreamDensity()
    {
        if (!_generatedWanted)
            return;
        _generatedAsked = false;
        if (Owner?.Mesh.Target is not LumoraMeshes.ProceduralMesh procedural || procedural.PhosMesh is not { } mesh)
        {
            _generatedDensity = null;
            _generatedRefused = true;
            _generatedPrint = 0;
            return;
        }
        long print = Print(mesh);
        if (print == _generatedPrint && (_generatedDensity != null || _generatedRefused))
            return;
        _generatedPrint = print;
        try
        {
            _generatedDensity = UvDensity.Surfaces(mesh, GeneratedTriangleLimit);
        }
        catch (System.Exception)
        {
            _generatedDensity = null;
        }
        _generatedRefused = _generatedDensity == null;
    }

    private static long Print(PhosMesh mesh)
    {
        var hash = new System.HashCode();
        hash.Add(mesh.VertexCount);
        hash.Add(mesh.Submeshes.Count);
        foreach (var submesh in mesh.Submeshes)
            hash.Add(submesh?.IndexCount ?? -1);
        var positions = mesh.RawPositions;
        var uvs = mesh.RawUV0s;
        int count = mesh.VertexCount;
        if (positions != null && positions.Length >= count && count > 0)
        {
            hash.Add(positions[0]);
            hash.Add(positions[count / 2]);
            hash.Add(positions[count - 1]);
        }
        if (uvs.Length >= count && count > 0)
        {
            hash.Add(uvs[0]);
            hash.Add(uvs[count / 2]);
            hash.Add(uvs[count - 1]);
        }
        return ((long)hash.ToHashCode() << 1) | 1L;
    }
}
