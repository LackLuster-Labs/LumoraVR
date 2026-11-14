// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// fires where the save ran
[Node("World/Events/On World Saved", Description = "The world was saved and the save reached disk.")]
public sealed class OnWorldSaved : EventNode<SaveCompleted>
{
}
