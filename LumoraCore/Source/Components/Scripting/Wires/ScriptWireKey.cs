// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Scripting;

// Owner is the reading node for an input feed, the node the flow leaves for an exit
public readonly record struct ScriptWireKey(ScriptGraphNode Owner, bool Exit, string Port);
