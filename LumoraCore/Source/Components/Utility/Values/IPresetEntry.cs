// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

public interface IPresetEntry : IWorldElement
{
    // false with no target, takes no write and doesnt stop its preset reading active
    bool HasTarget { get; }

    bool Matches { get; }

    void Apply();

    void Capture();

    // registers the field, its reference and the kept value with the preset's follow
    void Follow(ChangeFollow follow);
}
