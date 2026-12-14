// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Data/IDs/Is Empty", Description = "Whether the guid is all zeros: unset, or set to Empty Guid. The Is Empty under Lists checks a list for items.",
    Keywords = "uuid, unset, blank id")]
public sealed class IsEmptyGuid : ValueNode
{
    [return: Port("empty")] public static bool Run(Guid guid) => guid == Guid.Empty;
}
