// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// aliases count as one value. an unnamed value gives the first named one past it in the steps direction -xlinka
[Node("Data/Enums/Shift Enum", Description = "Steps through the values in number order, wrapping round either end: 1 gives the next value, the lowest again after the last, and -1 the previous one, the highest again before the first. A step count past the number of values goes round again.",
    Keywords = "cycle, step enum, offset enum, increment enum, cycle back, decrement enum, next value, previous value")]
[FormerName("NextEnumValue", Ports = "next=shifted", Values = "steps=1")]
[FormerName("PreviousEnumValue", Ports = "previous=shifted", Values = "steps=-1")]
public sealed class ShiftEnum<T> : ValueNode where T : struct, Enum
{
    [return: Port("shifted")]
    public static T Run(T value, int steps = 1) => EnumSteps<T>.Shift(value, steps);
}
