// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Assets;

// rank queued loads by viewer distance with penalties for hidden or out-of-view objects
// priority changes order only and never prevents loading - xlinka
internal sealed class AssetLoadOrder
{
    private const double SliceMs = 0.3;
    private const double BehindFactor = 2.0;
    private const double BehindExtra = 4.0;
    private const double HiddenExtra = 1000.0;
    // cos of the half angle that counts as in view, a wide one so peripheral stuff isnt shoved back
    private const float InViewCos = 0.35f;

    private static readonly ConditionalWeakTable<World, AssetLoadOrder> Orders = new();

    private readonly List<Component> _renderers = new();
    private readonly Dictionary<Component, int> _at = new();
    private int _next;

    private static AssetLoadOrder For(World world) => Orders.GetValue(world, static _ => new AssetLoadOrder());

    // renderers come in through their DormantDraw, the one place both renderer kinds start and stop
    public static void Track(Component renderer)
    {
        if (renderer.World is not { IsUserspace: false } world)
            return;
        var order = For(world);
        lock (order._renderers)
        {
            if (order._at.ContainsKey(renderer))
                return;
            order._at[renderer] = order._renderers.Count;
            order._renderers.Add(renderer);
        }
    }

    public static void Untrack(Component renderer)
    {
        if (renderer.World is not { } world || !Orders.TryGetValue(world, out var order))
            return;
        lock (order._renderers)
        {
            if (!order._at.Remove(renderer, out int index))
                return;
            int last = order._renderers.Count - 1;
            if (index != last)
            {
                var moved = order._renderers[last];
                order._renderers[index] = moved;
                order._at[moved] = index;
            }
            order._renderers.RemoveAt(last);
        }
    }

    // world thread, from the world's update
    public static void Tick(World world)
    {
        if (!Orders.TryGetValue(world, out var order) || ContentTurns.Waiting == 0)
            return;
        var root = world.LocalUser?.Root;
        if (root == null || root.IsDestroyed)
            return;
        order.Step(root.HeadPosition, root.HeadRotation * float3.Backward);
    }

    private void Step(float3 eye, float3 forward)
    {
        long started = Stopwatch.GetTimestamp();
        long budget = (long)(SliceMs * Stopwatch.Frequency / 1000.0);
        lock (_renderers)
        {
            int count = _renderers.Count;
            for (int done = 0; done < count; done++)
            {
                if (_next >= count)
                    _next = 0;
                var renderer = _renderers[_next++];
                if (!renderer.IsDestroyed)
                    Offer(renderer, eye, forward);
                if ((done & 7) == 7 && Stopwatch.GetTimestamp() - started > budget)
                    break;
            }
        }
    }

    private static void Offer(Component renderer, float3 eye, float3 forward)
    {
        var slot = renderer.Slot;
        if (slot == null)
            return;
        float3 to = slot.GlobalPosition - eye;
        double distance = to.Length;
        double rank = distance;
        if (distance > 0.5 && float3.Dot(to / (float)distance, forward) < InViewCos)
            rank = distance * BehindFactor + BehindExtra;
        if (!renderer.Enabled.Value || !slot.IsActive)
            rank += HiddenExtra;

        SyncAssetList<MaterialAsset>? materials;
        switch (renderer)
        {
            case MeshRenderer mesh:
                (mesh.Mesh.Target as ILoadRanked)?.OfferRank(rank);
                materials = mesh.Materials;
                break;
            case SkinnedMeshRenderer skinned:
                (skinned.MeshAsset.Target as ILoadRanked)?.OfferRank(rank);
                materials = skinned.Materials;
                break;
            default:
                return;
        }
        int n = materials.Count;
        for (int i = 0; i < n; i++)
            (materials.GetElement(i).Target as ILoadRanked)?.OfferRank(rank);
    }
}
