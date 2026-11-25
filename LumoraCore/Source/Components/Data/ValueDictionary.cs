// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Utility;

namespace Lumora.Core.Components.Data;

// String keys fit the browser single-generic-argument restriction. Values have no per-entry references or drives.
[ComponentCategory("Data")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueDictionary<T> : Component
{
    public readonly SyncValueDictionary<string, T> Values;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public ValueDictionary()
    {
        Values = new SyncValueDictionary<string, T>();
    }
}
