// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

// display and parsing only; storage is unchanged
// Stored is the bare-input unit, defaulting to the quantity's base unit
// Unit and Imperial may auto-select by size; literal unit spellings are preserved
// Format applies in the displayed unit - xlinka
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class QuantityAttribute : Attribute
{
    public Type Kind { get; }

    public string Unit { get; }

    public string? Stored { get; set; }

    public string? Imperial { get; set; }

    public string? Format { get; set; }

    public QuantityAttribute(Type kind, string unit = "auto")
    {
        Kind = kind;
        Unit = unit;
    }
}
