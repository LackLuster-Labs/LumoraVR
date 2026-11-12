// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// run count of flow leaving NodeId by Exit, an exported global the host reads to animate the wire
// a relay exit has no counter, its count is Export plus Also, the counters of the exits that feed it
public sealed record ScriptTraceEntry(string NodeId, string Exit, string Export)
{
    public IReadOnlyList<string> Also { get; init; } = Array.Empty<string>();
}
