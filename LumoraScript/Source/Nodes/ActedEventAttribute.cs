// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// event triggered by one user's own hands, runs only on that user's machine
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ActedEventAttribute : Attribute
{
    // fires as the user moves around, like a beam passing over, not a deliberate action
    public bool InPassing { get; set; }
}
