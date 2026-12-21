// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

public enum SaveTarget
{
    // back over the inventory item or file it came from - xlinka
    Source,
    // a file in the server's data folder, opened instead of where it came from on the next start - xlinka
    Local,
    None,
}
