// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Helio.UI;

public enum InteractionState
{
    Normal,
    Highlight,
    Pressed,
    Disabled,
}

public enum TintBlend
{
    [OldName("Explicit")]
    Default,
    Multiply,
    [OldName("Additive")]
    Add,
    [OldName("Direct")]
    Replace,
}
