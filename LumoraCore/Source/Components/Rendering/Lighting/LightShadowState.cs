// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components;

public enum LightShadowState
{
    Unknown,
    Off,
    Drawn,
    Dropped,
    Sun,
    Standalone,
    Hidden,
}
