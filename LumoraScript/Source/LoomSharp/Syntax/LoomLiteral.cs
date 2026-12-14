// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script.LoomSharp;

public sealed class LoomLiteral : LoomExpression
{
    public LoomLiteralKind Kind { get; set; }
    public bool Bool { get; set; }
    public double Number { get; set; }
    public string? Text { get; set; }
    public double[] Numbers { get; set; } = Array.Empty<double>();
    public int Binding { get; set; }

    // a number's type by how it is spelled: int, long, float or double, null when that doesnt matter. it types an
    // operator's operand, everywhere else the input it lands on decides what the number is
    public string? NumberType { get; set; }

    public static LoomLiteral Of(GraphValue value) => value.Kind switch
    {
        GraphValueKind.Bool => new LoomLiteral { Kind = LoomLiteralKind.Bool, Bool = value.Bool },
        GraphValueKind.Number => new LoomLiteral { Kind = LoomLiteralKind.Number, Number = value.Number },
        GraphValueKind.String => new LoomLiteral { Kind = LoomLiteralKind.String, Text = value.String },
        GraphValueKind.Numbers => new LoomLiteral { Kind = LoomLiteralKind.Numbers, Numbers = value.Numbers },
        GraphValueKind.Binding => new LoomLiteral { Kind = LoomLiteralKind.Binding, Binding = value.Binding },
        _ => new LoomLiteral { Kind = LoomLiteralKind.Null },
    };

    public GraphValue ToValue() => Kind switch
    {
        LoomLiteralKind.Bool => GraphValue.Of(Bool),
        LoomLiteralKind.Number => GraphValue.Of(Number),
        LoomLiteralKind.String => GraphValue.Of(Text ?? string.Empty),
        LoomLiteralKind.Numbers => GraphValue.Of(Numbers),
        LoomLiteralKind.Binding => GraphValue.OfBinding(Binding),
        _ => GraphValue.Null,
    };
}
