// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Values")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class PresetValue<T> : Component, IPresetEntry
{
    public readonly SyncRef<IField<T>> Target;

    public readonly Sync<T> Value;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public PresetValue()
    {
        Target = new SyncRef<IField<T>>(this);
        Value = new Sync<T>(this, SyncCoder.GetDefault<T>());
    }

    public bool HasTarget => Target.Target != null;

    public bool Matches => Target.Target is { } field && EqualityComparer<T>.Default.Equals(field.Value, Value.Value);

    public void Apply()
    {
        if (Target.Target is { CanWrite: true } field)
            field.Value = Value.Value;
    }

    public void Capture()
    {
        if (Target.Target is { } field)
            Value.Value = field.Value;
    }

    public void Follow(ChangeFollow follow)
    {
        follow.AddRef(Target);
        follow.Add(Value);
    }
}
