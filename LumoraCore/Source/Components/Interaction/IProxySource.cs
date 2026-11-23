// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public interface IProxySource
{
    // null when there is nothing to pull
    IGrabbable? TryCreateProxy(Grabber grabber, in float3 spawnPoint);
}
