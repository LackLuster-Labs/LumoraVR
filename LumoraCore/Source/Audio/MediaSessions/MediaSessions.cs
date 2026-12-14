// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Audio;

// test Android before Linux and exclude Wine from Windows media-control support - xlinka
public static class MediaSessions
{
    public static IMediaSessionSource? Open() => Pick();

    private static IMediaSessionSource? Pick()
    {
        try
        {
            if (OperatingSystem.IsAndroid())
                return null;
            if (OperatingSystem.IsWindows())
                return Engine.IsWine ? null : WindowsMediaSessionSource.TryCreate();
            if (OperatingSystem.IsLinux())
                return MprisMediaSessionSource.TryCreate();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MediaSessions: none on this machine: {ex.Message}");
        }
        return null;
    }
}
