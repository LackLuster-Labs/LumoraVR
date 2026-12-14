// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// script type name and units, base unit first
public interface IScriptQuantityKind
{
    static abstract string Name { get; }
    static abstract ScriptUnit[] Units { get; }
}
