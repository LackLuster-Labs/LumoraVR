// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Null NodeId means a graph-wide diagnostic. NeedsNewerBuild marks missing or newer node versions; Unfinished warns about an omitted node while allowing the rest to run. - xlinka
public sealed record CompileDiagnostic(DiagnosticSeverity Severity, string? NodeId, string Message)
{
    public bool NeedsNewerBuild { get; init; }

    public bool Unfinished { get; init; }

    public override string ToString() => NodeId == null ? $"{Severity}: {Message}" : $"{Severity} at {NodeId}: {Message}";
}
