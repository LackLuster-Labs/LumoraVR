// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Media;

// sits on the canvas slot, a scroll list under the pointer gets the wheel first
[ComponentCategory("Hidden")]
public sealed class MediaWheel : Component, IUIScrollHandler
{
    internal Func<UIInteractionContext, float2, bool>? Turned;

    public bool HandleScroll(in UIInteractionContext context, in float2 axis) => Turned?.Invoke(context, axis) == true;
}
