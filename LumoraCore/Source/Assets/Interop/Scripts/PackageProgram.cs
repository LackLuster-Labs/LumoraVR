// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Scripts;

public sealed class PackageProgram
{
    public byte[] Code { get; init; } = Array.Empty<byte>();
    public uint HeapCapacity { get; init; }
    public int UpdateOrder { get; init; }
    public Dictionary<uint, PackageProgramSlot> Heap { get; } = new();
    public List<(string Name, uint Address)> Entries { get; } = new();
    public HashSet<string> ExportedEntries { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, PackageProgramSlot> ByName { get; } = new(StringComparer.Ordinal);

    public string? ClassName => ByName.TryGetValue("__refl_typename", out var slot) && slot.Value.Kind == PackageProgramValueKind.String ? slot.Value.Text : null;

    public long? TypeId => ByName.TryGetValue("__refl_typeid", out var slot) && slot.Value.Kind == PackageProgramValueKind.Integer ? slot.Value.Integer : null;

    // a big-endian word at a byte offset
    public uint Word(int at) => at + 4 <= Code.Length ? (uint)(Code[at] << 24 | Code[at + 1] << 16 | Code[at + 2] << 8 | Code[at + 3]) : 0;

    public PackageProgramSlot? Slot(uint address) => Heap.GetValueOrDefault(address);
}
