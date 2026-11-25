// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

// deferred load actions run lowest first, these three steps only work in this order
internal static class VariableLoadOrder
{
    public const int Scope = 0;
    public const int Binding = 5;
    public const int Reset = 10;
}
