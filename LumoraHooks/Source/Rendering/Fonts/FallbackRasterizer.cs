// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Lumora.Godot.Hooks;

// rasterize in request order off main because one complex glyph can take several milliseconds - xlinka
internal static class FallbackRasterizer
{
    private static readonly BlockingCollection<(FontAssetHook Hook, int Codepoint)> Jobs = new();
    private static Thread? _thread;
    private static readonly object Gate = new();

    public static void Queue(FontAssetHook hook, int codepoint)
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
        Jobs.Add((hook, codepoint));
    }

    private static void Run()
    {
        foreach (var (hook, codepoint) in Jobs.GetConsumingEnumerable())
        {
            try
            {
                hook.RenderQueued(codepoint);
            }
            catch (Exception ex)
            {
                Lumora.Core.Logging.Logger.Warn($"FallbackRasterizer: U+{codepoint:X4} failed: {ex.Message}");
            }
        }
    }
}
