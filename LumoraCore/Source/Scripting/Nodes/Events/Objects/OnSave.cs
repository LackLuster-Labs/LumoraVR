// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Flow/Lifetime/On Save", Description = "Right before the world, or an item holding these nodes, is saved, on the machine saving it. What it sets is in the save; anything after a Delay is not.",
    Keywords = "save, before save, saving, store, persist")]
[FormerName("OnSaving")]
public sealed class OnSave : EventNode<ObjectSaving>
{
}
