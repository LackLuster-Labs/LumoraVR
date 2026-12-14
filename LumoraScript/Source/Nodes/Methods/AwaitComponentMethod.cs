// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// next runs at once, returned once the method's task is done with what it gave, failed with why. writes it makes after
// its first wait still go through the gate as this graph -xlinka
[Node("World/Components/Call Method And Wait", Capability.WorldWrite, Description = "Calls a component's method that finishes later, then runs returned with what it gave back, or failed with the reason. Set its ports to the method's.",
    Keywords = "invoke async, await method, call and wait, task, method result later")]
public sealed class AwaitComponentMethod : ScriptNode
{
}
