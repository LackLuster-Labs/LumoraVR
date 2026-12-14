// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// missing saved fields retain their script initializers - xlinka
public sealed class PackageScriptInstance
{
    public string ObjectName { get; init; } = string.Empty;
    public Dictionary<string, PackageScriptValue> Values { get; } = new(StringComparer.Ordinal);

    // 1 none, 2 continuous, 3 manual as the behaviour stored it, 0 when it never said
    public int SyncMethod { get; init; }

    // field copy keeps empty objects out of the variable table or they get the behaviour's own object - xlinka
    public bool EmptyStaysEmpty { get; init; }
}
