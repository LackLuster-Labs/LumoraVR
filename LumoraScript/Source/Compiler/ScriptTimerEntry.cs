// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// one Delay node = the export that runs what comes after it, taking what the flow carried across the wait then the
// waiting Functions call word it was armed in when it carries one. CarryImport is what a flow arming it hands those
// values to, null when it carries none
public sealed record ScriptTimerEntry(string NodeId, string Export, bool CarriesWord = false)
{
    public IReadOnlyList<ScriptCarried> Carried { get; init; } = Array.Empty<ScriptCarried>();

    public string? CarryImport { get; init; }

    public bool InFrames { get; init; }
}
