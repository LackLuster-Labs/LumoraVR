// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Logging;

// ordered by severity, unlike the game logger's own enum - xlinka
public enum ServerLogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}
