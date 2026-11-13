// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// each exit runs as its own call, nothing the starting chain computed survives, outputs are only readable there -xlinka
public abstract class AwaitNode<TPayload> : ScriptNode where TPayload : struct
{
}
