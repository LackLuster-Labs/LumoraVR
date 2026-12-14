// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Scripting;

namespace Lumora.Core.Components.Network;

// DMX reads and writes use the same permission gate as scripts on this object.
[ComponentCategory("Network/DMX")]
[ComponentGenericTypes(typeof(byte), typeof(int), typeof(float), typeof(bool), typeof(color), typeof(colorHDR))]
public sealed class DmxField<T> : DmxValueHandler<T>
{
    public readonly SyncRef<IField<T>> Field = new();

    protected override T ReadValue()
        => Field.Target is { } field && ScriptWrites.ReadableFrom(World, field) ? field.Value : default!;

    protected override bool WriteValue(T value) => ScriptWrites.WriteFrom(Slot, Field.Target, value);
}
