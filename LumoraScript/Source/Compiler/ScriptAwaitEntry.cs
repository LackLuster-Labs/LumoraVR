// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Script;

// each answer export takes the payload, what the flow carried across the wait, then the word when it carries one.
// CarryImport is what the flow starting it hands those values to, null when it carries none
public sealed record ScriptAwaitEntry(string NodeId, IReadOnlyList<string> Exits, IReadOnlyList<string> Exports, Type PayloadType,
    NodeOverload Overload, bool CarriesWord = false)
{
    public IReadOnlyList<ScriptCarried> Carried { get; init; } = Array.Empty<ScriptCarried>();

    public string? CarryImport { get; init; }
}
