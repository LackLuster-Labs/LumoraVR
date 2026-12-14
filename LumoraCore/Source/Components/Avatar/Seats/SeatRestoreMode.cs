// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

public enum SeatRestoreMode
{
    None,
    // relative to the seat, so a moved seat carries the exit spot with it
    SeatRelative,
    // exact world pose, even if the seat has since moved
    WorldTransform,
    Reference,
}
