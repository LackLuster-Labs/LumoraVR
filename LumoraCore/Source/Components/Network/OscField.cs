// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Network;

// writes go through the same gate as a graph on this object, so a user's body and held things stay out of reach
// whatever a datagram carries
// reads stop where a graph's do
[ComponentCategory("Network/OSC")]
[ComponentGenericTypes(typeof(int), typeof(long), typeof(float), typeof(double), typeof(string), typeof(bool),
    typeof(color), typeof(colorHDR), typeof(DateTime), typeof(byte))]
public sealed class OscField<T> : OscValueHandler<T>
{
    public readonly SyncRef<IField<T>> Field = new();

    protected override T ReadValue()
        => Field.Target is { } field && ScriptWrites.ReadableFrom(World, field) ? field.Value : default!;

    protected override void WriteValue(T value) => ScriptWrites.WriteFrom(Slot, Field.Target, value);
}
