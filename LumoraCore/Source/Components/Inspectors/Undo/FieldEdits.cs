// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components;

// offer the edit to the drive first if it takes edits let it handle them otherwise a held field refuses
// dont sneak a fucking local-only value under the drive - xlinka
internal static class FieldEdits
{
    public static void Put(IField field, object? value)
    {
        if (field is SyncElement { DriveTakingEdits: { TakesEdit: { } takes } } element)
        {
            takes(value);
            if (element.IsDriven)
                return;
        }
        // BoxedValue is typed non-null but a reference field can legit take null
        field.BoxedValue = value!;
    }
}
