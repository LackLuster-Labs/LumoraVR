// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

public enum WebOutcome
{
    Response,

    // nothing usable came back, address refused, connection failed, timed out or a limit was hit
    Failed,

    Denied,
}
