// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Touch;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Interaction/Touch")]
[ComponentGenericTypes(GenericTypeGroup.WorldElements, typeof(Component))]
public class TouchCycleReference<T> : TouchResponder where T : class, IWorldElement
{
    public readonly SyncRef<SyncRef<T>> TargetReference;

    public readonly SyncRefList<T> References;

    public TouchCycleReference()
    {
        TargetReference = new SyncRef<SyncRef<T>>(this);
        References = new SyncRefList<T>();
    }

    protected override void Fire(TouchContact contact, User? actor)
    {
        var target = TargetReference.Target;
        int count = References.Count;
        if (target == null || !target.CanWrite || count == 0)
            return;

        var current = target.Target;
        int index = -1;
        for (int i = 0; i < count; i++)
        {
            if ((object?)References[i] == (object?)current)
            {
                index = i;
                break;
            }
        }

        index = index < 0 ? 0 : SelectionIndex.Wrap(index + 1, count);
        target.Target = References[index]!;
    }
}
