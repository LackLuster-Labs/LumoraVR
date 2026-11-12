// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// node constant as stored in the document. meaning depends on the port, the compiler converts and range checks it there
public sealed class GraphValue
{
    public GraphValueKind Kind { get; }
    public bool Bool { get; }
    public double Number { get; }
    public string? String { get; }
    public int Binding { get; }
    public double[] Numbers { get; }

    private GraphValue(GraphValueKind kind, bool boolean = false, double number = 0, string? text = null, int binding = 0,
        double[]? numbers = null)
    {
        Kind = kind;
        Bool = boolean;
        Number = number;
        String = text;
        Binding = binding;
        Numbers = numbers ?? Array.Empty<double>();
    }

    public static readonly GraphValue Null = new(GraphValueKind.Null);

    public static GraphValue Of(bool value) => new(GraphValueKind.Bool, boolean: value);

    public static GraphValue Of(double value)
        => double.IsFinite(value) ? new(GraphValueKind.Number, number: value) : throw new ArgumentException("not a finite number");

    public static GraphValue Of(string value) => new(GraphValueKind.String, text: value ?? throw new ArgumentNullException(nameof(value)));

    public static GraphValue OfBinding(int slot)
        => slot >= 0 ? new(GraphValueKind.Binding, binding: slot) : throw new ArgumentOutOfRangeException(nameof(slot));

    public static GraphValue Of(double[] values)
    {
        foreach (var value in values)
        {
            if (!double.IsFinite(value))
                throw new ArgumentException("not a finite number");
        }
        return new(GraphValueKind.Numbers, numbers: (double[])values.Clone());
    }

    // single value in graph spelling, for editors keeping constants outside a whole document
    public string ToJson() => GraphWriter.WriteValueText(this);

    public static GraphValue ParseJson(string json, GraphLimits? limits = null)
        => GraphReader.ReadValue(json, limits ?? GraphLimits.Default);

    // compiler's literal rules, for an editor checking a port type change
    public bool TryValidate(ScriptType type, out string error)
        => ConstantValue.TryConvert(this, type, out _, out error);

    public override string ToString() => Kind switch
    {
        GraphValueKind.Bool => Bool ? "true" : "false",
        GraphValueKind.Number => Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        GraphValueKind.String => $"\"{String}\"",
        GraphValueKind.Binding => $"binding {Binding}",
        GraphValueKind.Numbers => $"[{string.Join(", ", Numbers)}]",
        _ => "null",
    };
}
