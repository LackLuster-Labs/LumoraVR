// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

// Exports are the globals holding the drives function's last value for it, read like a stored variable's
public sealed record ScriptDriveEntry(string NodeId, int Binding, ScriptType FieldType, ScriptType ValueType,
    IReadOnlyList<string> Exports, string? OnExport = null, int HeardBinding = -1, int HeardCountBinding = -1);
