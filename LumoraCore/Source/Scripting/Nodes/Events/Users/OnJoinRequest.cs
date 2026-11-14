// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Session/On Join Request", Capability.UsersRead, Description = "Someone asking the host to join, once they have proved who they are and passed the session's own rules.")]
public sealed class OnJoinRequest : EventNode<JoinRequested>
{
}
