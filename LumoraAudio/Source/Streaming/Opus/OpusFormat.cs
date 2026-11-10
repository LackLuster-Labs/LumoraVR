// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

internal static class OpusFormat
{
    // chained files play the first link only, later links can change channels, pre-skip and gain -xlinka
    public static ClipLayout? TryRead(ClipByteReader reader, out string? error)
    {
        try
        {
            var index = OpusPageIndex.Build(reader, out error);
            return index == null ? null : new OpusLayout(index);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or NotSupportedException or UnauthorizedAccessException)
        {
            error = "this Opus file could not be read.";
            return null;
        }
    }
}
