// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// nothing here caps graph size, nodes, wires, bindings and texts are as many and as long as the graph has
public sealed class GraphLimits
{
    public static readonly GraphLimits Default = new();

    public int MaxDepth { get; init; } = 16;
    public int MaxNumbersPerValue { get; init; } = 16;
    public int MaxSignatureLength { get; init; } = 1024;
}
