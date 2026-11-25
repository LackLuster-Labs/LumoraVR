// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

internal interface IUserRow
{
    SyncRef<User> User { get; }

    Sync<string> UserKey { get; }
}
