// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Script;

[Node("Logic/Any", Description = "Returns true when at least one component of a boolean vector is true.",
    Keywords = "some, any true, bool vector")]
public sealed class Any : ValueNode
{
    public static bool Run(bool2 value) => value.Any;
    public static bool Run(bool3 value) => value.Any;
    public static bool Run(bool4 value) => value.Any;
}
