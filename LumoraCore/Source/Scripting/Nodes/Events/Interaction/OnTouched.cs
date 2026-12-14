// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("UI/Buttons/On Touched", Description = "Reports press, hold and release interactions with a touch control, including the hand and touch position.",
    Keywords = "touch, poke, finger, fingertip, press")]
[SourcedEvent]
[ActedEvent]
public sealed class OnTouched : EventNode<ControlTouched>
{
}
