// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Scripting;

// a field inside another member exposed as its own type
// Member is the real sync element, write checks change stamps and drives all go to it. Owner is what a node binds to
internal interface IFieldView
{
    SyncElement Member { get; }
    IWorldElement Owner { get; }
}
