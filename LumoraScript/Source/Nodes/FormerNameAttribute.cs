// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// old class name saved graphs may still use, add one when renaming or merging a node. the old class goes in the same
// change or the names clash and this node gets dropped
// Signature = the "sig" an old card saved without one means here
// Ports = "old=new,old2=new2", the old cards port names onto this nodes, ins, outs and flow exits
// Values = "port=json;port2=json", inputs the old card never had, fixed at what a card saves for that port
// all read-time, nothing saved is rewritten -xlinka
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class FormerNameAttribute : Attribute
{
    public string Name { get; }

    public string Signature { get; init; } = string.Empty;

    public string Ports { get; init; } = string.Empty;

    public string Values { get; init; } = string.Empty;

    public FormerNameAttribute(string name)
    {
        Name = name;
    }
}
