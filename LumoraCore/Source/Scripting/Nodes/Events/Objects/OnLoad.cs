// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Lifetime/On Load", Description = "Once, right after On Start, when this node came from saved data on this machine: the world opening, an item spawned, a late joiner's copy. A node placed fresh never hears it.",
    Keywords = "loaded, on load, spawned, opened, restore, saved data")]
[FormerName("OnLoaded")]
public sealed class OnLoad : EventNode<ObjectLoaded>
{
}
