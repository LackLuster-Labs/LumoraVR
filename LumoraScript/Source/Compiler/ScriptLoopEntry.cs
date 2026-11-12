// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// one waiting loop or Waiting Sequence = the export its turns run in, taking what the loop carried then a stack start
// and the loop's word. KeepImport hands those carried values to the host as the loop opens, null when it carries none
// an action that waits has no turns, its DoneExport runs what follows it once what it set off is done, taking its
// Outputs and whether it failed first, then what it carried, a stack start and the word it was reached in
public sealed record ScriptLoopEntry(string NodeId, string? TurnExport)
{
    public IReadOnlyList<ScriptCarried> Carried { get; init; } = Array.Empty<ScriptCarried>();

    public string? KeepImport { get; init; }

    public string? DoneExport { get; init; }

    public IReadOnlyList<NodePort> Outputs { get; init; } = Array.Empty<NodePort>();

    public string? OutImport { get; init; }
}
