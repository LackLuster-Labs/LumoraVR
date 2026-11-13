// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// Retain saved overloads but exclude them from new cards and form cycling. - xlinka
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class FormerFormAttribute : Attribute
{
}
