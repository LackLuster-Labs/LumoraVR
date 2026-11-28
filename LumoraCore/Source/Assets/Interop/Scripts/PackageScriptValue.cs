// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

// vectors retain lane order and null Reference means an empty saved field - xlinka
public sealed class PackageScriptValue
{
    public PackageScriptValueKind Kind { get; init; }
    public bool Bool { get; init; }
    public double Number { get; init; }
    public string? Text { get; init; }
    public double[] Numbers { get; init; } = Array.Empty<double>();
    public object? Reference { get; init; }
    public List<PackageScriptValue> Items { get; } = new();

    public static readonly PackageScriptValue Nothing = new() { Kind = PackageScriptValueKind.Null };

    public static PackageScriptValue Of(bool value) => new() { Kind = PackageScriptValueKind.Bool, Bool = value };
    public static PackageScriptValue Of(double value) => new() { Kind = PackageScriptValueKind.Number, Number = value };
    public static PackageScriptValue Of(string value) => new() { Kind = PackageScriptValueKind.String, Text = value };
    public static PackageScriptValue Of(double[] lanes) => new() { Kind = PackageScriptValueKind.Numbers, Numbers = lanes };
    public static PackageScriptValue To(object? reference) => new() { Kind = PackageScriptValueKind.Reference, Reference = reference };

    public override string ToString() => Kind switch
    {
        PackageScriptValueKind.Bool => Bool ? "true" : "false",
        PackageScriptValueKind.Number => Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        PackageScriptValueKind.String => "\"" + Text + "\"",
        PackageScriptValueKind.Numbers => "[" + string.Join(", ", Numbers) + "]",
        PackageScriptValueKind.Reference => Reference == null ? "none" : "ref " + Reference,
        PackageScriptValueKind.List => "[" + Items.Count + " items]",
        _ => "null",
    };
}
