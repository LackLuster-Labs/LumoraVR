// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Avatar;

public interface IRenderSettingsSource : IWorldElement
{
    float? NearClip { get; }
    float? FarClip { get; }
}
