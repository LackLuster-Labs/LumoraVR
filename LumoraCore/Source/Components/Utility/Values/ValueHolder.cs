// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class ValueHolder<T> : Component
{
    public readonly Sync<T> Value;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public ValueHolder()
    {
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
    }
}
