// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// a number that names no value, for flags a bit no flag has, is invalid and gives the zero value
[Node("Data/Enums/Number To Enum", Description = "The enum value a number stands for.",
    Keywords = "cast, from number, integer")]
public sealed class NumberToEnum<T> : ValueNode where T : struct, Enum
{
    public static void Run(int number, out T value, out bool valid) => valid = EnumSteps<T>.TryFromInt(number, out value);
}
