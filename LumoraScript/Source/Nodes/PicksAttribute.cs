// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// Evaluate only the selected input so picks can guard invalid branches. Bool selects the second input when true, third when false; int zero selects the second input and out-of-range values return default. - xlinka
// Grows allows an int pick extra inputs up to the declared limit, encoded as type*count in sig. - xlinka
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class PicksAttribute : Attribute
{
    public int Grows { get; init; }
}
