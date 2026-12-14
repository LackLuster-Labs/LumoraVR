// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;
using Lumora.Core.Components.Meshes;
using Lumora.Script;

namespace Lumora.Core.Components;

public enum ProbeAmbientMode
{
    Disabled,

    Environment,

    // for interiors the sky cannot see into
    Color,
}
