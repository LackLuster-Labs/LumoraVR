// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Network;

[ComponentCategory("Network/OSC")]
[ComponentGenericTypes(typeof(int), typeof(long), typeof(float), typeof(double), typeof(string), typeof(bool),
    typeof(color), typeof(colorHDR), typeof(DateTime), typeof(byte))]
public sealed class OscValue<T> : OscValueHandler<T>
{
    public readonly Sync<T> Value = new();

    protected override T ReadValue() => Value.Value;

    protected override void WriteValue(T value) => ScriptWrites.WriteFrom(Slot, Value, value);
}
