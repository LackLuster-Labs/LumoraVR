// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Interaction/Touch")]
[ComponentGenericTypes(GenericTypeGroup.Values)]
public class TouchCycleValue<T> : TouchResponder
{
    public readonly SyncRef<IField<T>> TargetValue;

    public readonly SyncFieldList<T> Values;

    public static bool IsValidGenericType => DrivenValueTypes.IsPrimitive(typeof(T));

    public TouchCycleValue()
    {
        TargetValue = new SyncRef<IField<T>>(this);
        Values = new SyncFieldList<T>();
    }

    protected override void Fire(TouchContact contact, User? actor)
    {
        var target = TargetValue.Target;
        int count = Values.Count;
        if (target == null || !target.CanWrite || count == 0)
            return;

        // a value not in the list starts at the first entry, not index -1 jumping to the last
        int index = Values.IndexOf(target.Value);
        index = index < 0 ? 0 : SelectionIndex.Wrap(index + 1, count);
        target.Value = Values[index];
    }
}
