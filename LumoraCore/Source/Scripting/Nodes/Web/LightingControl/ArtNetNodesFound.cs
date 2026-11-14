// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// three parallel lists, one row per output port, so a device with several repeats its address
// universe -1 = it answered but has no outputs. Error empty once found
public readonly record struct ArtNetNodesFound(ScriptList<string>? Addresses, ScriptList<string>? Names, ScriptList<int>? Universes, int Count, string Error);
