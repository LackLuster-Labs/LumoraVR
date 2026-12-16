// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// found and checked once then called as often as a node likes
// Call gives null when it failed, Fail already has the reason
public abstract class ScriptFunctionCall
{
    public abstract object?[]? Call(object?[] arguments);
}
