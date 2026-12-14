// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Stream Chat/On Message", Description = "A message in the live chat of the stream chat reader on the source object, the nodes' own when none is bound.",
    Keywords = "chat, stream, live chat, viewer, chat message")]
[SourcedEvent]
public sealed class OnStreamChatMessage : EventNode<StreamChatMessage>
{
}
