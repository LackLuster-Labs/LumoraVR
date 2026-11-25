// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Network;

[ComponentCategory("Network/DMX")]
[ComponentGenericTypes(typeof(byte), typeof(int), typeof(float), typeof(bool), typeof(color), typeof(colorHDR))]
public sealed class DmxValue<T> : DmxValueHandler<T>
{
    public readonly Sync<T> Value = new();

    protected override T ReadValue() => Value.Value;

    protected override bool WriteValue(T value) => ScriptWrites.WriteFrom(Slot, Value, value);
}
