// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public readonly record struct ScriptAnswer(string NodeId, string Exit, object Payload, int Word = 0, object? Mark = null);
