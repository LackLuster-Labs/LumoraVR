// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Host;

public enum SaveState
{
    Saving,
    // written here, an inventory save still has to upload - xlinka
    Saved,
    // the account service has it, or it was a local file and there was nothing to upload - xlinka
    Synced,
    Failed,
}
