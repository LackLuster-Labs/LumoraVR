// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// Key is "node.output". a graph edited while the Delay waits finds values by these and reads the default for one it lost
public readonly record struct ScriptCarried(string Key, ScriptType Type);
