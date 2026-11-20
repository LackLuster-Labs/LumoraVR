// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input;

public enum KeyboardFieldKind
{
    Text,
    Multiline,
    Email,
    // one-time code, digits only
    Digits,
    Password,
}

public static class KeyboardFieldKinds
{
    // secret values never go to the system keyboard, a typing strip or a log
    public static bool IsSecret(this KeyboardFieldKind kind) => kind is KeyboardFieldKind.Password or KeyboardFieldKind.Digits;
}

// focused screen field. length only, never text, so a secret can be described. MaxLength 0 is no limit
public readonly record struct KeyboardField(int Id, KeyboardFieldKind Kind, Slot? Slot, int Length, int MaxLength);
