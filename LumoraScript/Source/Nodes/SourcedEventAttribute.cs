// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// "source" binding names it, else the host listens where the script sits. compiler only carries the binding
// SourceType = bindings script type, slot by default. a non-slot source has nothing to listen to without one
// source null = it was bound and what it named didnt come back from a save, so it listens to nothing
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SourcedEventAttribute : Attribute
{
    public string SourceType { get; }

    public SourcedEventAttribute(string sourceType = "slot")
    {
        SourceType = sourceType;
    }
}
