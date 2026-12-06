// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

internal static class GcCollectionHistory
{
    internal static bool IsAvailable { get; } = Probe();

    private static bool Probe()
    {
        try
        {
            // mono has heap totals but throws for collection history - xlinka
            GC.GetGCMemoryInfo(GCKind.Any);
            return true;
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }
}
