// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.Networking.Sync;

public interface ISyncObject
{
    List<ISyncMember> SyncMembers { get; }

    RefID ReferenceID { get; }

    bool IsAuthority { get; }
}
