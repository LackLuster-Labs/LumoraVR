// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components;

// Includes enabled skinned meshes. Falls back to colliders only when no renderer contributes bounds.
public static class SlotBoundsHelper
{
    public static bool TryComputeWorldBounds(Slot slot, out BoundingBox bounds)
        => TryComputeBounds(slot, space: null, out bounds, sources: null, out _);

    // slot-local so the box caches across moves and rotations
    // sources gets every component read, watch those for staleness
    public static bool TryComputeLocalBounds(Slot slot, out BoundingBox bounds, List<Component>? sources = null)
        => TryComputeBounds(slot, space: slot, out bounds, sources, out _);

    // also reports geometry that moves with no structure or component change, animator, skinned mesh, soft body
    // none of those invalidate a cached box so a caller has to re-measure on a clock, annoying -xlinka
    public static bool TryComputeLocalBounds(Slot slot, out BoundingBox bounds, List<Component>? sources,
        out bool animated)
        => TryComputeBounds(slot, space: slot, out bounds, sources, out animated);

    // this machines local slots too when the synced subtree has nothing to measure
    // a panel built per machine like a stream panel or a carried file is local slots under a synced root -xlinka
    public static bool TryComputeShownLocalBounds(Slot slot, out BoundingBox bounds)
        => TryComputeBounds(slot, space: slot, out bounds, sources: null, out _)
           || TryComputeBounds(slot, space: slot, out bounds, sources: null, out _, withLocal: true);

    private static bool TryComputeBounds(Slot slot, Slot? space, out BoundingBox bounds,
        List<Component>? sources, out bool animated, bool withLocal = false)
    {
        bounds = default;
        bounds.MakeEmpty();
        sources?.Clear();
        animated = false;
        if (slot == null || slot.IsDestroyed)
            return false;

        AccumulateRenderers(slot, space, ref bounds, sources, ref animated, withLocal);
        if (!IsValid(bounds))
            AccumulateColliders(slot, space, ref bounds, sources, withLocal);
        return IsValid(bounds);
    }

    // presence test not motion, an enabled idle animator counts
    // false positive = extra measurement per 0.5 s, false negative = stale box -xlinka
    private static bool IsAnimatedSource(Component component)
        => component is SkinnedMeshRenderer or Animator or SquishyBody;

    private static bool IsValid(in BoundingBox box)
        => box.Min.x <= box.Max.x && box.Min.y <= box.Max.y && box.Min.z <= box.Max.z;

    // inactive branches pruned by their own flag, a disabled far ancestor doesnt change the result -xlinka
    private static void AccumulateRenderers(Slot slot, Slot? space, ref BoundingBox bounds,
        List<Component>? sources, ref bool animated, bool withLocal, bool isRoot = true)
    {
        if (slot.IsDestroyed || (!isRoot && (!slot.ActiveSelf.Value || OwnParts.IsBody(slot))))
            return;

        foreach (var component in slot.Components)
        {
            if (component.IsDestroyed || !component.Enabled.Value)
                continue;
            if (IsAnimatedSource(component))
                animated = true;
            if (!TryGetRendererLocalBounds(component, out var local))
                continue;
            Encapsulate(slot, space, local, ref bounds);
            sources?.Add(component);
        }
        foreach (var child in slot.Children)
            AccumulateRenderers(child, space, ref bounds, sources, ref animated, withLocal, isRoot: false);
        if (!withLocal)
            return;
        foreach (var child in slot.LocalChildren)
            AccumulateRenderers(child, space, ref bounds, sources, ref animated, withLocal, isRoot: false);
    }

    private static void AccumulateColliders(Slot slot, Slot? space, ref BoundingBox bounds,
        List<Component>? sources, bool withLocal, bool isRoot = true)
    {
        if (slot.IsDestroyed || (!isRoot && (!slot.ActiveSelf.Value || OwnParts.IsBody(slot))))
            return;

        foreach (var component in slot.Components)
        {
            if (component is Collider { IsDestroyed: false } collider && collider.Enabled.Value)
            {
                var local = collider.GetLocalBounds();
                if (!IsValid(local))
                    continue;
                Encapsulate(slot, space, local, ref bounds);
                sources?.Add(collider);
            }
        }
        foreach (var child in slot.Children)
            AccumulateColliders(child, space, ref bounds, sources, withLocal, isRoot: false);
        if (!withLocal)
            return;
        foreach (var child in slot.LocalChildren)
            AccumulateColliders(child, space, ref bounds, sources, withLocal, isRoot: false);
    }

