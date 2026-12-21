// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

// what happens when a world goes away without anyone closing it - xlinka
public enum CrashPolicy
{
    Restart,
    Exit,
    KeepClosed,
}
