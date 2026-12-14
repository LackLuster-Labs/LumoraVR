// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// fires on every machine the frame after the change arrives, at most once a frame -xlinka
[Node("Variables/Synced/On Synced Changed", Description = "A synced value kept on the source object changed, came or went, by name.")]
[SourcedEvent]
public sealed class OnSyncedChanged : EventNode<SyncedChanged>
{
}
