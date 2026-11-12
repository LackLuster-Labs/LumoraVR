// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// event entry point, export the host calls with the payload lanes
// SourceBinding for a sourced event, -1 the scripts own slot, NoSource nothing
public sealed record ScriptEventEntry(string NodeId, string EventName, string Export, Type PayloadType, NodeOverload Overload,
    int SourceBinding = -1, float IntervalSeconds = 0f)
{
    // bound to something that didnt survive the save. falling back to the scripts own slot would fire on the wrong bloody object
    public const int NoSource = -2;
}
