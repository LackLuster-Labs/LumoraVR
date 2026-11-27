// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;
using Lumora.Core.Components.Meshes;
using Lumora.Script;

namespace Lumora.Core.Components;

public enum ProbeUpdateMode
{
    Once,

    // six scene renders per frame per probe, use it deliberately
    Always,

    // renders no scene, shows Cubemap as stored from the capture point
    FromCubemap,
}
