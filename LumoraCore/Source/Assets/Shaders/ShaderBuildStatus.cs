// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets;

// world manager holds a new worlds focus while above zero. platform sets the provider, unset reads zero
public static class ShaderBuildStatus
{
    public static Func<int>? PendingProvider { get; set; }

    public static int Pending => PendingProvider?.Invoke() ?? 0;

    // built shaders kept alive, for the memory log. main thread only
    public static Func<int>? HeldProvider { get; set; }

    public static int Held => HeldProvider?.Invoke() ?? 0;
}
