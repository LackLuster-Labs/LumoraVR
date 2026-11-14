// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// parallel lists, one row per universe and source. names are untrusted device text. Error empty on success
public readonly record struct SacnUniversesFound(ScriptList<int>? Universes, ScriptList<string>? Names, ScriptList<string>? SourceIds, int Count, string Error);
