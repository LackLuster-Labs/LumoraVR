// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Desktop;

public static class DesktopCaptures
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, DesktopCapture> Captures = new();
    private static readonly Dictionary<DesktopCapture, int> Holds = new();

    public static DesktopCapture? Get(string key)
    {
        var backend = DesktopPlatform.Backend;
        if (string.IsNullOrEmpty(key) || backend == null)
            return null;
        lock (Gate)
        {
            if (Captures.TryGetValue(key, out var capture))
                return capture;
        }
        foreach (var display in backend.Displays())
        {
            if (display.Key == key)
                return For(display);
        }
        return null;
    }

    public static DesktopCapture Hold(DesktopDisplay display)
    {
        lock (Gate)
        {
            var capture = For(display);
            Holds.TryGetValue(capture, out int holds);
            Holds[capture] = holds + 1;
            if (holds == 0)
                capture.Start();
            return capture;
        }
    }

    public static void Release(DesktopCapture capture)
    {
        lock (Gate)
        {
            if (!Holds.TryGetValue(capture, out int holds))
                return;
            if (holds > 1)
            {
                Holds[capture] = holds - 1;
                return;
            }
            Holds.Remove(capture);
            capture.Stop();
        }
    }

    // keyed by adapter and output only. a resolution change drops the duplication and the capture reopens at the new
    // size
    // monitor position is the page's concern, not the capture's
    private static DesktopCapture For(DesktopDisplay display)
    {
        lock (Gate)
        {
            if (Captures.TryGetValue(display.Key, out var existing))
                return existing;
            var capture = DesktopPlatform.Backend!.CreateCapture(display);
            Captures[display.Key] = capture;
            return capture;
        }
    }
}
