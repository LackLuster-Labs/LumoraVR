// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// one Local Value = the imports reading and writing it in the running flow's run, and what each run starts from:
// lanes for a value, the thing itself or a binding number for a handle, -1 when it isn't one
public sealed record ScriptLocalEntry(string NodeId, ScriptType Type, string GetImport, string SetImport)
{
    public ulong[] InitialLanes { get; init; } = Array.Empty<ulong>();

    public object? InitialThing { get; init; }

    public int InitialBinding { get; init; } = -1;
}
