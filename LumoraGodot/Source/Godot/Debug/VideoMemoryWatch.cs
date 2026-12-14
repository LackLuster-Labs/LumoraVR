// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Godot;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Debug;

internal static class VideoMemoryWatch
{
    // log only on a new high by this much, one line per real growth not every avatar coming and going
    // the node walk below isnt free in a big world
    private const long Step = 512L << 20;
    private const double IntervalSeconds = 2.0;

    private static double _timer;
    private static long _highest = -1;

    // read on the render thread and used a tick later. from main these getters wait on the render thread, 40-80 ms a
    // fucking read with it separate, and the device refuses main-thread calls there anyway
    private static readonly object Gate = new();
    private static readonly Callable Read = Callable.From(ReadOnRenderThread);
    private static int _queued;
    private static bool _have;
    private static bool _askedTotal;
    private static long _total, _pipelines, _textures, _buffers;
    private static string _device = string.Empty;

    public static void Tick(double delta, Node? root)
    {
        _timer += delta;
        if (_timer < IntervalSeconds || root == null)
            return;
        _timer = 0;

        if (System.Threading.Interlocked.CompareExchange(ref _queued, 1, 0) == 0)
            RenderingServer.CallOnRenderThread(Read);

        long total, pipelines, textures, buffers;
        string device;
        lock (Gate)
        {
            if (!_have)
                return;
            total = _total;
            pipelines = _pipelines;
            textures = _textures;
            buffers = _buffers;
            device = _device;
        }

        // renderer total includes the upload buffers, which live in system memory. the card itself only holds
        // textures + buffers -xlinka
        long card = textures + buffers;
        Lumora.Core.MemoryWatch.NoteRenderer(total, pipelines, Lumora.Core.Assets.ShaderBuildStatus.Held);
        Lumora.Core.MemoryWatch.NoteCard(card);
        // Keep sampling memory during joins, but leave the full scene walk until the headset has settled.
        if (Lumora.Core.Engine.PaceVrLoads || (_highest >= 0 && card - _highest < Step))
            return;
        long before = _highest;
        _highest = card;

        int instances = 0, skinned = 0, multimeshInstances = 0, particles = 0;
        long vertices = 0, shapeVertices = 0, biggestShapeVertices = 0;
        string biggest = string.Empty;
        var meshes = new HashSet<ulong>();
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            switch (node)
            {
                case MeshInstance3D mi:
                    instances++;
                    if (mi.Skin != null)
                        skinned++;
                    if (mi.Mesh is ArrayMesh mesh && meshes.Add(mesh.GetInstanceId()))
                    {
                        long meshVertices = 0;
                        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                            meshVertices += mesh.SurfaceGetArrayLen(s);
                        long meshShapes = meshVertices * mesh.GetBlendShapeCount();
                        vertices += meshVertices;
                        shapeVertices += meshShapes;
                        if (meshShapes > biggestShapeVertices)
                        {
                            biggestShapeVertices = meshShapes;
                            biggest = $"'{mi.Name}' {meshVertices} vertices x {mesh.GetBlendShapeCount()} shapes";
                        }
                    }
                    break;
                case MultiMeshInstance3D mm:
                    multimeshInstances += mm.Multimesh?.InstanceCount ?? 0;
                    break;
                case GpuParticles3D gp:
                    particles += gp.Amount;
                    break;
            }
            foreach (var child in node.GetChildren())
                stack.Push(child);
        }

        long staging = System.Math.Max(0L, total - card);
        LumoraLogger.Log($"VideoMemoryWatch: {card >> 20} MB on the card (was {(before < 0 ? "-" : (before >> 20).ToString())}): textures {textures >> 20} MB "
                       + $"({Lumora.Godot.Hooks.TextureAssetHook.DescribeHeld()}), buffers {buffers >> 20} MB; {staging >> 20} MB more in upload buffers "
                       + $"in system memory{device}; {instances} mesh instances ({skinned} skinned) over {meshes.Count} meshes, "
                       + $"{vertices} vertices, {shapeVertices} blend-shape vertices (most: {biggest}), "
                       + $"{multimeshInstances} multimesh instances, {particles} GPU particles");
    }

    private static void ReadOnRenderThread()
    {
        long total = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed);
        long pipelines = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsCanvas)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsMesh)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSurface)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsDraw)
            + (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.PipelineCompilationsSpecialization);
        long textures = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed);
        long buffers = (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed);
        string device = string.Empty;
        var rd = RenderingServer.GetRenderingDevice();
        // card size, read once. the settings page shows session usage against it
        if (!_askedTotal)
        {
            _askedTotal = true;
            long card = GraphicsCardMemory.Total(rd);
            if (card > 0)
            {
                Lumora.Core.MemoryWatch.NoteVideoTotal(card);
                LumoraLogger.Log($"VideoMemoryWatch: the graphics card has {card >> 20} MB");
            }
        }
        if (rd != null)
        {
            device = $"; device textures {(long)rd.GetMemoryUsage(RenderingDevice.MemoryType.Textures) >> 20} MB, "
                   + $"buffers {(long)rd.GetMemoryUsage(RenderingDevice.MemoryType.Buffers) >> 20} MB, "
                   + $"total {(long)rd.GetMemoryUsage(RenderingDevice.MemoryType.Total) >> 20} MB";
        }
        lock (Gate)
        {
            _total = total;
            _pipelines = pipelines;
            _textures = textures;
            _buffers = buffers;
            _device = device;
            _have = true;
        }
        System.Threading.Interlocked.Exchange(ref _queued, 0);
    }
}
