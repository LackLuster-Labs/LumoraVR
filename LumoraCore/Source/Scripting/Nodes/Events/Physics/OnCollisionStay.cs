// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// runs from the frame after contact begins until the frame it ends, where the moving body is simulated -xlinka
[Node("Physics/Contacts/On Collision Stay", Description = "Every frame, once for each thing still touching the object bound as its source, else the one the nodes stand on, from the frame after it began touching until the frame it stops.",
    Keywords = "collision, collide, contact, touch, touching")]
[SourcedEvent]
public sealed class OnCollisionStay : EventNode<CollisionStaying>
{
}
