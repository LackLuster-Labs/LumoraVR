// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Events/On Duplicated", Description = "Once, in the copy, when the object these nodes stand on was duplicated: right after the copy's own start, on the machine that made the copy.")]
public sealed class OnDuplicated : EventNode<ObjectDuplicated>
{
}
