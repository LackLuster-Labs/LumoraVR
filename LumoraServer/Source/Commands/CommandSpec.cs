// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Commands;

// Main = runs on the main thread, the rest is the console's own business - xlinka
public sealed record CommandSpec(string Verb, string Usage, string Help, bool Main, CommandArg First = CommandArg.None, CommandArg Second = CommandArg.None,
    bool TakesWorld = false);
