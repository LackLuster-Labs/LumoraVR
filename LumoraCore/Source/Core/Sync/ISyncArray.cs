// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core;

public interface ISyncArray
{
    event Action<ISyncArray>? ArrayChanged;
    Type ElementType { get; }
    int Count { get; }
    bool CanResize { get; }
    object? GetBoxed(int index);
    void SetBoxed(int index, object? value);
    void AddDefault();
    void RemoveAt(int index);
    void Swap(int a, int b);
}
