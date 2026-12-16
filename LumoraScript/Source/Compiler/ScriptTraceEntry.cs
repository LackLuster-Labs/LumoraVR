// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// Global is the index of the counter for flow leaving NodeId by Exit, the host reads it to animate the wire
// not exported, a name per exit would cost more than the counter
// a relay exit has no counter, its count is Global plus the counters in Also - xlinka
public sealed record ScriptTraceEntry(string NodeId, string Exit, int Global)
{
    public IReadOnlyList<int> Also { get; init; } = Array.Empty<int>();
}
