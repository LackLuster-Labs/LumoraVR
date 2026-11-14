// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// Total is what the device claims, a lost packet can leave it above Count. Error empty once found
public readonly record struct ArtNetFixturesFound(ScriptList<string>? Uids, int Count, int Total, string Error);
