// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// Focused is the world in front on this machine now, null unless the graph is wholly the person's own
public readonly record struct WorldFocusLost(ScriptWorld? Focused);
