// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Terminal;

public enum ConsoleKind
{
    // one line per event, no cursor moves, commands read a line at a time. services, panels, pipes - xlinka
    Plain,
    // logs above a pinned input line, history, Tab, and the live view - xlinka
    Prompt,
}
