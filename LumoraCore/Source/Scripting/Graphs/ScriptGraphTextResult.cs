// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components.Scripting;
using Lumora.Script.LoomSharp;

namespace Lumora.Core.Scripting;

public enum ScriptGraphTextOutcome
{
    Applied,
    Unchanged,
    // the text doesnt read, nothing written
    Problems,
    Refused,
    // the nodes went away
    Gone,
}

public sealed class ScriptGraphTextResult
{
    public ScriptGraphTextOutcome Outcome { get; init; }
    public IReadOnlyList<LoomDiagnostic> Diagnostics { get; init; } = System.Array.Empty<LoomDiagnostic>();
    public IReadOnlyList<string> Notes { get; init; } = System.Array.Empty<string>();
    public int Added { get; init; }
    public int Changed { get; init; }
    public int Removed { get; init; }
    public int Moved { get; init; }

    // the nodes the text stands for once applied, so a panel can find the group again after a regroup
    public IReadOnlyList<ScriptGraphNode> Nodes { get; init; } = System.Array.Empty<ScriptGraphNode>();

    public string? Refusal { get; init; }
    public User? AskFirst { get; init; }

    public bool Wrote => Outcome == ScriptGraphTextOutcome.Applied;
}
