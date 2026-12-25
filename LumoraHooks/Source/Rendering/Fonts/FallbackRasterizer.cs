// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Lumora.Godot.Hooks;

// rasterize in request order off main because one complex glyph can take several milliseconds - xlinka
internal static class FallbackRasterizer
{
    private static readonly ConcurrentQueue<(FontAssetHook Hook, int Codepoint)> Jobs = new();
    // emoji clusters to shape, after the glyphs something waits on and before any warming
    private static readonly ConcurrentQueue<(FontAssetHook Hook, string Cluster)> Clusters = new();
    // a bundled font's common glyphs kept for later, drawn only while no glyph something waits on is queued
    private static readonly ConcurrentQueue<(FontAssetHook.KeptWarm Warm, int Codepoint)> Warms = new();
    // one count per glyph or cluster in any of the lines
    private static readonly SemaphoreSlim Queued = new(0);
    private static Thread? _thread;
    private static readonly object Gate = new();

    public static void Queue(FontAssetHook hook, int codepoint)
    {
        Start();
        Jobs.Enqueue((hook, codepoint));
        Queued.Release();
    }

    public static void QueueCluster(FontAssetHook hook, string cluster)
    {
        Start();
        Clusters.Enqueue((hook, cluster));
        Queued.Release();
    }

    public static void Warm(FontAssetHook.KeptWarm warm, int codepoint)
    {
        Start();
        Warms.Enqueue((warm, codepoint));
        Queued.Release();
    }

    private static void Start()
    {
        if (_thread == null)
        {
            lock (Gate)
            {
                if (_thread == null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Fallback glyphs", Priority = ThreadPriority.BelowNormal };
                    _thread.Start();
                }
            }
        }
    }

    private static void Run()
    {
        while (true)
        {
            Queued.Wait();
            int codepoint = 0;
            try
            {
                if (Jobs.TryDequeue(out var job))
                {
                    codepoint = job.Codepoint;
                    job.Hook.RenderQueued(codepoint);
                }
                else if (Clusters.TryDequeue(out var cluster))
                {
                    cluster.Hook.ShapeQueued(cluster.Cluster);
                }
                else if (Warms.TryDequeue(out var warm))
                {
                    codepoint = warm.Codepoint;
                    warm.Warm.Draw(codepoint);
                }
            }
            catch (Exception ex)
            {
                Lumora.Core.Logging.Logger.Warn($"FallbackRasterizer: U+{codepoint:X4} failed: {ex.Message}");
            }
        }
    }
}
