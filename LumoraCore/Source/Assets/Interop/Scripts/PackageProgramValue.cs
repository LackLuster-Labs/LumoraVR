// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets.Interop.Scripts;

// integer widths share Integer storage and vectors keep their original lane order
// type references use Text - xlinka
public sealed class PackageProgramValue
{
    public PackageProgramValueKind Kind { get; init; }
    public bool Bool { get; init; }
    public long Integer { get; init; }
    public double Number { get; init; }
    public string? Text { get; init; }
    public double[] Lanes { get; init; } = System.Array.Empty<double>();
    public List<PackageProgramValue> Items { get; } = new();
    public Dictionary<string, PackageProgramValue> Members { get; } = new(StringComparer.Ordinal);

    public static readonly PackageProgramValue Null = new() { Kind = PackageProgramValueKind.Null };
    public static readonly PackageProgramValue Unknown = new() { Kind = PackageProgramValueKind.Unknown };

    public override string ToString() => Kind switch
    {
        PackageProgramValueKind.Bool => Bool ? "true" : "false",
        PackageProgramValueKind.Integer => Integer.ToString(CultureInfo.InvariantCulture),
        PackageProgramValueKind.Float or PackageProgramValueKind.Double => Number.ToString("R", CultureInfo.InvariantCulture),
        PackageProgramValueKind.String => "\"" + Text + "\"",
        PackageProgramValueKind.Type => "typeof(" + Text + ")",
        PackageProgramValueKind.Self => "self<" + Text + ">",
        PackageProgramValueKind.Array => Text + "[" + Items.Count.ToString(CultureInfo.InvariantCulture) + "]",
        PackageProgramValueKind.Lanes => "(" + string.Join(", ", Lanes) + ")",
        PackageProgramValueKind.Struct => Text + "{" + Members.Count.ToString(CultureInfo.InvariantCulture) + "}",
        PackageProgramValueKind.Null => "null",
        _ => "?",
    };
}
