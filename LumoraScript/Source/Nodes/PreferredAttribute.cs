// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// Changes the browser's default overload only. Saved graphs without sig still use the first declared overload; allow at most one Preferred per node. - xlinka
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class PreferredAttribute : Attribute
{
}
