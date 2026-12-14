// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Sync;

// nonstandard members need explicit copy support or the generic walk skips them
// nested references must still use the callers deferred copy phase - xlinka
public interface ISyncMemberCopy
{
    void CopyFromSource(ISyncMember source, Action<ISyncMember, ISyncMember> copyChild);
}
