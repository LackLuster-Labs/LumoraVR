// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// "fn" names it. recursion allowed, an If ends it
// a waiting Function, Delay, await or a call to one in its body, returns later so next runs as a separate call
[Node("Flow/Functions/Call Function", Description = "Runs a Function's body as a step of the flow that reaches it, and carries on at next with what it gave back. \"fn\" names the Function; its inputs are what that Function takes and its outputs what it gives. Drop a wire on this title to give the Function another input or output of that wire's type.")]
public sealed class CallFunction : ScriptNode
{
}
