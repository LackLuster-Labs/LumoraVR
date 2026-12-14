// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Persistence;

namespace Lumora.Core.Components.Variables;

// keyed by value TYPE and name, a float "Size" and a float3 "Size" are separate variables and never get each other's writes
internal readonly struct VariableIdentity : IEquatable<VariableIdentity>
{
    public readonly Type Type;
    public readonly string Name;

    public VariableIdentity(Type type, string name)
    {
        Type = type;
        Name = name;
    }

    public bool Equals(VariableIdentity other)
        => Type == other.Type && string.Equals(Name, other.Name, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is VariableIdentity other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Type, StringComparer.Ordinal.GetHashCode(Name));
}
