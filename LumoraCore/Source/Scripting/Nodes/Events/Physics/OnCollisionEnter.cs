// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Physics/Contacts/On Collision Enter", Description = "Something began touching the object bound as its source, else the one the nodes stand on.",
    Keywords = "collision, collide, hit, impact, contact, bump, touch")]
[SourcedEvent]
public sealed class OnCollisionEnter : EventNode<CollisionEntered>
{
}
