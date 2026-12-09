// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// runs once more after the nodes are gone so it can only reach what is still standing -xlinka
[Node("Flow/Lifetime/On Before Destroy", Description = "Their object, or this node's slot, is being destroyed or deleted, on every machine that sees it. The nodes' last flow: it can reach other things, not the object going. Nothing after a Delay in it runs.",
    Keywords = "destroyed, deleted, removed, last, goodbye, before destroy")]
[FormerName("OnDestroying")]
public sealed class OnBeforeDestroy : EventNode<ObjectDestroying>
{
}
