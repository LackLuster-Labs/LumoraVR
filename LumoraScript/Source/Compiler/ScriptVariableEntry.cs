// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script;

// live graph swap carries values over by name and type. the handle collector treats handle-typed ones as roots
public sealed record ScriptVariableEntry(string NodeId, string Name, ScriptType Type, IReadOnlyList<string> Exports);