    // in its slot's local space. false when it's not a renderer or the mesh hasn't arrived yet
    public static bool TryGetRendererLocalBounds(Component component, out BoundingBox bounds)
    {
        switch (component)
        {
            case MeshRenderer renderer:
                switch (renderer.Mesh.Target)
                {
                    case ProceduralMesh procedural:
                        bounds = procedural.GetBoundingBox();
                        return IsValid(bounds);
                    case MeshProvider provider when provider.Asset != null:
                        bounds = provider.Asset.Bounds;
                        return IsValid(bounds);
                }
                break;

            case SkinnedMeshRenderer skinned when skinned.MeshAsset.Asset != null:
                // bind-pose bounds, live deformation isn't in the asset
                bounds = skinned.MeshAsset.Asset.Bounds;
                return IsValid(bounds);
        }
        bounds = default;
        return false;
    }

    // EXACT GEOMETRY

    public static void ForEachGeometryPoint(Slot slot, Slot space, Action<float3> visit)
    {
        if (slot == null || slot.IsDestroyed || space == null || space.IsDestroyed)
            return;
        VisitGeometry(slot, space, visit, isRoot: true);
    }

    public static bool TryComputeGeometryBounds(Slot slot, Slot space, out BoundingBox bounds)
    {
        var box = BoundingBox.Empty;
        ForEachGeometryPoint(slot, space, point => box.Encapsulate(point));
        bounds = box;
        return IsValid(box);
    }

    // sphere centred on the box middle, radius = farthest vertex
    public static bool TryFitSphere(Slot slot, out float3 centre, out float radius)
    {
        radius = 0f;
        if (!TryComputeGeometryBounds(slot, slot, out var bounds))
        {
            centre = float3.Zero;
            return false;
        }
        var middle = bounds.Center;
        float farthest = 0f;
        ForEachGeometryPoint(slot, slot, point => farthest = MathF.Max(farthest, (point - middle).LengthSquared));
        centre = middle;
        radius = MathF.Sqrt(farthest);
        return radius > 0f;
    }

    // upright cylinder on the slots Y axis, box middle, radius = farthest vertex from the axis, height = box height
    public static bool TryFitUpright(Slot slot, out float3 centre, out float radius, out float height)
    {
        radius = 0f;
        height = 0f;
        if (!TryComputeGeometryBounds(slot, slot, out var bounds))
        {
            centre = float3.Zero;
            return false;
        }
        var middle = bounds.Center;
        float farthest = 0f;
        ForEachGeometryPoint(slot, slot, point =>
        {
            float dx = point.x - middle.x, dz = point.z - middle.z;
            farthest = MathF.Max(farthest, dx * dx + dz * dz);
        });
        centre = middle;
        radius = MathF.Sqrt(farthest);
        height = bounds.Size.y;
        return radius > 0f || height > 0f;
    }

    private static void VisitGeometry(Slot slot, Slot space, Action<float3> visit, bool isRoot)
    {
        if (slot.IsDestroyed || (!isRoot && (!slot.ActiveSelf.Value || OwnParts.IsBody(slot))))
            return;

        foreach (var component in slot.Components)
        {
            if (component.IsDestroyed || !component.Enabled.Value)
                continue;
            var mesh = GeometryOf(component);
            if (mesh == null || mesh.VertexCount == 0)
                continue;
            var positions = mesh.RawPositions;
            int count = mesh.VertexCount;
            if (ReferenceEquals(slot, space))
            {
                for (int i = 0; i < count; i++)
                    visit(positions[i]);
            }
            else
            {
                var toSpace = slot.GetLocalToSpaceMatrix(space);
                for (int i = 0; i < count; i++)
                    visit(toSpace.MultiplyPoint(positions[i]));
            }
        }
        foreach (var child in slot.Children)
            VisitGeometry(child, space, visit, isRoot: false);
    }

    private static PhosMesh? GeometryOf(Component component) => component switch
    {
        MeshRenderer renderer => ConvexHullPointSource.GetMesh(renderer.Mesh.Target),
        SkinnedMeshRenderer skinned => skinned.MeshAsset.Asset?.MeshData,
        _ => null,
    };

    // transform all 8 corners, min/max alone breaks on rotated slots
    // null space = world, else the corners land in that slot's local space
    private static void Encapsulate(Slot slot, Slot? space, in BoundingBox local, ref BoundingBox bounds)
    {
        bool sameSpace = ReferenceEquals(slot, space);
        for (int i = 0; i < 8; i++)
        {
            var corner = new float3(
                (i & 1) == 0 ? local.Min.x : local.Max.x,
                (i & 2) == 0 ? local.Min.y : local.Max.y,
                (i & 4) == 0 ? local.Min.z : local.Max.z);
            if (sameSpace)
                bounds.Encapsulate(corner);
            else
            {
                var global = slot.LocalPointToGlobal(corner);
                bounds.Encapsulate(space == null ? global : space.GlobalPointToLocal(global));
            }
        }
    }
}
