// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// writes to the world from here come from every machine at once
[Node("Time/Ticks/On Local Frame", Description = "Every frame on every machine, each on its own, after the script's queued events.",
    Keywords = "update, tick, every frame, each frame, per frame, game loop, frame, local, client, every machine")]
[FormerName("OnLocalUpdate")]
public sealed class OnLocalFrame : EventNode<FrameTick>
{
}
