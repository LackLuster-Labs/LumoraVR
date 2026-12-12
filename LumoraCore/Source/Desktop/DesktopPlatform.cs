// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Desktop;

// the capture and input backends live in LumoraDesktop, the host hands its picker in once at startup.
// nothing handed in = no desktop, and an ask before then does not latch the answer - xlinka
public static class DesktopPlatform
{
    private static readonly object Gate = new();
    private static Func<IDesktopBackend?>? _pick;
    private static IDesktopBackend? _backend;
    private static bool _picked;

    public static void Use(Func<IDesktopBackend?> pick)
    {
        lock (Gate)
            _pick = pick;
    }

    public static IDesktopBackend? Backend
    {
        get
        {
            if (Volatile.Read(ref _picked))
                return _backend;
            lock (Gate)
            {
                if (_picked || _pick == null)
                    return _backend;
                try
                {
                    _backend = _pick();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Warn($"DesktopPlatform: no desktop capture: {ex.Message}");
                }
                Volatile.Write(ref _picked, true);
                return _backend;
            }
        }
    }

    public static bool IsSupported => Backend != null;
}
