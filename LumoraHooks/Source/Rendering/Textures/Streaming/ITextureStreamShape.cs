// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;

namespace Lumora.Godot.Hooks;

// Main thread only. - xlinka
internal interface ITextureStreamShape
{
    TextureStreamShow StreamShow { get; }

    // world box of what it draws and the least world area one unit of mesh area takes. false when unknown
    bool StreamBounds(long frame, out Vector3 low, out Vector3 high, out float areaScale);

    // UV area per unit of mesh area the submeshs surface meets, see TextureStreamMath.CoveringDensity. negative while
    // its still being worked out, NaN when theres none to work out
    double StreamDensity(int submesh);
}
