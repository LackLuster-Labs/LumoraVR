// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// a Function as a value, the script slot it lives on and its name. called through Call Function Value the way Run
// Script Function calls one, so its ports are checked at the call and a missing or mismatched one fails there - xlinka
public sealed class ScriptFunctionRef : IEquatable<ScriptFunctionRef>
{
    public object Target { get; }

    public string Name { get; }

    public ScriptFunctionRef(object target, string name)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Name = name ?? string.Empty;
    }

    public bool Equals(ScriptFunctionRef? other)
        => other != null && ReferenceEquals(Target, other.Target) && string.Equals(Name, other.Name, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ScriptFunctionRef other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Target), Name);

    public override string ToString() => Name;
}
