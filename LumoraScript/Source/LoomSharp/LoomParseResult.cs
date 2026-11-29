// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// Graph is null when the text has an error. Unplaced are nodes the layout had no line for, each with a fresh id and
// no position, Unmatched the layout ids no node took. Refs are the ref lines with any path hints, in binding order
// applying text to live nodes starts here: match each of Unit's sites to the node it came from, then diff -xlinka
public sealed class LoomParseResult
{
    public ScriptGraph? Graph { get; internal set; }
    public LoomUnit? Unit { get; internal set; }
    public List<LoomDiagnostic> Diagnostics { get; } = new();
    public List<LoomLayoutLine> Unplaced { get; } = new();
    public List<string> Unmatched { get; } = new();
    public List<LoomRefItem> Refs { get; } = new();

    public bool Success => Graph != null;
}
